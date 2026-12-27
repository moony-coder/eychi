using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Eychi;

/// <summary>
/// Base of Eychi's OpenSky windows: dark immersive Windows 11 Mica backdrop with native rounded corners and shadow.
/// On older Windows it falls back to a solid deep night-navy surface.
/// </summary>
public class ShellWindow : Window
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }

    private static readonly Color Solid = Color.FromRgb(0x0A, 0x14, 0x2C);

    public ShellWindow()
    {
        Background = new SolidColorBrush(Solid);
        ResizeMode = ResizeMode.CanResize;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            int on = 1; // dark title bar / immersive dark backdrop
            DwmSetWindowAttribute(h, 20, ref on, 4);
            TryMica(h);
            var area = SystemParameters.WorkArea;
            MaxHeight = double.PositiveInfinity;
            if (Height > area.Height) { Height = area.Height; Top = area.Top; }
            if (Width > area.Width) { Width = area.Width; Left = area.Left; }
        };
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        FontFamily = Motion.Ui;

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, _) => Close()));
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && this is not HomeWindow) { Close(); e.Handled = true; } };
    }

    private void TryMica(IntPtr h)
    {
        try
        {
            if (Environment.OSVersion.Version.Build < 22621) return;
            int backdrop = 2; // Mica
            if (DwmSetWindowAttribute(h, 38, ref backdrop, 4) != 0) return;
            var src = HwndSource.FromHwnd(h);
            if (src?.CompositionTarget == null) return;
            src.CompositionTarget.BackgroundColor = Colors.Transparent;
            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(h, ref m) != 0) return;
            Background = Brushes.Transparent;
        }
        catch (Exception) { /* keep solid OpenSky navy fallback */ }
    }
}
