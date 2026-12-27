namespace Eychi.Services;

public enum TalkState { Idle, StartingSession, Listening, SpeechDetected, Transcribing, Understanding, Planning, Executing, Speaking, ResumingListening, StoppingSession, ErrorRecovery }

/// <summary>
/// The one record of a voice conversation: whether it is on and what it is doing. It owns no thread and no microphone: the voice loop and the
/// task report what happened, and only the transitions below are accepted, so a late event from a closed session changes nothing.
/// </summary>
public sealed class ConversationSession
{
    private static readonly Dictionary<TalkState, TalkState[]> Next = new()
    {
        [TalkState.Idle] = [TalkState.StartingSession],
        [TalkState.StartingSession] = [TalkState.Listening],
        [TalkState.Listening] = [TalkState.SpeechDetected, TalkState.Transcribing, TalkState.Understanding],
        [TalkState.SpeechDetected] = [TalkState.Listening, TalkState.Transcribing, TalkState.Understanding],
        [TalkState.Transcribing] = [TalkState.Listening, TalkState.SpeechDetected, TalkState.Understanding],
        [TalkState.Understanding] = [TalkState.Planning, TalkState.Executing, TalkState.Speaking, TalkState.ResumingListening],
        [TalkState.Planning] = [TalkState.Executing, TalkState.Speaking, TalkState.ResumingListening],
        [TalkState.Executing] = [TalkState.Planning, TalkState.Speaking, TalkState.ResumingListening],
        [TalkState.Speaking] = [TalkState.ResumingListening],
        [TalkState.ResumingListening] = [TalkState.Listening],
        [TalkState.StoppingSession] = [TalkState.Idle],
        [TalkState.ErrorRecovery] = [TalkState.Listening],
    };

    public const int MaxMicRetries = 3;
    private readonly object _lock = new();
    private string _last = "";
    private DateTime _lastAt = DateTime.MinValue;
    private int _micFailures;

    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
    public TalkState State { get; private set; } = TalkState.Idle;
    public bool Active => State is not (TalkState.Idle or TalkState.StoppingSession);
    /// <summary>Raised for every accepted change, in order.</summary>
    public event Action<TalkState>? Changed;

    /// <summary>Stopping and recovering are allowed from any active state; everything else follows the table.</summary>
    public bool Move(TalkState to)
    {
        Action<TalkState>? changed;
        lock (_lock)
        {
            bool always = Active && to is TalkState.StoppingSession or TalkState.ErrorRecovery;
            if (to == State || (!always && !Next[State].Contains(to))) return false;
            State = to;
            changed = Changed;
        }
        // Invoke outside the lock so subscribers inspecting State or calling back cannot deadlock.
        changed?.Invoke(to);
        return true;
    }

    /// <summary>Starts once. <paramref name="openMic"/> returns false (or throws) when the microphone cannot be opened.</summary>
    public bool Start(Func<bool> openMic)
    {
        bool needStart = false;
        lock (_lock)
        {
            if (Active) return true; // a repeated hotkey must not open a second microphone
            needStart = true;
            _last = ""; _micFailures = 0;
        }
        if (!needStart) return true;
        Move(TalkState.StartingSession);
        if (Try(openMic)) return Move(TalkState.Listening);
        End();
        return false;
    }

    public void End()
    {
        if (Move(TalkState.StoppingSession)) Move(TalkState.Idle);
    }

    /// <summary>The microphone stopped by itself. Reopens it; after three failures in a row the session ends.</summary>
    public bool MicFailed(Func<bool> reopen)
    {
        lock (_lock) { if (!Active) return false; }
        Move(TalkState.ErrorRecovery);
        while (true)
        {
            lock (_lock) { if (!Active || _micFailures++ >= MaxMicRetries) break; }
            if (Try(reopen)) return Move(TalkState.Listening);
        }
        End();
        return false;
    }

    /// <summary>False for the same words arriving again at once (one phrase recognised twice).</summary>
    public bool Accept(string text)
    {
        lock (_lock)
        {
            var key = text.Trim().TrimEnd('.', '!', '?').ToLowerInvariant();
            if (key.Length == 0 || (key == _last && Now() - _lastAt < TimeSpan.FromSeconds(1.5))) return false;
            _last = key; _lastAt = Now(); _micFailures = 0;
            return true;
        }
    }

    public void TaskStarted() => Move(TalkState.Understanding);

    /// <summary>The task is over (done, stopped or failed): listen again.</summary>
    public void TaskEnded()
    {
        lock (_lock) { if (Move(TalkState.ResumingListening)) Move(TalkState.Listening); }
    }

    private static bool Try(Func<bool> f)
    {
        try { return f(); }
        catch (Exception e) { CrashLog.Write(e); return false; }
    }
}
