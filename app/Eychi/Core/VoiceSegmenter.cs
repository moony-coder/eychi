namespace Eychi.Services;

/// <summary>
/// Turns a continuous 16 kHz 16-bit mono microphone stream into separate spoken phrases locally.
/// Uses a bounded rolling percentile noise floor (adapted from OpenSky's Room detector) so fans/hiss
/// neither hang phrase ending nor block a spoken "stop", plus spike-capped onset energy so single
/// mechanical keyboard clicks do not falsely start a phrase. Pure code, tested on any OS.
/// </summary>
public sealed class VoiceSegmenter
{
    public const int SampleRate = 16000;
    private const int FrameSamples = 480; // 30 ms
    private const int PrerollFrames = 10; // 300 ms kept before phrase start so first syllable isn't clipped
    private const int HistoryFrames = 100; // ~3 seconds for rolling room-floor estimate

    /// <summary>Quiet after speech that ends a phrase. Shorter = faster reaction, longer = gentler for slow speech.</summary>
    public int EndSilenceMs { get; set; } = 550;
    /// <summary>Quiet after speech at which the words can already be decoded, before the phrase is known to be over.</summary>
    public int EarlyDecodeMs { get; set; } = 240;
    public int MaxPhraseMs { get; set; } = 20000; // 9 s cut long one-breath requests in half
    public int MinSpeechMs { get; set; } = 210;
    /// <summary>Never treat anything quieter than this (RMS, 0..32767) as speech.</summary>
    public double MinThreshold { get; set; } = 260;

    private readonly short[] _frame = new short[FrameSamples];
    private readonly Queue<double> _recentRms = new(HistoryFrames);
    private int _fill;
    private double _floor = 150;
    private double _boost = 1;
    private int _voicedRun, _silenceFrames, _speechFrames;
    private bool _inSpeech;
    private readonly Queue<short[]> _preroll = new();
    private readonly List<short> _phrase = new();

    /// <summary>Current normalized loudness 0..1 driven strictly by real microphone RMS.</summary>
    public double Level { get; private set; }

    // Early decode, after DeskDive's Segment::Early / Segment::Retract (see third_party/DeskDive-LICENSE-MIT).
    private short[]? _early;
    private bool _earlyTaken;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<short[], short[]> _earlyOf = new();

    /// <summary>Once per pause: the phrase so far, ready to decode. Null when there is nothing new.</summary>
    public short[]? TakeEarly()
    {
        if (!_inSpeech || _earlyTaken || _speechFrames * 30 < MinSpeechMs || _silenceFrames * 30 < EarlyDecodeMs) return null;
        _earlyTaken = true;
        return _early = _phrase.ToArray();
    }

    /// <summary>The early audio of a finished phrase if no speech came after it (so its words are the phrase's words), else null.</summary>
    public short[]? EarlyFor(short[] phrase) => _earlyOf.TryGetValue(phrase, out var early) ? early : null;
    public bool InSpeech => _inSpeech;
    public int PhraseSamples => _inSpeech ? _phrase.Count : 0;
    public int TrailingSilenceMs => _inSpeech ? _silenceFrames * 30 : 0;
    public double NoiseFloor => _floor;

    public short[] PeekPhrase() => _inSpeech ? _phrase.ToArray() : Array.Empty<short>();

    public void Reset()
    {
        _fill = 0; _boost = 1; _voicedRun = _silenceFrames = _speechFrames = 0;
        _early = null; _earlyTaken = false;
        _inSpeech = false; _preroll.Clear(); _phrase.Clear(); _recentRms.Clear(); Level = 0;
    }

    public List<short[]> Feed(ReadOnlySpan<short> pcm)
    {
        List<short[]>? done = null;
        foreach (var s in pcm)
        {
            _frame[_fill++] = s;
            if (_fill < FrameSamples) continue;
            _fill = 0;
            if (Step() is { } phrase) (done ??= new()).Add(phrase);
        }
        return done ?? new();
    }

