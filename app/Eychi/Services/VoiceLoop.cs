using System.Threading.Channels;
using NAudio.Wave;

namespace Eychi.Services;

/// <summary>
/// Continuous local voice loop:
///  - Validates Windows mic permission & device presence BEFORE claiming to listen.
///  - Enters <see cref="Phase.Starting"/> until the FIRST real PCM block arrives; only then enters <see cref="Phase.Listening"/>.
///  - Enters <see cref="Phase.Paused"/> (never fake Listening) when suspended for push-to-talk dictation.
///  - Runs a 5-second audio-frame watchdog + all-zeros mute detection (adapted from OpenSky's bar.js).
///  - Clears stale partial transcripts when a phrase resolves to silence/noise (adapted from OpenSky's speech.js).
/// </summary>
public sealed class VoiceLoop : IDisposable
{
    public enum Phase { Starting, Listening, Hearing, Recognizing, Awake, Paused }

    private const long WatchdogTimeoutMs = 5000;
    private static readonly bool LogAllSpeech = Environment.GetEnvironmentVariable("EYCHI_LOG_SPEECH") == "1";
    private const int SilenceMuteSamples = VoiceSegmenter.SampleRate * 4;

    public event Action<Phase>? PhaseChanged;
    public event Action<double>? Level;
    public event Action<string>? Command;
    public event Action? StopRequested;
    public event Action? EndRequested;
    public event Action<string>? MicLost;
    public event Action? MutedDetected;
    public event Action<string>? Steer;
    public event Action? Ignored;
    public event Action<string>? Problem;
    public event Action? WakeHeard;
    public event Action<string>? PartialText;
    public event Action? PartialCleared;

    public string? PreferredDeviceName { get; set; }
    public Func<bool>? IsBusy { get => _brain.IsBusy; set => _brain.IsBusy = value; }
    public bool EarlyAct { get => _brain.EarlyAct; set => _brain.EarlyAct = value; }
    public bool Session { get => _brain.Session; set => _brain.Session = value; }
    public bool Lesson { get => _brain.Lesson; set => _brain.Lesson = value; }

