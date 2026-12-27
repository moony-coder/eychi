namespace Eychi.Services;

/// <summary>
/// The decisions of the always-listening loop, with no microphone and no speech model in it (so they are tested on any OS).
/// <see cref="VoiceLoop"/> feeds it what it hears:
///  - <see cref="OnPartial"/>: the words decoded so far from a phrase that is still being spoken (many times per phrase),
///  - <see cref="OnFinal"/>: the words of a finished phrase.
/// It raises <see cref="WakeHeard"/> the first moment "Eychi" is recognised (start the pre-capture), <see cref="Command"/> as soon as a command is
/// clear enough (possibly BEFORE the sentence ends: see <see cref="EarlyIntent"/>), and <see cref="StopRequested"/> for "stop" while a task runs.
/// A phrase that was already acted on early is never acted on a second time, and <see cref="WasHandled"/> tells the loop it can skip the final decode.
/// </summary>
public sealed class VoiceBrain
{
    public Func<bool>? IsBusy { get; set; }
    /// <summary>False = every command waits for the end of the sentence (the old behaviour). Settings can turn early action off.</summary>
    public bool EarlyAct { get; set; } = true;
    /// <summary>Quiet that ends a phrase while the words so far are NOT a known command (the segmenter default).</summary>
    public int NormalEndSilenceMs { get; set; } = 850; // 550 cut people off at a short breath
    /// <summary>Quiet that ends a phrase once the words so far ARE a complete known command.</summary>
    public int CompleteEndSilenceMs { get; set; } = 260;
    /// <summary>Ctrl+Alt voice session: while idle every phrase is a command, no "Eychi" needed. While a task runs, the name or a
    /// correction word ("yo‘q, ...") is needed, so talk in the room cannot change the task.</summary>
    public bool Session { get => _session; set { _session = value; _armedUntil = DateTime.MinValue; _armedAtStart = false; } }
    private volatile bool _session;
    /// <summary>Lesson mode: every sentence goes to the board as it is (no wake word, no early PC commands, "stop" is just a word).</summary>
    public bool Lesson { get => _lesson; set { _lesson = value; _armedUntil = DateTime.MinValue; _armedAtStart = false; _endSilenceMs = NormalEndSilenceMs; } }
    private volatile bool _lesson;
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    public event Action? WakeHeard;
    /// <summary>A command to run. The bool is true when it was started before the sentence ended.</summary>
    public event Action<string, bool>? Command;
    public event Action? StopRequested;
    /// <summary>"Eshitishni to‘xtat" / "stop listening": end the whole conversation, not only the task.</summary>
    public event Action? EndRequested;
    private int _stoppedSeq = -1;
    /// <summary>"Eychi, ..." said while a task runs: a correction or addition for that task.</summary>
    public event Action<string>? Steer;
    /// <summary>In a conversation, a sentence said during a task without the name: it is NOT acted on. Raised once per task,
    /// so the screen can say how to add something.</summary>
    public event Action? Ignored;
    private bool _toldIgnored;
    /// <summary>The wake word was heard and the next words are the command (\"Awake\"), or there was nothing for Eychi in this phrase (\"Quiet\").</summary>
    public event Action<bool>? Awake;
    /// <summary>The newest partial words (the text after the wake word, or all of it when not awake). For showing live text in the pill.</summary>
    public event Action<string>? Partial;

    // A phrase acted on before it ended: its final words are still read, so nothing said after the early command is lost.
    private int _earlySeq = -1, _earlyWords;
    public bool NeedsFinal(int seq) => Volatile.Read(ref _earlySeq) == seq;

