using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Eychi.Services;

/// <summary>
/// Unmistakable bottom-center floating volume/brightness HUD (macOS / Windows 11 style).
/// Click-through, never steals focus, smoothly animates between repeated changes, and stays visible in screen recordings.
/// </summary>
public static class HudOsd
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

    private const double BarWidth = 196;
    private static Window? _window;
    private static Border? _root, _fill;
    private static TextBlock? _title, _value;
    private static System.Windows.Shapes.Path? _icon;
    private static DispatcherTimer? _timer;
    private static bool _hiding;

    public static void Show(string kind, string label, int percent, string colorHex, int ms = 2400)
    {
        int pct = Math.Clamp(percent, 0, 100);
        Ensure();

        var accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));
        accent.Freeze();

        _title!.Text = label;
        _value!.Text = $"{pct}%";
        _fill!.Background = accent;
        _icon!.Stroke = accent;
        _icon.Data = Geometry.Parse(kind switch
        {
            "brightness" => "M12,7 A5,5 0 1,1 11.99,7 M12,2 L12,4.2 M12,19.8 L12,22 M4.2,12 L2,12 M22,12 L19.8,12 M5.6,5.6 L7.1,7.1 M16.9,16.9 L18.4,18.4 M18.4,5.6 L16.9,7.1 M7.1,16.9 L5.6,18.4",
            "muted"      => "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16.5,9.5 L21,14 M21,9.5 L16.5,14",
            _            => "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16.5,8.5 C18.2,10.2 18.2,13.8 16.5,15.5 M19.2,6 C22.2,9 22.2,15 19.2,18"
        });

        double targetW = BarWidth * pct / 100.0;
        var barAnim = new DoubleAnimation(targetW, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _fill.BeginAnimation(FrameworkElement.WidthProperty, barAnim);

        if (!_window!.IsVisible || _hiding)
        {
            _hiding = false;
            _root!.BeginAnimation(UIElement.OpacityProperty, null);
            _root.Opacity = 0;
            _window.Show();
            Position();
            _root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        else
        {
            Position();
        }

        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        _timer.Tick += (_, _) => Hide();
        _timer.Start();
    }

    private static void Hide()
    {
        _timer?.Stop();
        if (_window == null || !_window.IsVisible || _hiding || _root == null) return;
        _hiding = true;
        var fade = new DoubleAnimation(_root.Opacity, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => { if (_hiding) { _window?.Hide(); _hiding = false; } };
        _root.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static void Position()
    {
        if (_window == null) return;
        var area = SystemParameters.WorkArea;
        _window.Left = area.Left + (area.Width - _window.ActualWidth) / 2;
        _window.Top = area.Bottom - _window.ActualHeight - 52;
    }

    private static void Ensure()
    {
        if (_window != null) return;

        var iconCanvas = new Canvas { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        _icon = new System.Windows.Shapes.Path
        {
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        iconCanvas.Children.Add(_icon);

        _title = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xF9, 0xFF)),
            Margin = new Thickness(0, 0, 0, 6)
        };

        _value = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            MinWidth = 44,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);

        _fill = new Border
        {
            Height = 8,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 0
        };
        var track = new Border
        {
            Width = BarWidth,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF)),
            ClipToBounds = true,
            Child = _fill
        };

        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(_title);
        middle.Children.Add(track);

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(iconCanvas);
        row.Children.Add(middle);
        row.Children.Add(_value);

        var bg = new LinearGradientBrush(Color.FromArgb(0xF2, 0x16, 0x24, 0x42), Color.FromArgb(0xF6, 0x0C, 0x14, 0x26), new Point(0.5, 0), new Point(0.5, 1));
        bg.Freeze();
        _root = new Border
        {
            Background = bg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xD3, 0xE3, 0xFA)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18, 13, 18, 13),
            Margin = new Thickness(12),
            Child = row
        };

        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            FontFamily = Motion.Ui,
            Content = _root
        };
        _window.SizeChanged += (_, _) => Position();
        var h = new WindowInteropHelper(_window).EnsureHandle();
        // WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW (click-through, zero focus steal, not in Alt+Tab)
        SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x08000000 | 0x80);
    }
}
