using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
namespace Eychi.Services;

/// <summary>Turns a file into plain text the AI can read: text files, Word, Excel, PowerPoint, PDF (with OCR fallback for scans), and photos (OCR).</summary>
public static class DocReader
{
    private static readonly string[] TextExt = [".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".log", ".srt", ".yaml", ".yml", ".ini", ".rtf", ".py", ".cs", ".js", ".css", ".sql", ".tex"];
    public static readonly string[] ImageExt = [".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp"];

    /// <summary>Windows OCR hooks (plugged in by App.xaml.cs; null on non-Windows tests unless faked).</summary>
    public static Func<string, int, CancellationToken, Task<string>>? OcrPdf { get; set; }
    public static Func<string, CancellationToken, Task<string>>? OcrImage { get; set; }

    public static async Task<string> ReadAsync(string path, int maxChars, int maxPages = 60, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ImageExt.Contains(ext))
        {
            if (OcrImage == null) throw new ToolException($"Reading text from {ext} images requires Windows on-device OCR (not available here).");
            string raw;
            try { raw = await OcrImage(path, ct); }
            catch (IOException e) { throw FriendlyIo(e); }
            catch (UnauthorizedAccessException) { throw new ToolException("Permission denied: Eychi is not allowed to open this image."); }
            if (string.IsNullOrWhiteSpace(raw)) throw new ToolException("No readable text was found in this image.");
            return Arg.Cut(FlagUnclearLines(ScreenText.Mask(raw.Trim())), maxChars);
        }
        if (ext == ".pdf")
        {
            string text; int pages; bool unreadable;
            try { text = PdfText.Extract(path, maxPages, out pages, out unreadable); }
            catch (IOException e) { throw FriendlyIo(e); }
            catch (UnauthorizedAccessException) { throw new ToolException("Permission denied: Eychi is not allowed to open this PDF."); }
            if (Regex.Replace(text, @"--- Page \d+ ---|\s", "").Length < 20)
            {
                if (OcrPdf == null)
                    throw new ToolException($"This PDF ({pages} pages) has no readable text. It looks like a scan; OCR is available on Windows only.");
                string ocr;
                try { ocr = await OcrPdf(path, Math.Min(maxPages, 20), ct); }
                catch (IOException e) { throw FriendlyIo(e); }
                catch (UnauthorizedAccessException) { throw new ToolException("Permission denied: Eychi is not allowed to open this PDF."); }
                if (string.IsNullOrWhiteSpace(Regex.Replace(ocr, @"--- Page \d+ \(OCR\) ---|\s", "")))
                    throw new ToolException($"This PDF ({pages} pages) looks like a scan and Windows OCR found no readable text. Ask the user for a clearer copy or a text version.");
                return Arg.Cut(FlagUnclearLines(ScreenText.Mask(ocr.Trim())), maxChars);
            }
            if (unreadable) text += "\n[Note: some text in this PDF uses fonts Eychi cannot decode, so parts may be missing.]";
            return Arg.Cut(text.Trim(), maxChars);
        }
        return await Task.Run(() => Read(path, maxChars, maxPages), ct);
    }