    private static string[] Split(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    private static readonly HashSet<string> Tail = new(StringComparer.Ordinal) { "va", "keyin", "and", "then", "please", "iltimos", "ber", "bering", "qil", "pls" };

    private void HearRest(string text)
    {
        _earlySeq = -1;
        var d = WakeWord.Detect(text);
        var rest = Split(d.Heard ? d.Command : text).Skip(_earlyWords).SkipWhile(w => Tail.Contains(LessonSession.Key(w))).ToArray();
        var more = string.Join(' ', rest);
        if (more.Count(char.IsLetterOrDigit) < 3) return;
        if (IsBusy?.Invoke() == true) Steer?.Invoke(more);
        else Command?.Invoke(more, false);
    }

    private readonly EarlyIntent _early = new();
    private DateTime _armedUntil = DateTime.MinValue;
    private int _seq, _handledSeq = -1, _wakeSeq = -1;
    private volatile int _endSilenceMs = 850;
    // Was Eychi waiting for a command when this phrase BEGAN? A long command must not be lost because the wait ran out while it was spoken.
    private bool _armedAtStart;
    private bool _running;

    /// <summary>The phrase silence the segmenter should use right now. Read it on the audio thread after every chunk.</summary>
    public int EndSilenceMs => _endSilenceMs;
    public int CurrentSeq => Volatile.Read(ref _seq);

    /// <summary>A new phrase began. Returns its number (attach it to everything decoded from this phrase).</summary>
    public int BeginPhrase()
    {
        _early.Reset();
        _armedAtStart = Now() < _armedUntil;
        _endSilenceMs = NormalEndSilenceMs;
        LatencyTrace.Begin();
        return Interlocked.Increment(ref _seq);
    }

    /// <summary>This phrase was already acted on (early command or early stop): skip decoding it again.</summary>
    public bool WasHandled(int seq) => Volatile.Read(ref _handledSeq) == seq;

    // Partial and final words are decoded on two different threads. Without this, both can pass the "already handled?" check
    // and act on the same phrase twice.
    private readonly object _decide = new();

    public void OnPartial(int seq, string text, int trailingSilenceMs)
    {
        lock (_decide) Partially(seq, text, trailingSilenceMs);
    }

    /// <summary>True when the phrase was meant for Eychi (it was acted on, or woke it). Only then may its words be written to a log.</summary>
    public bool OnFinal(int seq, string text)
    {
        lock (_decide) { _used = false; Decide(seq, text); return _used; }
    }
    private bool _used;

    /// <summary>The voice.log line for a finished phrase. Talk that was not meant for Eychi is never written down, only counted.
    /// <paramref name="keepAll"/> (EYCHI_LOG_SPEECH=1) is for testing the recogniser on your own PC.</summary>
    public static string LogLine(string text, bool used, long ms, bool keepAll = false) =>
        used || keepAll ? $"«{text}» ({ms}ms)" + (used ? "" : " [not for Eychi]")
                        : $"(not for Eychi, {Split(text).Length} words, {ms}ms)";

    private void Partially(int seq, string text, int trailingSilenceMs)
    {
        if (seq != CurrentSeq || WasHandled(seq) || string.IsNullOrWhiteSpace(text)) return;
        LatencyTrace.Mark("first-words");
        if (Lesson) { Partial?.Invoke(text.Trim()); return; }
        if (IsBusy?.Invoke() == true)
        {
            // not marked as handled: "stop ..." may still turn out to be "stop listening", which only the final words show
            if (EarlyAct && _stoppedSeq != seq && WakeWord.IsStop(text)) { _stoppedSeq = seq; LatencyTrace.Mark("stop"); StopRequested?.Invoke(); }
            return;
        }
        var d = WakeWord.Detect(text);
        bool armed = Session || _armedAtStart || Now() < _armedUntil;
        if (!d.Heard && Session && WakeWord.IsStop(text)) return; // nothing to stop
        if (d.Heard) RaiseWake(seq);
        string cmd = d.Heard ? d.Command : armed ? text.Trim() : "";
        if (cmd.Length > 0) Partial?.Invoke(cmd);
        if (!d.Heard && !armed) return;

        var v = _early.Feed(cmd, trailingSilenceMs);
        _endSilenceMs = v.Complete ? CompleteEndSilenceMs : NormalEndSilenceMs;
        if (!EarlyAct || !v.Fire) return;
        _handledSeq = seq;
        _earlySeq = seq; _earlyWords = Split(cmd).Length;
        _armedUntil = DateTime.MinValue; _armedAtStart = false;
        _early.Reset();
        LatencyTrace.Mark("command-early");
        RaiseWake(seq);
        Awake?.Invoke(true);
        Command?.Invoke(cmd, true);
    }

    private void Decide(int seq, string text)
    {
        if (NeedsFinal(seq) && !Lesson) { _used = true; HearRest(text); return; }
        if (WasHandled(seq)) { _used = true; return; } // already acted on while it was being spoken
        if (Lesson)
        {
            LatencyTrace.Abort();
            _handledSeq = seq;
            if (!string.IsNullOrWhiteSpace(text)) { _used = true; Command?.Invoke(text.Trim(), false); }
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) { LatencyTrace.Abort(); Awake?.Invoke(false); return; }

        if (IsEndSession(text, Session || WakeWord.Detect(text).Heard))
        {
            _handledSeq = seq; _armedUntil = DateTime.MinValue; _armedAtStart = false;
            _used = true;
            LatencyTrace.Abort(); EndRequested?.Invoke(); return;
        }

        if (IsBusy?.Invoke() == true)
        {
            var add = WakeWord.Detect(text);
            bool waiting = _armedAtStart || Now() < _armedUntil;
            if (WakeWord.IsStop(text)) { _used = true; _handledSeq = seq; if (_stoppedSeq != seq) StopRequested?.Invoke(); }
            else if (add.Heard && add.Command.Length == 0) { _used = true; _armedUntil = Now().AddSeconds(8); }
            else if (add.Heard || waiting || (Session && IsCorrection(text)))
            {   // only speech clearly meant for Eychi changes a running task: the name, or (in a conversation) a correction word
                _armedUntil = DateTime.MinValue; _armedAtStart = false;
                _handledSeq = seq;
                _used = true;
                Steer?.Invoke(add.Heard ? add.Command : text.Trim());
            }
            else if (Session && !_toldIgnored && text.Trim().Contains(' ') && !IsNoise(text))
            {
                _toldIgnored = true;
                Ignored?.Invoke();
            }
            LatencyTrace.Abort();
            Awake?.Invoke(false);
            return;
        }

        var d = WakeWord.Detect(text);
        bool armed = Session || _armedAtStart || Now() < _armedUntil;
        // room talk in an open session: known recogniser inventions, and lone words that are not a PC command ("Aka.", "Men.")
        if (Session && !Lesson && !d.Heard && !_armedAtStart && Now() >= _armedUntil && IsNoise(text)) { _handledSeq = seq; LatencyTrace.Abort(); Awake?.Invoke(false); return; }
        string cmd = d.Heard ? d.Command : armed ? text.Trim() : "";
        if (Session && WakeWord.IsStop(text)) { _handledSeq = seq; LatencyTrace.Abort(); Awake?.Invoke(false); return; } // nothing to stop
        if (!d.Heard && !armed) { LatencyTrace.Abort(); Awake?.Invoke(false); return; }
        if (d.Heard) RaiseWake(seq);

        if (cmd.Length == 0) // just "Eychi": the next phrase is the command
        {
            _armedUntil = Now().AddSeconds(8);
            _used = true;
            LatencyTrace.Abort();
            Awake?.Invoke(true);
            return;
        }
        _armedUntil = DateTime.MinValue; _armedAtStart = false;
        _handledSeq = seq;
        _used = true;
        Partial?.Invoke(cmd); // the pill shows the final words for the moment between the end of the phrase and the start of the task
        LatencyTrace.Mark("command-final");
        RaiseWake(seq);
        Awake?.Invoke(true);
        Command?.Invoke(cmd, false);
    }

    private static readonly string[] EndPhrases =
        ["eshitishni toxtat", "tinglashni toxtat", "suhbatni tugat", "suhbatni toxtat", "sessiyani toxtat", "sessiyani tugat", "stop listening", "end conversation", "end the conversation", "stop the session"];

    private static string Plain(string text) => string.Join(' ', new string(text.ToLowerInvariant().Where(c => char.IsLetter(c) || c == ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The whole phrase (after the name) must be the request, so "how do I stop listening apps" does not end anything.</summary>
    public static bool IsEndSession(string text, bool addressed)
    {
        if (!addressed) return false;
        var d = WakeWord.Detect(text);
        return EndPhrases.Contains(Plain(d.Heard ? d.Command : text));
    }

    /// <summary>Starts like a correction of the running task ("yo‘q, ...", "wait, ...", "aslida ...").</summary>
    public static bool IsCorrection(string text)
    {
        var p = LessonSession.Key(text).Trim(); // also matches the Cyrillic speech setting ("йўқ" = "yoq")
        return p.Contains(' ') && new[] { "yoq ", "toxta ", "kutib tur", "aslida ", "orniga ", "wait ", "no ", "actually ", "instead " }.Any(c => p.StartsWith(c, StringComparison.Ordinal));
    }

    private void RaiseWake(int seq)
    {
        if (_wakeSeq == seq) return;
        _wakeSeq = seq;
        LatencyTrace.Mark("wake");
        WakeHeard?.Invoke();
    }

    /// <summary>The app tells the brain that a task started or ended.</summary>
    public void TaskChanged(bool running)
    {
        if (running == _running) return; // "still running" must not cancel a wait for the correction
        if (running) _toldIgnored = false;
        _running = running; _armedUntil = DateTime.MinValue; _armedAtStart = false;
    }

    /// <summary>For push-to-talk: only what cannot be a command (silence, a stray sound, known recogniser inventions).</summary>
    public static bool IsJunk(string text)
    {
        var k = LessonSession.Key(text).Trim();
        return k.Length <= 2 || k.StartsWith("thank you for watching") || k is "musiqa";
    }

    public static bool IsNoise(string text)
    {
        var k = LessonSession.Key(text).Trim();
        if (TeacherAsk.Classify(text) != TeacherAsk.Kind.None) return false;
        if (LessonSession.IsStart(text) || LessonSession.IsDrawRequest(text)) return false;
        if (k.Length == 0 || k.StartsWith("thank you for watching") || k is "musiqa") return true;
        return !k.Contains(' ') && FastPath.TryMatch(text) == null;
    }
}
