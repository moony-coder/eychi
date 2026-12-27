using Eychi;
public static class PointerMotionTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    public static void Run()
    {
Check(PointerMotion.DurationMs(1) == 0, "no move for <2px");
Check(PointerMotion.DurationMs(100) < PointerMotion.DurationMs(1500), "farther takes longer");
Check(PointerMotion.DurationMs(500, 10) > PointerMotion.DurationMs(500, 200), "smaller target takes longer");
Check(PointerMotion.DurationMs(5000, 5) <= 540 && PointerMotion.DurationMs(10) >= 120, "duration clamped 120..540");
Check(PointerMotion.MinJerk(0) == 0 && Math.Abs(PointerMotion.MinJerk(1) - 1) < 1e-9, "min-jerk endpoints");
double prev = -1; bool mono = true; for (int i = 0; i <= 100; i++) { var v = PointerMotion.MinJerk(i / 100.0); if (v < prev) mono = false; prev = v; }
Check(mono, "min-jerk monotonic");
foreach (var (ex, ey) in new[] { (900.0, 400.0), (120.0, 90.0), (-800.0, 700.0), (3000.0, -200.0) })
{
    var s = PointerMotion.At(100, 100, ex, ey, 0); var e = PointerMotion.At(100, 100, ex, ey, 1);
    Check(Math.Abs(s.x - 100) < 1e-6 && Math.Abs(s.y - 100) < 1e-6, $"starts at start → ({ex},{ey})");
    Check(Math.Abs(e.x - ex) < 1e-6 && Math.Abs(e.y - ey) < 1e-6, $"ends exactly on target → ({ex},{ey})");
    // continuity: no jumps bigger than 2% of the distance between 1000 samples; overshoot bounded
    double dist = Math.Sqrt((ex - 100) * (ex - 100) + (ey - 100) * (ey - 100)), maxJump = 0, maxPast = 0; var last = s;
    for (int i = 1; i <= 1000; i++) { var p = PointerMotion.At(100, 100, ex, ey, i / 1000.0); maxJump = Math.Max(maxJump, Math.Sqrt(Math.Pow(p.x - last.x, 2) + Math.Pow(p.y - last.y, 2))); last = p;
        double along = ((p.x - 100) * (ex - 100) + (p.y - 100) * (ey - 100)) / dist; maxPast = Math.Max(maxPast, along - dist); }
    Check(maxJump < dist * 0.02, $"smooth path (max step {maxJump:F1}px of {dist:F0})");
    Check(maxPast <= dist * 0.04, $"overshoot small ({maxPast:F1}px)");
}
Check(PointerMotion.Overshoot(100) == 0 && PointerMotion.Overshoot(2000) > 0, "overshoot only for far moves");

    }
}
