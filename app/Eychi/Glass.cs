using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Eychi;

/// <summary>Real Windows 11 dark backdrop blur (acrylic / Mica) with native rounded corners and shadow. Needs 22H2 (build 22621) or newer.</summary>
public static class Glass
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }

    public const int Mica = 2, Acrylic = 3;
    public static bool Supported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>Call once the window has a handle (SourceInitialized). Returns false if anything failed, so the caller can keep a solid OpenSky navy fill.</summary>
    public static bool Apply(Window w, int backdrop, bool roundCorners = true)
    {
        try
        {
            if (!Supported) return false;
            var h = new WindowInteropHelper(w).Handle;
            int on = 1; DwmSetWindowAttribute(h, 20, ref on, 4);                      // dark immersive frame for OpenSky Night
            if (roundCorners) { int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4); } // DWMWCP_ROUND
            if (DwmSetWindowAttribute(h, 38, ref backdrop, 4) != 0) return false;     // system backdrop
            var src = HwndSource.FromHwnd(h);
            if (src?.CompositionTarget == null) return false;
            src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            return DwmExtendFrameIntoClientArea(h, ref m) == 0;
        }
        catch (Exception) { return false; }
    }
}
