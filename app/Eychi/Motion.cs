using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Eychi;

/// <summary>Shared snappy motion curves, sliding glass nav indicator, and fluid card physics.</summary>
public static class Motion
{
    public static readonly FontFamily Ui = new(new Uri("pack://application:,,,/Eychi;component/"), "./Fonts/#Inter, Segoe UI Variable Text, Segoe UI");

    public static IEasingFunction Out => new QuinticEase { EasingMode = EasingMode.EaseOut };
    public static IEasingFunction Smooth => new CubicEase { EasingMode = EasingMode.EaseOut };

    /// <summary>Silky zero-flash reveal for newly shown/added elements: fades cleanly from 0 with a subtle rise.</summary>
    public static void Reveal(FrameworkElement e, double rise = 6, int ms = 175)
    {
        if (e.RenderTransform is not TranslateTransform move || e.RenderTransform.IsFrozen)
        {
            move = new TranslateTransform(0, rise);
            e.RenderTransform = move;
        }
        else
        {
            move.BeginAnimation(TranslateTransform.YProperty, null);
        }

        e.BeginAnimation(UIElement.OpacityProperty, null);
        e.Opacity = 0;
        if (rise != 0)
            move.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out });
        else
            move.Y = 0;
        e.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1.0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Smooth });
    }

    /// <summary>Transform-only vertical glide (no opacity change) to pair safely inside an already-fading container.</summary>
    public static void Lift(FrameworkElement e, double rise = 8, int ms = 175)
    {
        if (e.RenderTransform is not TranslateTransform move || e.RenderTransform.IsFrozen)
        {
            move = new TranslateTransform(0, rise);
            e.RenderTransform = move;
        }
        else
        {
            move.BeginAnimation(TranslateTransform.YProperty, null);
        }
        move.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(rise, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out });
    }

    /// <summary>Crisp, calm press-sink and smooth ease-out release for custom card Borders (zero rubbery overshoot).</summary>
    public static void AttachCardPhysics(FrameworkElement el, double hoverScale = 1.015, double pressScale = 0.974)
    {
        var scale = new ScaleTransform(1, 1);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = scale;
        bool hovering = false;

        void AnimateScale(double to, int ms, IEasingFunction ease)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        }

        el.MouseEnter += (_, _) => { hovering = true; AnimateScale(hoverScale, 110, Out); };
        el.MouseLeave += (_, _) => { hovering = false; AnimateScale(1.0, 140, Out); };
        el.PreviewMouseLeftButtonDown += (_, _) => AnimateScale(pressScale, 48, Smooth);
        el.PreviewMouseLeftButtonUp += (_, _) => AnimateScale(hovering ? hoverScale : 1.0, 145, Out);
        el.LostMouseCapture += (_, _) => AnimateScale(hovering ? hoverScale : 1.0, 130, Out);
    }

    /// <summary>
    /// Attaches a single shared frosted-glass pill that glides smoothly behind the checked RadioButton
    /// inside a vertical StackPanel (replaces boxy per-item borders and side stripes).
    /// </summary>
    public static void AttachSlidingPill(Grid host, Panel stack, Border pill)
    {
        var move = new TranslateTransform(0, 0);
        pill.RenderTransform = move;
        pill.IsHitTestVisible = false;
        pill.VerticalAlignment = VerticalAlignment.Top;
        pill.Opacity = 0;

        RadioButton? Active() => stack.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);

        void Place(bool animate)
        {
            var rb = Active();
            if (rb == null)
            {
                pill.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(100)));
                return;
            }
            if (!rb.IsLoaded || rb.ActualHeight <= 0)
            {
                // Snap cleanly before first frame ticks (also covers offscreen layout renders)
                int idx = 0;
                double estY = 0;
                foreach (var child in stack.Children.OfType<FrameworkElement>())
                {
                    if (ReferenceEquals(child, rb)) break;
                    estY += (child.ActualHeight > 0 ? child.ActualHeight : 36) + child.Margin.Top + child.Margin.Bottom;
                    idx++;
                }
                if (idx >= 0)
                {
                    move.BeginAnimation(TranslateTransform.YProperty, null);
                    move.Y = estY;
                    pill.Height = rb.ActualHeight > 0 ? rb.ActualHeight : 36;
                    pill.Opacity = 1;
                }
                return;
            }

            var pt = rb.TranslatePoint(new Point(0, 0), host);
            double h = rb.ActualHeight;
            if (!animate || pill.Opacity < 0.05)
            {
                move.BeginAnimation(TranslateTransform.YProperty, null);
                pill.BeginAnimation(FrameworkElement.HeightProperty, null);
                move.Y = pt.Y;
                pill.Height = h;
                pill.BeginAnimation(UIElement.OpacityProperty, null);
                pill.Opacity = 1;
                return;
            }

            move.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(pt.Y, TimeSpan.FromMilliseconds(165)) { EasingFunction = Out });
            pill.BeginAnimation(FrameworkElement.HeightProperty,
                new DoubleAnimation(h, TimeSpan.FromMilliseconds(165)) { EasingFunction = Out });
            pill.BeginAnimation(UIElement.OpacityProperty, null);
            pill.Opacity = 1;
        }

        foreach (var rb in stack.Children.OfType<RadioButton>())
            rb.Checked += (_, _) => Place(animate: true);

        stack.Loaded += (_, _) => Place(animate: false);
        stack.SizeChanged += (_, _) => Place(animate: false);
        host.Dispatcher.BeginInvoke(() => Place(animate: false), System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
