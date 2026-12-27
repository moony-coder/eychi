using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Eychi.Controls;

/// <summary>Minimalist rotating arc spinner for Thinking/Working states (never fakes microphone waves).</summary>
public sealed class ProgressRing : FrameworkElement
{
    public static readonly DependencyProperty StrokeBrushProperty =
        DependencyProperty.Register(nameof(StrokeBrush), typeof(Brush), typeof(ProgressRing),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty =
        DependencyProperty.Register(nameof(TrackBrush), typeof(Brush), typeof(ProgressRing),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty =
        DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(ProgressRing),
            new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsSpinningProperty =
        DependencyProperty.Register(nameof(IsSpinning), typeof(bool), typeof(ProgressRing),
            new FrameworkPropertyMetadata(false, OnSpinChanged));

    private readonly RotateTransform _spin = new(0);

    public Brush? StrokeBrush
    {
        get => (Brush?)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public bool IsSpinning
    {
        get => (bool)GetValue(IsSpinningProperty);
        set => SetValue(IsSpinningProperty, value);
    }

    public ProgressRing()
    {
        RenderTransform = _spin;
        RenderTransformOrigin = new Point(0.5, 0.5);
        IsHitTestVisible = false;
        Loaded += (_, _) => UpdateSpin(IsSpinning && IsVisible);
        Unloaded += (_, _) => UpdateSpin(false);
        IsVisibleChanged += (_, _) => UpdateSpin(IsSpinning && IsVisible);
    }

    private static void OnSpinChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (ProgressRing)d;
        ring.UpdateSpin((bool)e.NewValue && ring.IsVisible);
    }

    private void UpdateSpin(bool on)
    {
        if (!on)
        {
            _spin.BeginAnimation(RotateTransform.AngleProperty, null);
            return;
        }
        _spin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(950))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 4) return;

        double t = Math.Max(1.2, Thickness);
        double r = (size - t) * 0.5;
        var center = new Point(ActualWidth * 0.5, ActualHeight * 0.5);

        var track = new Pen(TrackBrush ?? new SolidColorBrush(Color.FromArgb(0x33, 0xD3, 0xE3, 0xFA)), t);
        track.Freeze();
        dc.DrawEllipse(null, track, center, r, r);

        // Clean 100-degree rounded arc
        double startRad = -Math.PI * 0.5;
        double endRad = startRad + Math.PI * 0.6;
        var p0 = new Point(center.X + Math.Cos(startRad) * r, center.Y + Math.Sin(startRad) * r);
        var p1 = new Point(center.X + Math.Cos(endRad) * r, center.Y + Math.Sin(endRad) * r);

        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            ctx.BeginFigure(p0, false, false);
            ctx.ArcTo(p1, new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();

        var active = new Pen(StrokeBrush ?? new SolidColorBrush(Color.FromRgb(0x66, 0xD7, 0xFF)), t)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        active.Freeze();
        dc.DrawGeometry(null, active, arc);
    }
}
