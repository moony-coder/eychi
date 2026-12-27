using System.Windows;
using System.Windows.Media;

namespace Eychi.Controls;

/// <summary>
/// OpenSky's signature alpine mountain-ridge voice waveform in ice (#66D7FF) and crisp white (#FFFFFF).
/// Strictly tracks real microphone levels (0..1); silence rests calmly at a low horizon ridge.
/// </summary>
public sealed class VoiceWave : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(nameof(Level), typeof(double), typeof(VoiceWave),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveBrushProperty =
        DependencyProperty.Register(nameof(ActiveBrush), typeof(Brush), typeof(VoiceWave),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryBrushProperty =
        DependencyProperty.Register(nameof(SecondaryBrush), typeof(Brush), typeof(VoiceWave),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly double[] IceProfile   = [0.00, 0.24, 0.48, 0.34, 0.80, 0.54, 0.92, 0.62, 0.38, 0.54, 0.26, 0.00];
    private static readonly double[] WhiteProfile = [0.00, 0.14, 0.34, 0.68, 0.46, 1.00, 0.72, 0.42, 0.28, 0.16, 0.08, 0.00];

    private double _smoothed;

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public Brush? ActiveBrush
    {
        get => (Brush?)GetValue(ActiveBrushProperty);
        set => SetValue(ActiveBrushProperty, value);
    }

    public Brush? SecondaryBrush
    {
        get => (Brush?)GetValue(SecondaryBrushProperty);
        set => SetValue(SecondaryBrushProperty, value);
    }

    public VoiceWave()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
    }

    public void PushLevel(double raw)
    {
        double clamped = Math.Clamp(raw, 0.0, 1.0);
        _smoothed = clamped >= _smoothed
            ? _smoothed * 0.24 + clamped * 0.76
            : _smoothed * 0.66 + clamped * 0.34;
        if (_smoothed < 0.008) _smoothed = 0.0;
        Level = _smoothed;
    }

    public void Reset()
    {
        _smoothed = 0.0;
        Level = 0.0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;

        double amp = Math.Clamp(Level, 0.0, 1.0);
        double baseY = h - 1.5;
        double maxPeak = Math.Max(2.0, h - 3.5);

        var ice = ActiveBrush ?? new SolidColorBrush(Color.FromRgb(0x66, 0xD7, 0xFF));
        var crest = SecondaryBrush ?? new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));

        DrawLayer(dc, w, baseY, IceProfile, 2.0 + maxPeak * (0.09 + amp * 0.84), ice, 0.42);
        DrawLayer(dc, w, baseY, WhiteProfile, 1.8 + maxPeak * (0.06 + amp * 0.94), crest, 0.95);
    }

    private static void DrawLayer(DrawingContext dc, double w, double baseY, double[] profile, double height, Brush brush, double opacity)
    {
        int n = profile.Length;
        double step = w / (n - 1);
        var pts = new Point[n];
        for (int i = 0; i < n; i++)
        {
            double edge = Math.Sin(Math.PI * i / (n - 1));
            pts[i] = new Point(i * step, baseY - edge * (0.8 + profile[i] * height));
        }

        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(0, baseY), true, true);
            ctx.LineTo(pts[0], true, false);
            for (int i = 0; i < n - 1; i++)
            {
                var p0 = pts[i];
                var p1 = pts[i + 1];
                double mx = (p0.X + p1.X) * 0.5;
                ctx.BezierTo(new Point(mx, p0.Y), new Point(mx, p1.Y), p1, true, false);
            }
            ctx.LineTo(new Point(w, baseY), true, false);
        }
        fill.Freeze();

        dc.PushOpacity(opacity);
        dc.DrawGeometry(brush, null, fill);
        dc.Pop();
    }
}
