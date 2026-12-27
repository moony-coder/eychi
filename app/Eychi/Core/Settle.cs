namespace Eychi.Services;

/// <summary>"Continue when the window settles": sample the screen until it stops changing, instead of sleeping a fixed time.</summary>
public static class Settle
{
    public const int StepMs = 50, MinMs = 150, QuietSamples = 3, ChangedLimit = 6;

    /// <summary>Two small grayscale frames are "the same" when only a few pixels moved (a blinking caret, a spinner dot).</summary>
    public static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        int changed = 0;
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > 12 && ++changed > ChangedLimit) return false;
        return true;
    }

    /// <summary>Returns the milliseconds waited: at least MinMs, at most maxMs (a playing video never settles).</summary>
    public static async Task<int> WaitAsync(Func<byte[]?> sample, int maxMs, CancellationToken ct,
        Func<int, CancellationToken, Task>? delay = null, Func<bool>? busy = null)
    {
        delay ??= Task.Delay;
        await delay(MinMs, ct);
        int waited = MinMs, quiet = 1;
        var last = sample();
        while (waited < maxMs)
        {
            await delay(StepMs, ct);
            waited += StepMs;
            var now = sample();
            // no picture (locked screen, secure desktop): wait out the full time
            quiet = now != null && last != null && Same(last, now) ? quiet + 1 : 1;
            // a still picture is not enough while the app is still announcing changes (a list filling in off screen)
            if (quiet >= QuietSamples && busy?.Invoke() != true) break;
            last = now;
        }
        return waited;
    }
}
