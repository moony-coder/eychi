namespace Eychi.Services;

/// <summary>
/// Decides WHEN a growing phrase is decoded again, so the user's words show up (and can be acted on) while they are still being spoken.
/// TinyASR's file API only returns text after <c>finish</c> (not confirmed otherwise), so the safe way to get partials is to decode the
/// audio heard so far again and again. The rules keep that cheap on a weak laptop: never two decodes at once, never before enough NEW
/// audio has arrived, never for a phrase that is still too short to hold a word. Pure code, tested on any OS.
/// </summary>
public sealed class PartialDecoder
{
    public const int SampleRate = 16000;
    /// <summary>Do not decode before the phrase is this long (the model needs about a word).</summary>
    public int MinPhraseMs { get; set; } = 500;
    /// <summary>New audio needed since the last decode started. Smaller = livelier text, more CPU.</summary>
    public int MinNewMs { get; set; } = 320;
    /// <summary>Never start decodes closer together than this.</summary>
    public int MinGapMs { get; set; } = 250;

    private int _busy;
    private int _lastSamples;
    private long _lastStart = long.MinValue / 2;
    private int _decodes;

    /// <summary>How many partial decodes were started for the current phrase.</summary>
    public int Decodes => _decodes;
    public bool InFlight => Volatile.Read(ref _busy) == 1;

    /// <summary>Claims the decoder if a new decode is due. When it returns true the caller MUST call <see cref="End"/> afterwards.</summary>
    public bool TryBegin(int totalSamples, long nowMs)
    {
        if (totalSamples * 1000L / SampleRate < MinPhraseMs) return false;
        if ((totalSamples - _lastSamples) * 1000L / SampleRate < MinNewMs) return false;
        if (nowMs - _lastStart < MinGapMs) return false;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        _lastSamples = totalSamples; _lastStart = nowMs; _decodes++;
        return true;
    }

    public void End() => Volatile.Write(ref _busy, 0);

    /// <summary>A new phrase begins: forget how much of the old one was decoded.</summary>
    public void NewPhrase() { _lastSamples = 0; _decodes = 0; }
}
