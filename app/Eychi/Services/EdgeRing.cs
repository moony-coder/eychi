// Ported from openSkydive/src-tauri/src/ring.rs at fdd52e9a4b2fffcce89407aaf7065aeb835677df. Modified for Eychi.
// Apache-2.0, see third_party/openSkydive-LICENSE.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
namespace Eychi.Services;

/// <summary>Four thin strips around the main screen. They never take focus or clicks and are left out of screenshots.</summary>
public static class EdgeRing
{
    private const double Thick = 6;
    private static Window[]? _strips;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);

    /// <summary>Call on the UI thread.</summary>
    public static void Show(EdgeColor color)
    {
        if (color == EdgeColor.None)
        {
            if (_strips != null) foreach (var w in _strips) w.Hide();
            return;
        }
        var brush = new SolidColorBrush(color switch
        {
            EdgeColor.Working => Color.FromRgb(80, 170, 255),
            EdgeColor.Dry => Color.FromRgb(170, 210, 255),
            _ => Color.FromRgb(255, 176, 50),
        });
        _strips ??= [Strip(), Strip(), Strip(), Strip()];
        double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
        Rect[] places = [new(0, 0, sw, Thick), new(0, sh - Thick, sw, Thick), new(0, Thick, Thick, sh - 2 * Thick), new(sw - Thick, Thick, Thick, sh - 2 * Thick)];
        for (int i = 0; i < 4; i++)
        {
            var w = _strips[i];
            (w.Left, w.Top, w.Width, w.Height, w.Background) = (places[i].X, places[i].Y, places[i].Width, places[i].Height, brush);
            if (!w.IsVisible) w.Show();
        }
    }

    private static Window Strip()
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            ShowActivated = false, Topmost = true, MinWidth = 0, MinHeight = 0,
        };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            const int ExStyle = -20, Transparent = 0x20, ToolWindow = 0x80, Layered = 0x80000, NoActivate = 0x08000000;
            SetWindowLong(h, ExStyle, GetWindowLong(h, ExStyle) | Transparent | ToolWindow | Layered | NoActivate);
            SetLayeredWindowAttributes(h, 0, 255, 2); // a layered window shows nothing until its alpha is set
            SetWindowDisplayAffinity(h, 0x11);        // WDA_EXCLUDEFROMCAPTURE (Windows 10 2004+; ignored earlier)
        };
        return w;
    }
}
