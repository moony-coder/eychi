using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Eychi.Services;

/// <summary>A subtle click-through OpenSky ice/blue highlight ring around one control ("here it is"). Never captures clicks.</summary>
public static class Highlight
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    private static Window? _window;
    private static DispatcherTimer? _timer;

    /// <summary>A frame that follows a drag: made once, then only resized (screen pixels).</summary>
    public static void Stretch(Rect box)
    {
        if (_window == null) Show(box, 30);
        SetWindowPos(new WindowInteropHelper(_window!).Handle, new IntPtr(-1), (int)box.X, (int)box.Y, Math.Max(1, (int)box.Width), Math.Max(1, (int)box.Height), 0x10);
    }

    public static void Show(Rect box, double seconds = 8, bool round = false)
    {
        Close();
        var frame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0x66, 0xD7, 0xFF)),
            BorderThickness = new Thickness(2.2),
            Background = new SolidColorBrush(Color.FromArgb(0x16, 0x17, 0x63, 0xE6)),
            CornerRadius = new CornerRadius(round ? Math.Max(box.Width, box.Height) / 2 : 12),
            Opacity = 0,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 0,
                Color = Color.FromRgb(0x26, 0x8B, 0xFF),
                Opacity = 0.45
            }
        };
        var w = _window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Width = 10,
            Height = 10,
            Content = frame
        };
        var h = new WindowInteropHelper(w).EnsureHandle();
        SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x08000000 | 0x80); // click-through, no focus, no Alt+Tab
        w.Show();
        int pad = round ? 0 : 7;
        SetWindowPos(h, new IntPtr(-1), (int)box.X - pad, (int)box.Y - pad, (int)box.Width + 2 * pad, (int)box.Height + 2 * pad, 0x10);
        frame.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _timer.Tick += (_, _) => Close();
        _timer.Start();
    }

    public static void Close()
    {
        _timer?.Stop();
        _timer = null;
        var w = _window;
        _window = null;
        try { w?.Close(); } catch (InvalidOperationException) { /* already closed */ }
    }
}
