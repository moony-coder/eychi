namespace Eychi.Services;

/// <summary>
/// "Look while the user talks." The moment the wake word is heard, two things start in the background so the first model step
/// does not have to spend its time on them:
///  1. a read-only snapshot of the front window's controls (the same text the screen_snapshot tool gives), and
///  2. a warm-up of the connection to the AI (TLS handshake and so on).
/// When the task then starts, the engine takes the snapshot and puts it in the first message, so the AI can act on step 1 instead of
/// first asking to look. The snapshot is only used once and only if it is fresh. Nothing is sent anywhere by this class itself.
/// Pure code (the real snapshot and warm-up are plugged in by the app), tested on any OS.
/// </summary>
public sealed class Precapture
{
    /// <summary>The one instance the app and the engine share. Tests replace it.</summary>
    public static Precapture Instance { get; set; } = new();

    /// <summary>Takes the snapshot (null when there is nothing useful). Plugged in by the Windows layer.</summary>
    public Func<CancellationToken, Task<string?>>? Snapshot { get; set; }
    /// <summary>Warms the connection to the AI. Plugged in by the app.</summary>
    public Func<CancellationToken, Task>? Warm { get; set; }
    /// <summary>Asked before every capture: false = do nothing (a task is running, the user chose "ask for everything"...).</summary>
    public Func<bool>? Allowed { get; set; }
    /// <summary>A snapshot older than this is not used.</summary>
    public int MaxAgeMs { get; set; } = 15_000;
    /// <summary>Two wake words closer than this share one capture.</summary>
    public int CooldownMs { get; set; } = 2_500;
    /// <summary>The snapshot may take this long; the warm-up is not waited for.</summary>
    public int SnapshotTimeoutMs { get; set; } = 2_500;
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;

    private readonly object _gate = new();
    private Task<(string? text, long at)>? _job;
    private long _startedAt = long.MinValue / 2;

    /// <summary>How many captures were started (for tests and the status screen).</summary>
    public int Started { get; private set; }

    /// <summary>The wake word was heard. Starts the capture and the warm-up in the background and returns at once.</summary>
    public void OnWake()
    {
        if (Snapshot == null && Warm == null) return;
        lock (_gate)
        {
            var now = Clock();
            if (now - _startedAt < CooldownMs) return;
            try { if (Allowed?.Invoke() == false) return; } catch (Exception) { return; }
            _startedAt = now; Started++;
            _job = Task.Run(RunAsync);
        }
    }

    private async Task<(string? text, long at)> RunAsync()
    {
        // the warm-up has its own token source: it may outlive the snapshot, so it must not share one that is disposed when the snapshot is done
        if (Warm is { } warm)
        {
            var warmCts = new CancellationTokenSource(4_000);
            _ = Task.Run(async () => { try { await warm(warmCts.Token); } catch (Exception) { /* warming is only a speed-up */ } finally { warmCts.Dispose(); } });
        }
        using var cts = new CancellationTokenSource(SnapshotTimeoutMs + 3_000);
        if (Snapshot is not { } snap) return (null, Clock());
        try
        {
            var job = snap(cts.Token);
            if (await Task.WhenAny(job, Task.Delay(SnapshotTimeoutMs)) != job) return (null, Clock());
            return (await job, Clock());
        }
        catch (Exception) { return (null, Clock()); }
    }

    /// <summary>The snapshot for the task that is starting now (waits a little if it is still being taken), or null. Can be taken once.</summary>
    public async Task<string?> TakeAsync(int waitMs = 600)
    {
        Task<(string? text, long at)>? job;
        lock (_gate) { job = _job; _job = null; }
        if (job == null) return null;
        if (await Task.WhenAny(job, Task.Delay(waitMs)) != job) return null;
        var (text, at) = await job;
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Clock() - at > MaxAgeMs ? null : text;
    }

    /// <summary>Throws away a pending capture (the task was cancelled, the wake word was a false alarm).</summary>
    public void Discard() { lock (_gate) _job = null; }
}