    private readonly VoiceSegmenter _seg = new();
    private readonly VoiceBrain _brain = new();
    private readonly PartialDecoder _partial = new();
    private readonly Channel<(short[] pcm, int seq, Task<string>? early)> _queue = Channel.CreateBounded<(short[], int, Task<string>?)>(new BoundedChannelOptions(6) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Channel<(short[] pcm, int seq, int trail)> _partials = Channel.CreateBounded<(short[], int, int)>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly CancellationTokenSource _cts = new();
    private (short[] pcm, Task<string> text)? _spec; // audio thread only
    private readonly object _micGate = new();
    private readonly object _segGate = new(); // _seg is filled on the audio thread and cleared from others; never raise events inside it
    private WaveInEvent? _mic;
    private System.Threading.Timer? _watchdog;
    private Phase _phase = Phase.Starting;
    private DateTime _backoffUntil = DateTime.MinValue;
    private string _lastProblem = "";
    private long _levelTick, _lastFrameMs;
    private int _seq, _zeroRun;
    private bool _probed, _audioReady, _mutedFired, _workersStarted;
    private volatile bool _disposed, _paused;

    public bool Running => _mic != null;
    public bool AudioReady => _audioReady;
    public bool Paused { get => _paused; set => _paused = value; }

    public VoiceLoop()
    {
        _brain.WakeHeard += () => WakeHeard?.Invoke();
        _brain.Partial += t => PartialText?.Invoke(t);
        _brain.StopRequested += () => StopRequested?.Invoke();
        _brain.Steer += t => Steer?.Invoke(t);
        _brain.Ignored += () => Ignored?.Invoke();
        _brain.EndRequested += () => EndRequested?.Invoke();
        _brain.Command += (cmd, early) => Command?.Invoke(cmd);
        _brain.Awake += awake =>
        {
            if (awake) SetPhase(Phase.Awake);
            else
            {
                PartialCleared?.Invoke();
                SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
            }
        };
    }

    public void Start()
    {
        lock (_micGate)
        {
            if (_mic != null || _disposed) return;
            try
            {
                var f = Path.Combine(Paths.DataFolder, "wake.txt");
                if (File.Exists(f)) WakeWord.SetExtra(File.ReadAllLines(f));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("wake.txt not read", e); }

            OpenMicLocked();
            if (!_workersStarted)
            {
                _workersStarted = true;
                _ = Task.Run(() => Worker(_cts.Token));
                _ = Task.Run(() => PartialWorker(_cts.Token));
            }
        }
        // Honest state: Starting until the first real PCM frame arrives in OnAudio
        SetPhase(Phase.Starting);
    }

    public void SuspendCapture()
    {
        _paused = true;
        _audioReady = false;
        lock (_micGate)
        {
            lock (_segGate) _seg.Reset();
            CloseMicLocked();
        }
        PartialCleared?.Invoke();
        SetPhase(Phase.Paused);
    }

    public void ResumeCapture()
    {
        if (_disposed) return;
        _paused = false;
        try
        {
            lock (_micGate)
            {
                if (_mic != null) return;
                OpenMicLocked();
            }
            SetPhase(Phase.Starting);
        }
        catch (Exception ex)
        {
            Report("Mikrofonni qayta ochib bo‘lmadi: " + ex.Message);
            MicLost?.Invoke(ex.Message);
        }
    }

    private void OpenMicLocked()
    {
        var check = MicDiagnostics.ValidateCaptureReady(PreferredDeviceName);
        if (!check.Ok) throw new InvalidOperationException(check.Message ?? Strings.MicFail);

        _audioReady = false;
        _mutedFired = false;
        _zeroRun = 0;
        _lastFrameMs = Environment.TickCount64;

        var mic = new WaveInEvent
        {
            DeviceNumber = check.DeviceNumber,
            WaveFormat = new WaveFormat(VoiceSegmenter.SampleRate, 16, 1),
            BufferMilliseconds = 30,
            NumberOfBuffers = 4
        };
        mic.DataAvailable += OnAudio;
        mic.RecordingStopped += OnMicStopped;
        _mic = mic;
        try
        {
            mic.StartRecording();
            _watchdog = new System.Threading.Timer(CheckWatchdog, null, 1500, 1000);
            Diagnostics.Note("voice.log", $"loop mic opened dev={check.DeviceNumber} ({check.DeviceName})");
        }
        catch
        {
            CloseMicLocked();
            throw;
        }
    }

    private void CheckWatchdog(object? state)
    {
        if (_disposed || _paused || _mic == null) return;
        if (Environment.TickCount64 - Volatile.Read(ref _lastFrameMs) < WatchdogTimeoutMs) return;
        const string msg = "Mikrofondan signal kelmadi. Ruxsat yoki ulanishni tekshiring.";
        lock (_micGate)
        {
            // checked again inside the lock: the microphone may have just been reopened
            if (_disposed || _paused || _mic == null || Environment.TickCount64 - Volatile.Read(ref _lastFrameMs) < WatchdogTimeoutMs) return;
            CloseMicLocked();
        }
        PartialCleared?.Invoke();
        Report(msg);
        MicLost?.Invoke(msg);
    }

    private void OnMicStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed || _paused) return;
        lock (_micGate) { if (_mic == sender) CloseMicLocked(); }
        PartialCleared?.Invoke();
        var msg = e.Exception?.Message ?? "Mikrofon kutilmaganda to‘xtadi.";
        Report("Mikrofon to‘xtadi: " + msg);
        MicLost?.Invoke(msg);
    }

    private void CloseMicLocked()
    {
        _audioReady = false;
        var w = _watchdog; _watchdog = null;
        try { w?.Dispose(); } catch { }
        var m = _mic; _mic = null;
        if (m == null) return;
        try { m.DataAvailable -= OnAudio; m.RecordingStopped -= OnMicStopped; m.StopRecording(); } catch (Exception e) { Diagnostics.Swallowed("microphone not stopped", e); }
        try { m.Dispose(); } catch (Exception e) { Diagnostics.Swallowed("microphone not released", e); }
    }

    private void OnAudio(object? sender, WaveInEventArgs e)
    {
        if (_disposed || _paused || e.BytesRecorded < 2) return;
        Volatile.Write(ref _lastFrameMs, Environment.TickCount64);

        if (!_audioReady)
        {
            _audioReady = true;
            _lastProblem = "";
            Diagnostics.Note("voice.log", "first real PCM frame received (AudioReady=true)");
            if (_phase is Phase.Starting or Phase.Paused) SetPhase(Phase.Listening);
        }

        var samples = new short[e.BytesRecorded / 2];
        Buffer.BlockCopy(e.Buffer, 0, samples, 0, samples.Length * 2);

        // Sustained pure-zero check (Windows privacy block / hardware mute)
        bool allZero = true;
        foreach (var s in samples) { if (s != 0) { allZero = false; break; } }
        if (allZero)
        {
            _zeroRun += samples.Length;
            if (!_mutedFired && _zeroRun >= SilenceMuteSamples)
            {
                _mutedFired = true;
                Diagnostics.Note("voice.log", "4s digital silence detected (muted/blocked?)");
                MutedDetected?.Invoke();
            }
        }
        else _zeroRun = 0;

        lock (_segGate)
        {
        if (_paused) return; // suspended while this block was on its way
        bool wasIn = _seg.InSpeech;
        _seg.EndSilenceMs = _brain.EndSilenceMs;
        var done = _seg.Feed(samples);
        for (int i = 0; i < done.Count; i++)
        {
            int phraseSeq = i == 0 && wasIn ? _seq : _brain.BeginPhrase();
            var early = _spec is { } s && ReferenceEquals(_seg.EarlyFor(done[i]), s.pcm) ? s.text : null;
            _queue.Writer.TryWrite((done[i], phraseSeq, early));
        }

        if (_seg.InSpeech && (!wasIn || done.Count > 0)) { _seq = _brain.BeginPhrase(); _partial.NewPhrase(); }

        // Decode during the pause, so the words are ready when the pause turns out to be the end.
        if (_seg.TakeEarly() is { } soFar && !_paused && !_brain.WasHandled(_seq) && DateTime.UtcNow >= _backoffUntil)
        {
            var job = Task.Run(() => LocalAsr.Transcribe(soFar));
            _ = job.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); // it may be thrown away unread
            _spec = (soFar, job);
            // Partial decodes are skipped while this one holds the engine, so its words serve as the partial (early commands keep working).
            var seq = _seq;
            _ = job.ContinueWith(t =>
            {
                try { if (!_paused && seq == _brain.CurrentSeq && _seg.InSpeech) _brain.OnPartial(seq, t.Result, _seg.TrailingSilenceMs); }
                catch (Exception ex) { CrashLog.Write(ex); }
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }

        if (_seg.InSpeech && _partial.TryBegin(_seg.PhraseSamples, Environment.TickCount64))
            _partials.Writer.TryWrite((_seg.PeekPhrase(), _seq, _seg.TrailingSilenceMs));
        }

        var now = Environment.TickCount64;
        if (now - _levelTick >= 30) { _levelTick = now; Level?.Invoke(_seg.Level); }
        if (_phase is Phase.Starting or Phase.Listening or Phase.Hearing)
            SetPhase(_seg.InSpeech ? Phase.Hearing : Phase.Listening);
    }

    private async Task PartialWorker(CancellationToken ct)
    {
        try
        {
            await foreach (var (pcm, seq, trail) in _partials.Reader.ReadAllAsync(ct))
            {
                try
                {
                    if (_paused || seq != _brain.CurrentSeq || DateTime.UtcNow < _backoffUntil) continue;
                    if (!_probed) { _probed = true; LocalAsr.ProbeIncremental(pcm); }
                    var text = await Task.Run(() => LocalAsr.TryTranscribePartial(pcm), ct);
                    if (text != null) _brain.OnPartial(seq, text, trail);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) { Diagnostics.Note("voice.log", "partial: " + ex.Message); }
                finally { _partial.End(); }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task Worker(CancellationToken ct)
    {
        try
        {
            await foreach (var (phrase, seq, early) in _queue.Reader.ReadAllAsync(ct))
            {
                if (_paused || (_brain.WasHandled(seq) && !_brain.NeedsFinal(seq)))
                {
                    if (_phase == Phase.Recognizing) SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
                    continue;
                }
                if (DateTime.UtcNow < _backoffUntil)
                {
                    if (_phase == Phase.Recognizing) SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
                    continue;
                }
                if (!_brain.NeedsFinal(seq)) SetPhase(Phase.Recognizing); // the tail of an early command must not leave the pill "recognizing"
                string text;
                try { text = await (early ?? Task.Run(() => LocalAsr.Transcribe(phrase), ct)).WaitAsync(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
                {
                    _backoffUntil = DateTime.UtcNow.AddSeconds(8);
                    PartialCleared?.Invoke();
                    Report(ex is InvalidOperationException ? ex.Message : Strings.AsrLoadFail);
                    if (!_seg.InSpeech) SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
                    continue;
                }
                catch (Exception ex)
                {
                    _backoffUntil = DateTime.UtcNow.AddSeconds(8);
                    PartialCleared?.Invoke();
                    CrashLog.Write(ex);
                    if (!_seg.InSpeech) SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
                    continue;
                }
                bool lesson = _brain.Lesson;
                long asrMs = LocalAsr.LastTranscribeMs;
                if (string.IsNullOrWhiteSpace(text)) PartialCleared?.Invoke();
                bool used = false;
                try { used = _brain.OnFinal(seq, text); }
                catch (Exception ex) { CrashLog.Write(ex); if (!_seg.InSpeech) SetPhase(_audioReady ? Phase.Listening : Phase.Starting); }
                // Lesson mode raises no Awake event, so without this the pill stayed on "Tushunyapman…" for good.
                if (_phase == Phase.Recognizing) SetPhase(_seg.InSpeech ? Phase.Hearing : _audioReady ? Phase.Listening : Phase.Starting);
                if (lesson) Diagnostics.Note("voice.log", $"board: heard {VoiceBrain.LogLine("", false, asrMs)}, audio {phrase.Length / 16000.0:0.0}s"); // timing only, never the words
                // written after the decision: talk that was not meant for Eychi must never reach the disk
                if (!lesson && text.Length > 0)
                {
                    Diagnostics.Note("voice.log", VoiceBrain.LogLine(text, used, asrMs, LogAllSpeech));
                    if (WakeWord.NearMiss(text) is { } near) Diagnostics.Note("voice.log", $"near wake word: {near}");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public void TaskChanged(bool running)
    {
        _brain.TaskChanged(running);
        if (!running && !_seg.InSpeech && !_paused)
            SetPhase(_audioReady ? Phase.Listening : Phase.Starting);
    }

    private void SetPhase(Phase p)
    {
        if (_phase == p) return;
        _phase = p;
        PhaseChanged?.Invoke(p);
    }

    private void Report(string msg)
    {
        if (msg == _lastProblem) return;
        _lastProblem = msg;
        Problem?.Invoke(msg);
    }

    public void Dispose()
    {
        _disposed = true;
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        lock (_micGate) CloseMicLocked();
        _queue.Writer.TryComplete();
        _partials.Writer.TryComplete();
        PartialCleared?.Invoke();
    }
}