    private short[]? Step()
    {
        double sum = 0;
        for (int i = 0; i < FrameSamples; i++) sum += (double)_frame[i] * _frame[i];
        double rms = Math.Sqrt(sum / FrameSamples);

        // Rolling 3-second quiet-percentile room floor: during active speech, only relax downward
        // if a lower quiet gap appears so continuous speech never inflates the floor.
        _recentRms.Enqueue(rms);
        while (_recentRms.Count > HistoryFrames) _recentRms.Dequeue();
        if (_inSpeech && _recentRms.Count >= HistoryFrames)
        {
            var sorted = _recentRms.ToArray();
            Array.Sort(sorted);
            double q = sorted[5];
            if (q < _floor)
                _floor = Math.Clamp(_floor * 0.90 + q * 0.10, 60, 2500);
        }

        double rawThreshold = Math.Max(MinThreshold * _boost, _floor * 3.2);
        // When steady hum triggered _boost (>1), let boost climb cleanly so a minute-long fan never floods STT.
        // In ordinary rooms (_boost == 1), cap adaptive floor so a clear spoken "stop" still breaks through.
        double threshold = _boost > 1.01
            ? rawThreshold
            : Math.Min(rawThreshold, Math.Max(4096, _floor * 1.7));

        bool voiced;
        if (!_inSpeech)
        {
            // OpenSky onset spike cap: a single mechanical key click carries huge peak energy in 1-2 ms.
            // Cap each sample's contribution to 4x threshold when deciding whether speech began.
            double capSq = (threshold * 4.0) * (threshold * 4.0);
            double cappedSum = 0;
            for (int i = 0; i < FrameSamples; i++)
            {
                double sq = (double)_frame[i] * _frame[i];
                cappedSum += sq > capSq ? capSq : sq;
            }
            voiced = Math.Sqrt(cappedSum / FrameSamples) > threshold;
        }
        else
        {
            voiced = rms > threshold;
        }

        // Smooth real-level meter (fast attack, gentle decay)
        double target = Math.Clamp((rms - _floor) / (_floor * 5 + 2500), 0, 1);
        Level = target > Level ? Level + (target - Level) * 0.6 : Level + (target - Level) * 0.18;

        var copy = (short[])_frame.Clone();
        if (!_inSpeech)
        {
            if (!voiced)
            {
                // Adapt floor smoothly toward sustained ambient hum (fans/AC) once unvoiced,
                // and drop cleanly back down when the room turns quiet again.
                _floor = Math.Clamp(_floor * 0.96 + rms * 0.04, 60, 2500);
                _boost = Math.Max(1, _boost * 0.9993);
            }
            _preroll.Enqueue(copy);
            while (_preroll.Count > PrerollFrames) _preroll.Dequeue();
            _voicedRun = voiced ? _voicedRun + 1 : 0;
            if (_voicedRun >= 3)
            {
                _inSpeech = true; _silenceFrames = 0; _speechFrames = _voicedRun;
                _phrase.Clear();
                foreach (var f in _preroll) _phrase.AddRange(f);
                _preroll.Clear();
            }
            return null;
        }

        _phrase.AddRange(copy);
        if (voiced) { _silenceFrames = 0; _speechFrames++; _early = null; _earlyTaken = false; } else _silenceFrames++;
        bool ended = _silenceFrames * 30 >= EndSilenceMs;
        bool tooLong = _phrase.Count * 1000L / SampleRate >= MaxPhraseMs;
        if (!ended && !tooLong) return null;

        if (tooLong && !ended) _boost = Math.Min(_boost * 1.5, 8);
        var result = _speechFrames * 30 >= MinSpeechMs ? _phrase.ToArray() : null;
        if (result != null && _early != null) _earlyOf.AddOrUpdate(result, _early);
        _early = null; _earlyTaken = false;
        _inSpeech = false; _voicedRun = 0; _silenceFrames = 0; _speechFrames = 0; _phrase.Clear();
        return result;
    }

    public static byte[] ToWav(short[] samples)
    {
        int dataLen = samples.Length * 2;
        using var ms = new MemoryStream(44 + dataLen);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}
