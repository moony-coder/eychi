namespace Eychi.Services;

/// <summary>"The window just changed": UI Automation events call <see cref="Signal"/>, waiters wake at once instead of sleeping a fixed time.
/// Events are only a hint: many apps send none, so every wait also has its own time limit.</summary>
public sealed class UiPulse
{
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _last = long.MinValue / 2;

    public void Signal()
    {
        Interlocked.Exchange(ref _last, Environment.TickCount64);
        Interlocked.Exchange(ref _next, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    /// <summary>Was there an event during the last <paramref name="ms"/> milliseconds?</summary>
    public bool Busy(int ms = 100) => Environment.TickCount64 - Interlocked.Read(ref _last) < ms;

    /// <summary>Take this BEFORE looking at the window: an event that arrives while looking then completes the task, so it is not lost.</summary>
    public Task Next => Volatile.Read(ref _next).Task;
}
