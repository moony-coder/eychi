using System.IO;
using NAudio.Wave;

namespace Eychi.Services;

/// <summary>
/// Records one spoken command and detects end-of-speech (<see cref="DictationEndpoint"/>).
/// Verified against OpenSky's bar.js capture contract:
///  - Validates Windows privacy permission and device count before opening.
///  - Raises <see cref="Ready"/> ONLY once the first real PCM frame arrives.
///  - Enforces a 5-second audio-frame watchdog (stops & raises <see cref="Lost"/> if capture stalls).
///  - Detects pure digital silence (hardware mute / privacy block) and raises <see cref="MutedDetected"/>.
/// Audio stays strictly in memory; nothing is saved to disk.
/// </summary>
public sealed class Microphone : IDisposable
{
    private const long WatchdogTimeoutMs = 5000;
    private const int SilenceMuteSamples = VoiceSegmenter.SampleRate * 3;

    private readonly object _gate = new();
    private readonly DictationEndpoint _end = new();
    private WaveInEvent? _mic;
    private System.Threading.Timer? _watchdog;
    private bool _ended, _closing, _readyFired, _mutedFired;
    private long _lastFrameMs;
    private int _zeroRun;
    private string? _deviceName;

    public bool Recording { get; private set; }
    public bool AudioReady { get; private set; }

    /// <summary>Raised once when the very first real PCM frame arrives from the microphone.</summary>
    public event Action? Ready;
    /// <summary>Raised once on the audio thread when speaking finishes or times out with no speech.</summary>
    public event Action<DictationState>? Ended;
    /// <summary>Raised if capture stops unexpectedly, stalls, or loses the device.</summary>
    public event Action<string>? Lost;
    /// <summary>Raised once if 3+ seconds of strictly zero samples arrive (likely muted/privacy-blocked).</summary>
    public event Action? MutedDetected;
    /// <summary>Real normalized loudness 0..1 from live microphone PCM.</summary>
    public event Action<double>? Level;

    public void Start(string? preferredDeviceName = null)
    {
        if (Recording || _mic != null) return;

        var check = MicDiagnostics.ValidateCaptureReady(preferredDeviceName);
        if (!check.Ok)
            throw new InvalidOperationException(check.Message ?? Strings.MicFail);

        try
        {
            _closing = false;
            _ended = false;
            _readyFired = false;
            _mutedFired = false;
            _zeroRun = 0;
            AudioReady = false;
            _deviceName = check.DeviceName;
            _lastFrameMs = Environment.TickCount64;

            var mic = new WaveInEvent
            {
                DeviceNumber = check.DeviceNumber,
                WaveFormat = new WaveFormat(VoiceSegmenter.SampleRate, 16, 1),
                BufferMilliseconds = 30,
                NumberOfBuffers = 4
            };
            mic.DataAvailable += OnAudio;
            mic.RecordingStopped += OnStopped;
            _mic = mic;
            mic.StartRecording();
            Recording = true;

            _watchdog = new System.Threading.Timer(CheckWatchdog, null, 1500, 1000);
            Diagnostics.Note("mic.log", $"dictation start dev={check.DeviceNumber} ({_deviceName})");
        }
        catch (Exception ex)
        {
            Close();
            throw new IOException("Mikrofon: " + ex.Message, ex);
        }
    }

    private void CheckWatchdog(object? state)
    {
        if (_closing || !Recording || _ended) return;
        if (Environment.TickCount64 - Volatile.Read(ref _lastFrameMs) < WatchdogTimeoutMs) return;
        Close();
        Diagnostics.Note("mic.log", $"watchdog timeout dev={_deviceName}");
        Lost?.Invoke("Mikrofondan signal kelmadi. Ruxsat yoki ulanishni tekshiring.");
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (_closing) return;
        Close();
        var msg = e.Exception?.Message ?? "Mikrofon kutilmaganda to‘xtadi.";
        Diagnostics.Note("mic.log", $"stopped unexpectedly: {msg}");
        Lost?.Invoke(msg);
    }

    private void OnAudio(object? sender, WaveInEventArgs e)
    {
        if (_closing || e.BytesRecorded < 2) return;
        Volatile.Write(ref _lastFrameMs, Environment.TickCount64);

        if (!_readyFired)
        {
            _readyFired = true;
            AudioReady = true;
            Ready?.Invoke();
        }

        var samples = new short[e.BytesRecorded / 2];
        Buffer.BlockCopy(e.Buffer, 0, samples, 0, samples.Length * 2);

        // Detect sustained all-zero buffer (Windows privacy block or hardware mute switch)
        bool allZero = true;
        foreach (var s in samples) { if (s != 0) { allZero = false; break; } }
        if (allZero)
        {
            _zeroRun += samples.Length;
            if (!_mutedFired && _zeroRun >= SilenceMuteSamples)
            {
                _mutedFired = true;
                Diagnostics.Note("mic.log", "3s pure digital zero stream detected (muted/blocked)");
                MutedDetected?.Invoke();
            }
        }
        else
        {
            _zeroRun = 0;
        }

        DictationState state;
        lock (_gate)
        {
            if (_ended) return;
            state = _end.Feed(samples);
            _ended = state != DictationState.Listening;
        }
        Level?.Invoke(_end.Level);
        if (state != DictationState.Listening) Ended?.Invoke(state);
    }

    public async Task<string> StopAndRecognizeAsync(CancellationToken ct)
    {
        if (!Recording && _mic == null) return "";
        Close();
        short[] pcm;
        lock (_gate) { _ended = true; pcm = _end.Audio; }
        var text = await Task.Run(() => LocalAsr.Transcribe(pcm), ct);
        int peak = 0;
        int zeros = 0;
        foreach (var v in pcm) { peak = Math.Max(peak, Math.Abs((int)v)); if (v == 0) zeros++; }
        double zeroPct = pcm.Length > 0 ? zeros * 100.0 / pcm.Length : 100;
        Diagnostics.Note("mic.log", $"dev='{_deviceName}' sec={pcm.Length / (double)VoiceSegmenter.SampleRate:F1} peak={peak}/32767 zero={zeroPct:F0}% asrMs={LocalAsr.LastTranscribeMs} chars={text.Length}");
        return text;
    }

    public void Cancel() => Close();

    private void Close()
    {
        _closing = true;
        Recording = false;
        AudioReady = false;
        var w = _watchdog; _watchdog = null;
        try { w?.Dispose(); } catch { }
        var m = _mic; _mic = null;
        if (m == null) return;
        try { m.DataAvailable -= OnAudio; m.RecordingStopped -= OnStopped; m.StopRecording(); } catch (Exception e) { Diagnostics.Swallowed("microphone not stopped", e); }
        try { m.Dispose(); } catch (Exception e) { Diagnostics.Swallowed("microphone not released", e); }
    }

    public void Dispose() => Close();
}
