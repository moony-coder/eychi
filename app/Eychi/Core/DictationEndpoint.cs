namespace Eychi.Services;

public enum DictationState { Listening, Finished, NoSpeech }

/// <summary>
/// One press of Ctrl+Alt, then just talk: decides when the person has finished (a pause after speech), or never started.
/// All audio is kept, so no word is cut off. Time is counted in samples. Pure code, tested on any OS.
/// </summary>
public sealed class DictationEndpoint
{
    public const int PauseMs = 900;     // quiet after speech that means "done"
    public const int NoSpeechMs = 7000; // nothing said at all
    public const int MaxMs = 20000;
    public const int QuietVoicePeak = 600; // of 32767

    private readonly VoiceSegmenter _seg = new() { EndSilenceMs = PauseMs, MaxPhraseMs = MaxMs };
    private readonly List<short> _audio = new();
    private DictationState _state = DictationState.Listening;

    public short[] Audio => _audio.ToArray();
    public double Level => _seg.Level;

    public DictationState Feed(ReadOnlySpan<short> pcm)
    {
        if (_state != DictationState.Listening) return _state;
        foreach (var s in pcm) _audio.Add(s);
        long ms = _audio.Count * 1000L / VoiceSegmenter.SampleRate;
        if (_seg.Feed(pcm).Count > 0 || (ms >= MaxMs && _seg.InSpeech)) _state = DictationState.Finished;
        else if (!_seg.InSpeech && ms >= NoSpeechMs) // a quiet voice stays under the threshold: still recognise it
            _state = _audio.Any(v => Math.Abs((int)v) >= QuietVoicePeak) ? DictationState.Finished : DictationState.NoSpeech;
        return _state;
    }
}
