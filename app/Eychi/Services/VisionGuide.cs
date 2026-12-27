using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace Eychi.Services;

/// <summary>
/// Captures an in-memory overview frame + crisp cursor spotlight crop (never writes PNGs to disk),
/// asks Gemini Vision (REST), draws a click-through Highlight ring if returned, and shows the answer on Island.
/// </summary>
public static class VisionGuide
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
    private static readonly GeminiVision Client = new();

    public static async Task<bool> TryAnswerAsync(
        string question,
        TeacherAsk.Kind kind,
        string pointedText,
        Rect? uiaBox,
        string? model,
        Dispatcher ui,
        Action<string, string>? onAnswer = null,
        CancellationToken ct = default)
    {
        if (GeminiVision.Key() is null) return false;

        byte[] overview;
        byte[]? crop = null;
        int dx, dy, dw, dh;
        string winTitle;
        int normX, normY;

        try
        {
            (dx, dy, dw, dh) = DesktopBounds();
            if (dw < 8 || dh < 8) return false;
            GetCursorPos(out var pt);
            winTitle = ForegroundTitle();
            normX = (pt.X - dx) * 1000 / Math.Max(1, dw);
            normY = (pt.Y - dy) * 1000 / Math.Max(1, dh);

            overview = CaptureOverview(dx, dy, dw, dh, maxLongSide: 1280, quality: 72);
            crop = CaptureCursorCrop(pt.X, pt.Y, dx, dy, dw, dh, cropSize: 512, quality: 80);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            Diagnostics.Note("vision.log", "capture failed: " + ex.Message);
            return false;
        }

        await ui.InvokeAsync(() => Island.Voice("Ekranga qaralyapti…", starting: true));

        var note = $"window=\"{Arg.Cut(winTitle, 90)}\"; cursor=({normX},{normY})/1000" +
                   (string.IsNullOrWhiteSpace(pointedText) ? "" : $"; under_cursor={Arg.Cut(pointedText, 240)}");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await Client.AskAsync(
            question,
            overview,
            crop,
            note,
            kind,
            model: model,
            previousAnswer: TeacherAsk.LastAnswer,
            ct: ct);
        sw.Stop();

        if (result.Error != null || string.IsNullOrWhiteSpace(result.Answer))
        {
            Diagnostics.Note("vision.log", $"fallback ({sw.ElapsedMilliseconds}ms): {result.Error ?? "empty"}");
            await ui.InvokeAsync(() => Island.Voice(null));
            return false;
        }

        Diagnostics.Note("vision.log", $"ok ({sw.ElapsedMilliseconds}ms) hl={(result.Highlight != null)} q={Arg.Cut(question, 80)}");
        TeacherAsk.LastAnswer = result.Answer;
        new ActivityLog().Write("vision", Arg.Cut(question, 80));

        await ui.InvokeAsync(() =>
        {
            Island.Voice(null);
            if (result.Highlight is { } h)
            {
                var rect = new Rect(
                    dx + h.X * dw / 1000.0,
                    dy + h.Y * dh / 1000.0,
                    Math.Max(18, h.Width * dw / 1000.0),
                    Math.Max(18, h.Height * dh / 1000.0));
                Highlight.Show(rect, 9, h.Round);
            }
            else if (uiaBox is { } b && kind is TeacherAsk.Kind.What or TeacherAsk.Kind.Press)
            {
                Highlight.Show(b, 6);
            }

            var actions = new List<(string, Action)>();
            if (result.Highlight != null || uiaBox != null)
                actions.Add(("Ramkani yopish", Highlight.Close));
            Island.Card("Ko‘rish yordami", result.Answer, actions);
            onAnswer?.Invoke("Ko‘rish yordami", result.Answer);
        });

        return true;
    }

    private static (int X, int Y, int W, int H) DesktopBounds()
    {
        int w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        return w > 0 && h > 0
            ? (GetSystemMetrics(76), GetSystemMetrics(77), w, h)
            : (0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
    }

    private static string ForegroundTitle()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "";
        var sb = new StringBuilder(256);
        return GetWindowText(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    private static byte[] CaptureOverview(int x, int y, int w, int h, int maxLongSide, long quality)
    {
        using var full = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(full))
            g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));

        double k = Math.Min(1.0, maxLongSide / (double)Math.Max(w, h));
        int sw = Math.Max(1, (int)Math.Round(w * k));
        int sh = Math.Max(1, (int)Math.Round(h * k));
        using var small = new Bitmap(sw, sh, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, 0, 0, sw, sh);
        }
        return EncodeJpeg(small, quality);
    }

    private static byte[] CaptureCursorCrop(int cursorX, int cursorY, int screenX, int screenY, int screenW, int screenH, int cropSize, long quality)
    {
        var (cx, cy, cw, ch) = GeminiVision.CursorCropRect(cursorX, cursorY, screenX, screenY, screenW, screenH, cropSize);
        using var crop = new Bitmap(cw, ch, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(crop))
        {
            g.CopyFromScreen(cx, cy, 0, 0, new System.Drawing.Size(cw, ch));
            int px = Math.Clamp(cursorX - cx, 0, cw - 1);
            int py = Math.Clamp(cursorY - cy, 0, ch - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var outer = new Pen(Color.FromArgb(220, 0, 0, 0), 3.5f);
            using var inner = new Pen(Color.FromArgb(245, 102, 215, 255), 2f);
            g.DrawEllipse(outer, px - 10, py - 10, 20, 20);
            g.DrawEllipse(inner, px - 10, py - 10, 20, 20);
            using var dot = new SolidBrush(Color.FromArgb(255, 255, 200, 97));
            g.FillEllipse(dot, px - 2.5f, py - 2.5f, 5f, 5f);
        }
        return EncodeJpeg(crop, quality);
    }

    private static byte[] EncodeJpeg(Bitmap bmp, long quality)
    {
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using var ms = new MemoryStream();
        bmp.Save(ms, JpegCodec, ep);
        return ms.ToArray();
    }
}
