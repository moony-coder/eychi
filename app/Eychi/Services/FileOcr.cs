using System.Text;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
namespace Eychi.Services;

/// <summary>On-device Windows OCR for photos and scanned PDF pages (no cloud upload, uses built-in Windows 10/11 APIs).</summary>
public static class FileOcr
{
    private static OcrEngine Engine() =>
        OcrEngine.TryCreateFromLanguage(new Language("en-US"))
        ?? OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new ToolException("Windows has no OCR language pack installed. Install English (US) in Windows Settings → Time & Language.");

    private static async Task<string> RecognizeStreamAsync(IRandomAccessStream stream, OcrEngine engine, CancellationToken ct)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct);
        var max = (double)OcrEngine.MaxImageDimension;
        var transform = new BitmapTransform();
        if (decoder.PixelWidth > max || decoder.PixelHeight > max)
        {
            double k = max / Math.Max(decoder.PixelWidth, decoder.PixelHeight);
            transform.ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * k));
            transform.ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * k));
        }
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(ct);
        var res = await engine.RecognizeAsync(bitmap).AsTask(ct);
        return string.Join('\n', res.Lines.Select(l => l.Text));
    }

    public static async Task<string> ReadImageAsync(string path, CancellationToken ct)
    {
        var engine = Engine();
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct);
        using var stream = await file.OpenReadAsync().AsTask(ct);
        return await RecognizeStreamAsync(stream, engine, ct);
    }

    public static async Task<string> ReadPdfAsync(string path, int maxPages, CancellationToken ct)
    {
        var engine = Engine();
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct);
        PdfDocument doc;
        try { doc = await PdfDocument.LoadFromFileAsync(file).AsTask(ct); }
        catch (Exception e) when (e.HResult == unchecked((int)0x80070005) || e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolException("This PDF is password-protected or cannot be rendered.");
        }
        uint count = Math.Min(doc.PageCount, (uint)Math.Clamp(maxPages, 1, 20));
        var sb = new StringBuilder();
        for (uint i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var page = doc.GetPage(i);
            using var stream = new InMemoryRandomAccessStream();
            double targetW = Math.Min(1800, OcrEngine.MaxImageDimension);
            var opts = new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(600, Math.Min(targetW, page.Size.Width * 2)) };
            await page.RenderToStreamAsync(stream, opts).AsTask(ct);
            stream.Seek(0);
            var text = await RecognizeStreamAsync(stream, engine, ct);
            sb.Append($"\n--- Page {i + 1} (OCR) ---\n").Append(text);
        }
        if (doc.PageCount > count) sb.Append($"\n[…stopped OCR after {count} of {doc.PageCount} pages]");
        return sb.ToString().Trim();
    }
}