    public static string Read(string path, int maxChars, int maxPages = 60)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        string text;
        try
        {
            switch (ext)
            {
                case ".docx": text = Docx_(path); break;
                case ".xlsx": text = Xlsx_(path); break;
                case ".pptx": text = Pptx_(path); break;
                case ".pdf":
                    text = PdfText.Extract(path, maxPages, out var pages, out var unreadable);
                    if (Regex.Replace(text, @"--- Page \d+ ---|\s", "").Length < 20)
                        throw new ToolException($"This PDF ({pages} pages) has no readable text. It is probably a scan (pictures of pages). Ask the user for a text version or open it via read_file OCR on Windows.");
                    if (unreadable) text += "\n[Note: some text in this PDF uses fonts Eychi cannot decode, so parts may be missing.]";
                    break;
                case ".doc" or ".xls" or ".ppt":
                    throw new ToolException($"Old {ext} files cannot be read directly. Ask the user to save it as {ext}x (Word/Excel/PowerPoint: File → Save As).");
                default:
                    if (ImageExt.Contains(ext)) throw new ToolException($"Reading text from {ext} images requires Windows OCR (use read_file).");
                    if (ext.Length > 0 && !TextExt.Contains(ext)) throw UnsupportedMessage(ext);
                    text = ReadText(path);
                    if (ext is ".html" or ".htm") text = WebTools.HtmlToText(text);
                    break;
            }
        }
        catch (IOException e) { throw FriendlyIo(e); }
        catch (UnauthorizedAccessException) { throw new ToolException("Permission denied: Eychi is not allowed to open this file."); }
        return Arg.Cut(text.Trim(), maxChars);
    }

    /// <summary>Marks OCR lines that contain replacement characters or heavy symbol noise so unclear Uzbek/scanned text is never presented as certain.</summary>
    public static string FlagUnclearLines(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        int flagged = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("--- Page ", StringComparison.Ordinal)) continue;
            bool hasReplacement = line.Contains('\uFFFD');
            int nonSpace = line.Count(c => !char.IsWhiteSpace(c));
            int symbols = line.Count(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c) && c is not ('.' or ',' or ':' or ';' or '!' or '?' or '-' or '–' or '—' or '(' or ')' or '"' or '\'' or '‘' or '’' or '«' or '»' or '/'));
            bool noisy = nonSpace >= 6 && symbols * 100 / nonSpace >= 35;
            if (hasReplacement || noisy)
            {
                lines[i] = lines[i] + " [? unclear]";
                flagged++;
            }
        }
        var result = string.Join('\n', lines);
        if (flagged > 0)
            result += $"\n[OCR warning: {flagged} line(s) looked unclear (marked [? unclear]). Windows OCR may misread Uzbek diacritics (o‘, g‘, sh, ch) or smudges — verify against the original.]";
        else
            result += "\n[OCR note: read by on-device OCR; double-check Uzbek apostrophes/diacritics and numbers if critical.]";
        return result;
    }

    private static ToolException UnsupportedMessage(string ext) => ext switch
    {
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => new ToolException($"{ext} is a compressed archive. Extract it first, then read the files inside."),
        ".mp3" or ".wav" or ".m4a" or ".ogg" or ".flac" => new ToolException($"{ext} is an audio file; Eychi cannot transcribe audio files yet."),
        ".mp4" or ".avi" or ".mkv" or ".mov" or ".wmv" => new ToolException($"{ext} is a video file; Eychi cannot read video files yet."),
        ".exe" or ".dll" or ".msi" or ".sys" => new ToolException($"{ext} is a program/binary file, not a readable document."),
        ".lnk" => new ToolException(".lnk is a Windows shortcut, not a document."),
        _ => new ToolException($"Unsupported file format ({ext}). Eychi reads .docx, .xlsx, .pptx, .pdf (including scans on Windows), images (.png/.jpg/.bmp/.tif/.webp), and plain text files.")
    };

    private static ToolException FriendlyIo(IOException e)
    {
        int code = e.HResult & 0xFFFF;
        if (code is 32 or 33) // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
            return new ToolException("This file is locked by another program. Close it in Word, Excel, or the PDF viewer and try again.");
        return new ToolException("Could not read this file: " + e.Message);
    }

    private static string ReadText(string path)
    {
        var bytes = ReadShared(path);
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    private static ZipArchive OpenZip(string path)
    {
        try { return new ZipArchive(new MemoryStream(ReadShared(path)), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new ToolException("The file is damaged or password-protected. Ask the user for an unprotected or repaired copy."); }
    }

    private static XmlReader Xr(ZipArchiveEntry e) => XmlReader.Create(e.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    private static string Docx_(string path)
    {
        using var zip = OpenZip(path);
        var e = zip.GetEntry("word/document.xml") ?? throw new ToolException("Not a valid Word document.");
        var sb = new StringBuilder();
        using var r = Xr(e);
        while (r.Read())
        {
            if (r.NodeType == XmlNodeType.Element)
            {
                if (r.LocalName == "t" && !r.IsEmptyElement) sb.Append(r.ReadElementContentAsString());
                else if (r.LocalName == "tab") sb.Append('\t');
                else if (r.LocalName == "br") sb.Append('\n');
            }
            else if (r.NodeType == XmlNodeType.EndElement)
            {
                if (r.LocalName == "p") sb.Append('\n');
                else if (r.LocalName == "tc") sb.Append(" | ");
            }
        }
        return sb.ToString();
    }

    private static string Pptx_(string path)
    {
        using var zip = OpenZip(path);
        var slides = zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^ppt/slides/slide\d+\.xml$"))
            .OrderBy(e => int.Parse(Regex.Match(e.FullName, @"\d+").Value)).ToList();
        if (slides.Count == 0) throw new ToolException("Not a valid PowerPoint file.");
        var sb = new StringBuilder();
        int n = 0;
        foreach (var s in slides)
        {
            sb.Append($"\n--- Slide {++n} ---\n");
            using var r = Xr(s);
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !r.IsEmptyElement) sb.Append(r.ReadElementContentAsString());
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "p") sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    private static string Xlsx_(string path)
    {
        using var zip = OpenZip(path);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var r = Xr(ss);
            var cur = new StringBuilder();
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !r.IsEmptyElement) cur.Append(r.ReadElementContentAsString());
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "si") { shared.Add(cur.ToString()); cur.Clear(); }
            }
        }
        var names = new List<(string name, string rid)>();
        if (zip.GetEntry("xl/workbook.xml") is { } wb)
        {
            using var r = Xr(wb);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet")
                    names.Add((r.GetAttribute("name") ?? "Sheet", r.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships") ?? ""));
        }
        var targets = new Dictionary<string, string>();
        if (zip.GetEntry("xl/_rels/workbook.xml.rels") is { } rels)
        {
            using var r = Xr(rels);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship")
                    targets[r.GetAttribute("Id") ?? ""] = (r.GetAttribute("Target") ?? "").TrimStart('/');
        }
        var sb = new StringBuilder();
        int idx = 0;
        foreach (var (name, rid) in names)
        {
            idx++;
            var t = targets.GetValueOrDefault(rid) ?? $"worksheets/sheet{idx}.xml";
            var entry = zip.GetEntry(t.StartsWith("xl/") ? t : "xl/" + t);
            if (entry == null) continue;
            sb.Append($"\n=== Sheet: {name} ===\n");
            using var r = Xr(entry);
            int rows = 0, col = 0;
            string type = "";
            var cells = new SortedDictionary<int, string>();
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "row") cells.Clear();
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "c")
                {
                    type = r.GetAttribute("t") ?? "";
                    col = 0;
                    foreach (var ch in (r.GetAttribute("r") ?? "").TakeWhile(char.IsLetter)) col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
                    col--;
                }
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "f" && !r.IsEmptyElement)
                    cells[col] = "=" + r.ReadElementContentAsString();
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "v" && !r.IsEmptyElement)
                {
                    var v = r.ReadElementContentAsString();
                    cells[col] = type == "s" && int.TryParse(v, out var si) && si < shared.Count ? shared[si] : v;
                }
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && type == "inlineStr" && !r.IsEmptyElement)
                    cells[col] = r.ReadElementContentAsString();
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "row")
                {
                    if (cells.Count > 0)
                    {
                        var parts = new List<string>();
                        for (int c = 0; c <= cells.Keys.Max(); c++) parts.Add(cells.GetValueOrDefault(c, ""));
                        sb.Append(string.Join("|", parts)).Append('\n');
                    }
                    if (++rows >= 500) { sb.Append("[…more rows not shown]\n"); break; }
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>Reads a file that Word or Excel still has open (they allow readers only if the reader allows writers).</summary>
    internal static byte[] ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var m = new MemoryStream();
        f.CopyTo(m);
        return m.ToArray();
    }
}
