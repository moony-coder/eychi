using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Windows.Automation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
namespace Eychi.Services;

/// <summary>Reading the window with the OCR built into Windows: on this PC, no picture sent anywhere. For windows that publish no controls.</summary>
public static partial class UiTools
{
    // English first: Uzbek (Latin) has no OCR pack of its own, and a Cyrillic engine would garble it
    // Russian needs its own reader (the "Russian" language pack in Windows settings); null = it is not installed
    private static OcrEngine? NewOcr(string lang) => lang == "ru"
        ? OcrEngine.TryCreateFromLanguage(new Language("ru"))
        : OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    private static async Task<List<OcrRow>> Recognize(View v, string lang, CancellationToken ct)
    {
        var engine = NewOcr(lang) ?? throw new ToolException(lang == "ru"
            ? "Windows has no Russian text recognition installed. Use look_screen." : "Windows has no text-recognition language installed. Use look_screen.");
        double k = Math.Min(1.0, (double)OcrEngine.MaxImageDimension / Math.Max(v.W, v.H));
        using var full = new System.Drawing.Bitmap(v.W, v.H, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(v.X, v.Y, 0, 0, full.Size);
        using var shot = new System.Drawing.Bitmap(full, Math.Max(1, (int)(v.W * k)), Math.Max(1, (int)(v.H * k)));
        var data = shot.LockBits(new System.Drawing.Rectangle(0, 0, shot.Width, shot.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        byte[] pixels;
        try { pixels = new byte[shot.Width * shot.Height * 4]; Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
        finally { shot.UnlockBits(data); }
        using var picture = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, shot.Width, shot.Height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(picture).AsTask(ct);
        return result.Lines.Select(l => new OcrRow(l.Words.Select(w =>
            new OcrWordBox(w.Text, w.BoundingRect.X / k, w.BoundingRect.Y / k, w.BoundingRect.Width / k, w.BoundingRect.Height / k)).ToList())).ToList();
    }

    /// <summary>Reads the front window. Its area becomes the "last picture", so the 0-1000 coordinates also work with the mouse tools.</summary>
    private static async Task<(List<OcrRow> rows, View view)> ReadWindowOcr(ToolContext ctx, string lang = "")
    {
        if (!HasTarget) throw new ToolException("No app window is in front.");
        BringTarget();
        await Task.Delay(120, ctx.Ct);
        var d = Desktop();
        var box = AutomationElement.FromHandle(_target).Current.BoundingRectangle;
        if (box.IsEmpty) throw new ToolException("The window has no visible area.");
        int x = Math.Max(d.X, (int)box.X), y = Math.Max(d.Y, (int)box.Y);
        var view = new View(x, y, Math.Min(d.X + d.W, (int)box.Right) - x, Math.Min(d.Y + d.H, (int)box.Bottom) - y);
        if (view.W < 8 || view.H < 8) throw new ToolException("The window is not on the screen.");
        var rows = await Task.Run(() => Recognize(view, lang, ctx.Ct), ctx.Ct);
        _view = view;
        ctx.Log?.Write("ocr", $"{rows.Count} lines");
        return (rows, view);
    }

    /// <summary>Captures <paramref name="v"/> with numbered OCR badges drawn on likely targets (Part 9 Set-of-Mark).</summary>
    private static (string dataUrl, ScreenFrame frame) CaptureMarked(View v, IReadOnlyList<MarkTarget> marks)
    {
        using var full = new System.Drawing.Bitmap(v.W, v.H, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(v.X, v.Y, 0, 0, new System.Drawing.Size(v.W, v.H));
        double k = Math.Min(1.0, 1280.0 / Math.Max(v.W, v.H));
        using var small = new System.Drawing.Bitmap(Math.Max(1, (int)(v.W * k)), Math.Max(1, (int)(v.H * k)), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, 0, 0, small.Width, small.Height);
            using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(220, 229, 57, 53), 1.5f);
            using var badgeBg = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(235, 211, 47, 47));
            using var badgeFg = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            using var font = new System.Drawing.Font("Segoe UI", 8.5f, System.Drawing.FontStyle.Bold);
            foreach (var m in marks)
            {
                float bx = (float)(m.X * k), by = (float)(m.Y * k), bw = Math.Max(6, (float)(m.W * k)), bh = Math.Max(6, (float)(m.H * k));
                g.DrawRectangle(pen, bx, by, bw, bh);
                var label = m.Id.ToString();
                var sz = g.MeasureString(label, font);
                float lx = Math.Max(0, Math.Min(small.Width - sz.Width - 2, bx - 2));
                float ly = Math.Max(0, by - sz.Height * 0.7f);
                g.FillRectangle(badgeBg, lx, ly, sz.Width + 2, sz.Height - 1);
                g.DrawString(label, font, badgeFg, lx + 1, ly);
            }
        }
        var jpeg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
        using var parameters = new System.Drawing.Imaging.EncoderParameters(1);
        parameters.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 68L);
        using var ms = new MemoryStream();
        small.Save(ms, jpeg, parameters);
        return ("data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()), Signature(small, v));
    }

    /// <summary>The middle step between the control list and a screenshot. Null = OCR is not available or found too little.</summary>
    private static async Task<string?> OcrFallback(ToolContext ctx)
    {
        try
        {
            var (rows, view) = await ReadWindowOcr(ctx);
            if (!ScreenText.Enough(rows)) return null;
            var marks = ScreenText.BuildMarks(rows);
            if (marks.Count >= 3)
            {
                try
                {
                    var (url, frame) = await Task.Run(() => CaptureMarked(view, marks), ctx.Ct);
                    ctx.Marks = new ScreenMarkSet(marks, view.X, view.Y, view.W, view.H);
                    ctx.OfferScreenshot(url, frame);
                    ctx.Log?.Write("ocr-marks", $"{marks.Count} marks");
                    return " Few controls, so OCR drew numbers on the window (click one with mouse_click mark:N, or screen_text click:'words'):\n" + FileTools.Untrusted("screen marks", ScreenText.FormatMarks(marks));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException) { }
            }
            return " Few controls, so the window's text was read on this PC (click one with screen_text click:'words'):\n" + FileTools.Untrusted("screen text", ScreenText.Format(rows, view.W, view.H));
        }
        catch (Exception e) when (e is ToolException or COMException or ElementNotAvailableException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or ExternalException) { return null; }
    }

    private static void RegisterOcr(ToolRegistry r)
    {
        r.Add(new ToolDef("screen_text",
            "Read the text of the front window with on-device OCR, for windows where screen_snapshot finds no controls. click:'words' clicks those words.",
            Arg.Schema("""{"type":"object","properties":{"query":{"type":"string","description":"only lines containing this"},"click":{"type":"string","description":"click these words"},"lang":{"type":"string","enum":["en","ru"]}}}"""),
            a => "Ekrandagi matn o‘qilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                var click = a.Str("click", false, 100).Trim();
                var lang = a.Str("lang", false, 5);
                if (lang.Length == 0 && ControlText.IsCyrillic(click + a.Str("query", false, 80))) lang = "ru";
                var (rows, view) = await ReadWindowOcr(ctx, lang);
                if (click.Length == 0)
                {
                    var text = ScreenText.Format(rows, view.W, view.H, a.Str("query", false, 80).Trim());
                    return text.Length == 0 ? "OK. No matching text found. Use look_screen (need_tools pixel) to see the picture."
                        : $"OK. Window «{Arg.Cut(TargetTitle(), 80)}»:\n" + FileTools.Untrusted("screen text", text);
                }
                var hits = ScreenText.Find(rows, click);
                if (hits.Count == 0) throw new ToolException($"The words '{click}' are not on the screen. Call screen_text without click to see what is there.");
                if (hits.Count > 1) throw new ToolException($"'{click}' is on the screen {hits.Count} times: " + string.Join("; ", hits.Take(6).Select(h => $"«{Arg.Cut(ScreenText.Mask(h.Row), 60)}»")) + ". Give more words around the one you mean.");
                var (cx, cy) = ScreenText.Centre(hits[0].Words);
                int px = view.X + (int)Math.Round(cx), py = view.Y + (int)Math.Round(cy);
                var (name, password, _) = await ElementAt(px, py, ctx.Ct);
                if (password) throw new ToolException("That is a password field. Eychi never clicks inside those.");
                var label = click + " " + hits[0].Row + " " + name;
                if (RiskyName.IsMatch(label) || RiskWords.Element(null, label))
                    await ctx.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{Arg.Cut(hits[0].Row, 80)}» — {Arg.Cut(TargetTitle(), 60)}", null, true, BrowserSession.Consequential.IsMatch(hits[0].Row)));
                GuardSendButton(ctx, hits[0].Row);
                await MoveAndClick(px, py, false, false, ctx, "Bosilmoqda: " + Arg.Cut(click, 40), 24);
                ctx.Log?.Write("click", "ocr " + Arg.Cut(click, 50));
                return $"OK. Clicked the words «{click}»." + await Observe(ctx);
            }));
    }
}
