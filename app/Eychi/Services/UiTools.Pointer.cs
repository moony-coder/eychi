using System.Windows;
using System.Windows.Automation;

namespace Eychi.Services;

public static partial class UiTools
{
    /// <summary>What is under the mouse pointer (name, kind, help, the thing around it). Empty on failure or a slow app.</summary>
    /// <summary>A small picture of the area around the pointer, so pictures, videos and drawings can be explained too.</summary>
    public static string? PictureAtPointer()
    {
        if (!GetCursorPos(out var p)) return null;
        var d = Desktop();
        int w = Math.Min(900, d.W), h = Math.Min(600, d.H);
        try { return Capture(new View(Math.Clamp(p.X - w / 2, d.X, d.X + d.W - w), Math.Clamp(p.Y - h / 2, d.Y, d.Y + d.H - h), w, h)).dataUrl; }
        catch (Exception e) { CrashLog.Write(e); return null; }
    }

    public static async Task<(string Text, Rect? Box)> AtPointerAsync()
    {
        if (!GetCursorPos(out var p)) return ("", null);
        var screen = Desktop();
        var at = $"mouse at x={(p.X - screen.X) * 1000 / Math.Max(1, screen.W)}, y={(p.Y - screen.Y) * 1000 / Math.Max(1, screen.H)} (0-1000 of the whole screen)";
        var read = Task.Run<(string, Rect?)>(() =>
        {
            try
            {
                var e = AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
                var c = e.Current;
                if (c.ProcessId == Environment.ProcessId || c.IsPassword) return ("", null);
                var parent = TreeWalker.ControlViewWalker.GetParent(e)?.Current.Name ?? "";
                var text = $"{c.LocalizedControlType} \"{Arg.Cut(c.Name ?? "", 120)}\"; help: {Arg.Cut(c.HelpText ?? "", 120)}; inside: \"{Arg.Cut(parent, 80)}\"; {at}";
                return (text, c.BoundingRectangle.IsEmpty ? null : c.BoundingRectangle);
            }
            catch (Exception) { return (at, null); } // the element vanished or the app refuses: ask without it
        });
        return await Task.WhenAny(read, Task.Delay(1200)) == read ? await read : (at, null);
    }
}
