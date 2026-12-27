namespace Eychi;

/// <summary>
/// The maths of a human-looking pointer movement (pure code, no Windows calls, so it can be tested anywhere).
/// Duration follows Fitts's law (far or small targets take longer), speed follows a minimum-jerk profile
/// (smooth start, fastest in the middle, gentle landing), far moves overshoot a little and settle back, and the path bows slightly like a wrist does.
/// </summary>
public static class PointerMotion
{
    /// <summary>1 = calm and human (default). Higher = faster pointer (the "fast" setting). Clamped to 0.5..4.</summary>
    public static double Speed { get => _speed; set => _speed = Math.Clamp(value, 0.5, 4); }
    private static double _speed = 1.0;

    /// <summary>Milliseconds to travel <paramref name="distance"/> pixels to a target about <paramref name="targetSize"/> pixels wide.</summary>
    public static int DurationMs(double distance, double targetSize = 40)
    {
        if (distance < 2) return 0;
        double ms = (110 + 90 * Math.Log2(1 + distance / Math.Max(targetSize, 8))) / _speed;
        return (int)Math.Clamp(ms, 120 / _speed, 540 / _speed);
    }

    /// <summary>Minimum-jerk position profile: 0 → 1 with zero speed at both ends.</summary>
    public static double MinJerk(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * t * (10 + t * (-15 + 6 * t));
    }

    /// <summary>How far past the target a move of this length overshoots (as a fraction of the distance).</summary>
    public static double Overshoot(double distance) => distance < 500 ? 0 : Math.Min(0.012, 12 / distance); // a barely visible 12 px at most: a bigger swing past the target and back looked like a stutter

    /// <summary>Point on the path at time t (0..1). <paramref name="side"/> is +1 or -1: which way the path bows.</summary>
    public static (double x, double y) At(double sx, double sy, double ex, double ey, double t, int side = 1)
    {
        double dx = ex - sx, dy = ey - sy, dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 1) return (ex, ey);
        t = Math.Clamp(t, 0, 1);
        double o = Overshoot(dist), p;
        const double cut = 0.78; // the landing (a slow, gentle settle) takes the last 22% of the time
        if (o <= 0) p = MinJerk(t);
        else if (t < cut) p = MinJerk(t / cut) * (1 + o);
        else p = (1 + o) - o * MinJerk((t - cut) / (1 - cut));
        double bow = Math.Min(38, dist * 0.045) * Math.Sign(side == 0 ? 1 : side), arc = Math.Sin(Math.PI * Math.Clamp(t, 0, 1)) * bow;
        double nx = -dy / dist, ny = dx / dist; // sideways direction
        return (sx + dx * p + nx * arc, sy + dy * p + ny * arc);
    }
}
