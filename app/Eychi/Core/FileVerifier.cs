using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
namespace Eychi.Services;

/// <summary>What re-opening a finished file showed. Counts are read from the file itself, never from what the AI said it wrote.</summary>
public sealed class FileCheck
{
    public bool Ok => Problem.Length == 0;
    public string Problem { get; set; } = "";
    public string Kind { get; set; } = "";
    public long Bytes { get; set; }
    public int Slides, Sheets, Rows, Numbered, Bullets, Tables, TableRows, PageBreaks, Paragraphs;
    /// <summary>All text of a Word file (capped) so names can be looked up.</summary>
    public string Text { get; set; } = "";
    public string Summary { get; set; } = "";
}

/// <summary>
/// "Done" must mean "I opened the file again and it is really there": the file exists at its real path, is not empty, opens as what it claims to be
/// (a .docx/.xlsx/.pptx is a zip whose XML parts all parse) and holds the number of questions, slides, rows or certificates that were asked for.
/// </summary>
public static class FileVerifier
{
    private const int MaxText = 400_000;

    public static FileCheck Inspect(string path)
    {
        var c = new FileCheck();
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return Fail(c, "the file does not exist at " + path);
            var fi = new FileInfo(path);
            c.Bytes = fi.Length;
            if (fi.Length == 0) return Fail(c, "the file is empty (0 bytes)");
            var ext = Path.GetExtension(path).ToLowerInvariant();
            c.Kind = ext;
            switch (ext)
            {
                case ".docx": Docx_(path, c); break;
                case ".xlsx": Xlsx_(path, c); break;
                case ".pptx": Pptx_(path, c); break;
                default: Plain(path, c); break;
            }
        }
        catch (InvalidDataException e) { Fail(c, "the file does not open (" + e.Message + ")"); }
        catch (XmlException e) { Fail(c, "the file has broken XML (" + e.Message + ")"); }
        catch (IOException e) { Fail(c, "the file cannot be read (" + e.Message + ")"); }
        catch (UnauthorizedAccessException e) { Fail(c, "the file cannot be read (" + e.Message + ")"); }
        return c;
    }

    private static FileCheck Fail(FileCheck c, string why) { c.Problem = why; return c; }

    private static ZipArchive Open(string path) => new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), ZipArchiveMode.Read);

    private static XmlReader Xr(ZipArchiveEntry e) => XmlReader.Create(e.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

    /// <summary>Every XML part must parse; Word, Excel and PowerPoint refuse the whole file when one does not.</summary>
    private static void AllPartsParse(ZipArchive zip)
    {
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            using var r = Xr(e);
            while (r.Read()) { }
        }
    }

    private static void Docx_(string path, FileCheck c)
    {
        using var zip = Open(path);
        var doc = zip.GetEntry("word/document.xml");
        if (doc == null) { Fail(c, "this is not a Word file (word/document.xml is missing)"); return; }
        AllPartsParse(zip);
        var text = new StringBuilder();
        using (var r = Xr(doc))
        {
            bool inP = false, pHasText = false, pNum = false, pBullet = false;
            int inTbl = 0;
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element)
                {
                    switch (r.LocalName)
                    {
                        case "p": inP = true; pHasText = false; pNum = false; pBullet = false; break;
                        case "numId" when inP: if (r.GetAttribute("val", r.NamespaceURI) == "1") pBullet = true; else pNum = true; break;
                        case "t" when inP: { var t = r.ReadElementContentAsString(); if (t.Trim().Length > 0) pHasText = true; if (text.Length < MaxText) text.Append(t).Append(' '); break; }
                        case "tbl": c.Tables++; inTbl++; break;
                        case "tr": c.TableRows++; break;
                        case "pageBreakBefore": c.PageBreaks++; break;
                        case "br" when r.GetAttribute("type", r.NamespaceURI) == "page": c.PageBreaks++; break;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement)
                {
                    if (r.LocalName == "p" && inP)
                    {
                        inP = false;
                        if (pNum) c.Numbered++; else if (pBullet) c.Bullets++;
                        if (pHasText) c.Paragraphs++;
                        text.Append('\n');
                    }
                    else if (r.LocalName == "tbl") inTbl--;
                }
            }
        }
        c.Text = text.ToString();
        if (c.Paragraphs == 0) { Fail(c, "the Word file has no text at all"); return; }
        c.Summary = $"Word file, {c.Bytes} bytes, {c.Paragraphs} text paragraphs" +
                    (c.Numbered > 0 ? $", {c.Numbered} numbered items" : "") + (c.Bullets > 0 ? $", {c.Bullets} bullets" : "") +
                    (c.Tables > 0 ? $", {c.Tables} table(s) with {c.TableRows} rows" : "") + (c.PageBreaks > 0 ? $", {c.PageBreaks + 1} pages" : "");
    }

    private static string NormalizeSearch(string s) =>
        Regex.Replace(s.Replace('\'', '‘').Replace('’', '‘').Replace('ʻ', '‘').Replace('ʼ', '‘'), @"\s+", " ").Trim().ToLowerInvariant();

    /// <summary>True when a verified file's extracted text contains <paramref name="needle"/> (case-, whitespace- and Uzbek-apostrophe-insensitive).</summary>
    public static bool ContainsText(FileCheck check, string needle)
    {
        if (!check.Ok || string.IsNullOrWhiteSpace(needle)) return false;
        return NormalizeSearch(check.Text).Contains(NormalizeSearch(needle), StringComparison.Ordinal);
    }

    private static void Xlsx_(string path, FileCheck c)
    {
        using var zip = Open(path);
        var wb = zip.GetEntry("xl/workbook.xml");
        if (wb == null) { Fail(c, "this is not an Excel file (xl/workbook.xml is missing)"); return; }
        AllPartsParse(zip);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var sr = Xr(ss);
            var cur = new StringBuilder();
            while (sr.Read())
            {
                if (sr.NodeType == XmlNodeType.Element && sr.LocalName == "t" && !sr.IsEmptyElement) cur.Append(sr.ReadElementContentAsString());
                else if (sr.NodeType == XmlNodeType.EndElement && sr.LocalName == "si") { shared.Add(cur.ToString()); cur.Clear(); }
            }
        }
        var text = new StringBuilder();
        using (var r = Xr(wb)) while (r.Read()) if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet") c.Sheets++;
        foreach (var e in zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^xl/worksheets/sheet\d+\.xml$")))
        {
            using var r = Xr(e);
            string type = "";
            while (r.Read())
            {
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "row") c.Rows++;
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "c") type = r.GetAttribute("t") ?? "";
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "v" && !r.IsEmptyElement && text.Length < MaxText)
                {
                    var v = r.ReadElementContentAsString();
                    text.Append(type == "s" && int.TryParse(v, out var si) && si >= 0 && si < shared.Count ? shared[si] : v).Append(' ');
                }
                else if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !r.IsEmptyElement && text.Length < MaxText)
                    text.Append(r.ReadElementContentAsString()).Append(' ');
            }
        }
        c.Text = text.ToString();
        if (c.Sheets == 0) { Fail(c, "the Excel file has no sheets"); return; }
        c.Summary = $"Excel file, {c.Bytes} bytes, {c.Sheets} sheet(s), {c.Rows} rows in total (header rows included)";
    }

    private static void Pptx_(string path, FileCheck c)
    {
        using var zip = Open(path);
        if (zip.GetEntry("ppt/presentation.xml") == null) { Fail(c, "this is not a PowerPoint file (ppt/presentation.xml is missing)"); return; }
        AllPartsParse(zip);
        var slides = zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^ppt/slides/slide\d+\.xml$")).ToList();
        c.Slides = slides.Count;
        if (c.Slides == 0) { Fail(c, "the presentation has no slides"); return; }
        var text = new StringBuilder();
        foreach (var slide in slides)
        {
            using var r = Xr(slide);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "t" && !r.IsEmptyElement && text.Length < MaxText)
                    text.Append(r.ReadElementContentAsString()).Append(' ');
        }
        c.Text = text.ToString();
        c.Summary = $"PowerPoint file, {c.Bytes} bytes, {c.Slides} slides (title slide included)";
    }

    private static void Plain(string path, FileCheck c)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buf = new byte[Math.Min(fs.Length, MaxText)];
        int n = fs.Read(buf, 0, buf.Length);
        var s = Encoding.UTF8.GetString(buf, 0, n);
        if (s.Trim('\uFEFF', ' ', '\r', '\n', '\t', '\0').Length == 0) { Fail(c, "the file has no text, only blanks"); return; }
        c.Text = s;
        c.Summary = $"{(c.Kind.Length > 0 ? c.Kind : "text")} file, {c.Bytes} bytes";
    }
}

/// <summary>
/// Reads "10 ta savol", "8 slaydli", "25 ta sertifikat", "10 questions" out of the user's request, so the finished file can be checked against what was asked.
/// </summary>
public static class RequestCounts
{
    public const string Question = "question", Slide = "slide", Certificate = "certificate";

    private static readonly Dictionary<string, string> Words = new()
    {
        [Question] = "savol|question|topshiriq",
        [Slide] = "slayd|slaid|slide|слайд",
        [Certificate] = "sertifikat|certificate|сертификат"
    };

    /// <summary>The number the user asked for (null when the request does not say).</summary>
    public static int? For(string? request, string kind)
    {
        if (string.IsNullOrWhiteSpace(request) || !Words.TryGetValue(kind, out var words)) return null;
        var m = Regex.Match(request.ToLowerInvariant(), $@"(?<![\d.,])(\d{{1,3}})\s*(?:-\s*)?(?:ta\s+|ta-)?(?:{words})", RegexOptions.CultureInvariant);
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) && n > 0 ? n : null;
    }
}
