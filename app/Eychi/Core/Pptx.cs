using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

public sealed record SlideData(string Title, string[] Bullets, string[]? TableColumns = null, JsonElement[][]? TableRows = null);

/// <summary>
/// Writes a 16:9 .pptx from the blank template: dark title slide, clean content slides, optional table.
/// Only text and shapes (no pictures), so every file opens cleanly in PowerPoint, LibreOffice and Google Slides.
/// </summary>
public static class Pptx
{
    private const int W = 12192000, H = 6858000;
    private const string Dark = "12160A", Teal = "4D6B0A", Mint = "D4F53C", Ink = "1D1D1F", Gray = "6E6E73";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main", P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    public static string Save(string path, string title, string? subtitle, IReadOnlyList<SlideData> slides)
    {
        if (slides.Count is 0 or > 40) throw new ToolException("A presentation needs 1 to 40 slides.");
        using (var from = typeof(Pptx).Assembly.GetManifestResourceStream("blank.pptx") ?? throw new InvalidDataException("blank.pptx missing"))
        using (var to = new FileStream(path, FileMode.CreateNew)) from.CopyTo(to);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        // 4:3 template → 16:9. Slide masters and layouts are stretched to match, so new slides added later look right too.
        foreach (var e in zip.Entries.Where(e => Regex.IsMatch(e.FullName, @"^ppt/(slideMasters|slideLayouts)/[^/]+\.xml$")).ToList())
        {
            var xml = Xml.Read(zip, e.FullName);
            xml = Regex.Replace(xml, @"<a:off x=""(\d+)""", m => $"<a:off x=\"{long.Parse(m.Groups[1].Value) * 4 / 3}\"");
            xml = Regex.Replace(xml, @"<a:ext cx=""(\d+)""", m => $"<a:ext cx=\"{long.Parse(m.Groups[1].Value) * 4 / 3}\"");
            Xml.Part(zip, e.FullName, xml);
        }
        Replace(zip, "ppt/presentation.xml", "<p:sldSz cx=\"9144000\" cy=\"6858000\" type=\"screen4x3\"/>", $"<p:sldSz cx=\"{W}\" cy=\"{H}\"/>");
        // The template carries a blank thumbnail picture; drop it.
        zip.GetEntry("docProps/thumbnail.jpeg")?.Delete();
        var rootRels = Xml.Read(zip, "_rels/.rels");
        Xml.Part(zip, "_rels/.rels", Regex.Replace(rootRels, @"<Relationship [^>]*thumbnail[^>]*/>", ""));
        var core = Xml.Read(zip, "docProps/core.xml");
        core = Regex.IsMatch(core, "<dc:title>.*?</dc:title>|<dc:title\\s*/>")
            ? Regex.Replace(core, "<dc:title>.*?</dc:title>|<dc:title\\s*/>", _ => $"<dc:title>{Xml.Esc(title)}</dc:title>") // not a pattern: a "$" in the title stays a "$"
            : core.Replace("</cp:coreProperties>", $"<dc:title xmlns:dc=\"http://purl.org/dc/elements/1.1/\">{Xml.Esc(title)}</dc:title></cp:coreProperties>");
        Xml.Part(zip, "docProps/core.xml", core);

        var types = new StringBuilder(); var rels = new StringBuilder(); var ids = new StringBuilder();
        for (int i = 0; i <= slides.Count; i++)
        {
            int n = i + 1;
            bool first = i == 0;
            Xml.Part(zip, $"ppt/slides/slide{n}.xml", first ? TitleSlide(title, subtitle) : ContentSlide(slides[i - 1], n, slides.Count + 1));
            var layout = first ? "slideLayout1.xml" : "slideLayout6.xml"; // Title Slide / Title Only
            Xml.Part(zip, $"ppt/slides/_rels/slide{n}.xml.rels", $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\"><Relationship Id=\"rId1\" Type=\"{Xml.RelNs}/slideLayout\" Target=\"../slideLayouts/{layout}\"/></Relationships>");
            types.Append($"<Override PartName=\"/ppt/slides/slide{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
            rels.Append($"<Relationship Id=\"rIdS{n}\" Type=\"{Xml.RelNs}/slide\" Target=\"slides/slide{n}.xml\"/>");
            ids.Append($"<p:sldId id=\"{255 + n}\" r:id=\"rIdS{n}\"/>");
        }
        Replace(zip, "[Content_Types].xml", "</Types>", types + "</Types>");
        Replace(zip, "ppt/_rels/presentation.xml.rels", "</Relationships>", rels + "</Relationships>");
        Replace(zip, "ppt/presentation.xml", "</p:sldMasterIdLst>", $"</p:sldMasterIdLst><p:sldIdLst>{ids}</p:sldIdLst>");
        return path;
    }

    private static void Replace(ZipArchive zip, string name, string find, string with)
    {
        var xml = Xml.Read(zip, name);
        if (!xml.Contains(find)) throw new InvalidDataException("Template does not match: " + name);
        Xml.Part(zip, name, xml.Replace(find, with));
    }

    // ───────────── slide pieces ─────────────

    private static string Wrap(string bg, string shapes) =>
        $"{Xml.Decl}<p:sld xmlns:a=\"{A}\" xmlns:r=\"{Xml.RelNs}\" xmlns:p=\"{P}\"><p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"{bg}\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>{shapes}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>";

    private static string Rect(int id, string name, long x, long y, long w, long h, string fill) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:srgbClr val=\"{fill}\"/></a:solidFill><a:ln><a:noFill/></a:ln></p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:endParaRPr lang=\"en-US\"/></a:p></p:txBody></p:sp>";

    private static string Run(string text, int sizePt, string color, bool bold = false) =>
        $"<a:r><a:rPr lang=\"uz-Latn-UZ\" sz=\"{sizePt * 100}\" b=\"{(bold ? 1 : 0)}\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill><a:latin typeface=\"Calibri\"/></a:rPr><a:t>{Xml.Esc(text)}</a:t></a:r>";

    private static string Placeholder(int id, string name, string ph, long x, long y, long w, long h, string anchor, string paragraphs) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph {ph}/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm></p:spPr><p:txBody><a:bodyPr wrap=\"square\" lIns=\"0\" rIns=\"0\" anchor=\"{anchor}\"><a:normAutofit/></a:bodyPr><a:lstStyle/>{paragraphs}</p:txBody></p:sp>";

    private static string TextBox(int id, string name, long x, long y, long w, long h, string paragraphs, string anchor = "t") =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/></p:spPr><p:txBody><a:bodyPr wrap=\"square\" lIns=\"0\" rIns=\"0\" anchor=\"{anchor}\"><a:normAutofit/></a:bodyPr><a:lstStyle/>{paragraphs}</p:txBody></p:sp>";

    private static string TitleSlide(string title, string? subtitle)
    {
        int size = title.Length > 70 ? 34 : title.Length > 40 ? 40 : 48;
        var sb = new StringBuilder();
        sb.Append(Rect(2, "Accent", 900000, 3560000, 1400000, 54000, Mint));
        sb.Append(Placeholder(3, "Title", "type=\"ctrTitle\"", 900000, 1500000, 10392000, 1900000, "b",
            $"<a:p><a:pPr algn=\"l\"/>{Run(title, size, "FFFFFF", true)}</a:p>"));
        sb.Append(Placeholder(4, "Subtitle", "type=\"subTitle\" idx=\"1\"", 900000, 3800000, 10392000, 1300000, "t",
            string.IsNullOrWhiteSpace(subtitle) ? "<a:p><a:endParaRPr lang=\"en-US\"/></a:p>" : $"<a:p><a:pPr marL=\"0\" indent=\"0\" algn=\"l\"><a:buNone/></a:pPr>{Run(subtitle!, 22, "C9CDB4")}</a:p>"));
        return Wrap(Dark, sb.ToString());
    }

    private static string ContentSlide(SlideData s, int index, int total)
    {
        var sb = new StringBuilder();
        sb.Append(Rect(2, "Side bar", 0, 0, 160000, H, Teal));
        int ts = s.Title.Length > 70 ? 26 : s.Title.Length > 45 ? 30 : 34;
        sb.Append(Placeholder(3, "Title", "type=\"title\"", 760000, 380000, 10700000, 1000000, "b",
            $"<a:p><a:pPr algn=\"l\"/>{Run(s.Title, ts, Dark, true)}</a:p>"));
        sb.Append(Rect(4, "Title rule", 760000, 1470000, 1100000, 40000, Teal));

        if (s.TableColumns is { Length: > 0 } cols)
        {
            sb.Append(TableFrame(5, cols, s.TableRows ?? []));
        }
        else
        {
            int chars = s.Bullets.Sum(b => b.Length), lines = s.Bullets.Length;
            int size = chars > 900 || lines > 9 ? 16 : chars > 650 || lines > 7 ? 18 : chars > 420 ? 20 : chars > 240 ? 22 : 24;
            var paras = new StringBuilder();
            foreach (var b in s.Bullets)
                paras.Append($"<a:p><a:pPr marL=\"342900\" indent=\"-342900\"><a:spcAft><a:spcPts val=\"{size * 40}\"/></a:spcAft><a:buClr><a:srgbClr val=\"{Teal}\"/></a:buClr><a:buFont typeface=\"Arial\"/><a:buChar char=\"•\"/></a:pPr>{Run(b, size, "2B2B2E")}</a:p>");
            if (paras.Length == 0) paras.Append("<a:p><a:endParaRPr lang=\"en-US\"/></a:p>");
            sb.Append(TextBox(5, "Content", 760000, 1750000, 10700000, 4300000, paras.ToString()));
        }
        sb.Append(TextBox(6, "Page", 10400000, 6380000, 1060000, 300000,
            $"<a:p><a:pPr algn=\"r\"/>{Run($"{index} / {total}", 11, Gray)}</a:p>", "ctr"));
        return Wrap("FFFFFF", sb.ToString());
    }

    private static string TableFrame(int id, string[] cols, JsonElement[][] rows)
    {
        if (cols.Length > 8) throw new ToolException("A slide table can have at most 8 columns.");
        rows = rows.Take(12).ToArray();
        long x = 760000, y = 1750000, w = 10700000;
        long cw = w / cols.Length, rh = 440000;
        int fs = rows.Length > 8 || cols.Length > 5 ? 12 : 14;
        var sb = new StringBuilder($"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"{id}\" name=\"Table\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{cw * cols.Length}\" cy=\"{rh * (rows.Length + 1)}\"/></p:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr firstRow=\"1\" bandRow=\"1\"/><a:tblGrid>");
        for (int i = 0; i < cols.Length; i++) sb.Append($"<a:gridCol w=\"{cw}\"/>");
        sb.Append("</a:tblGrid>");
        string Cell(string text, string fill, string color, bool bold) =>
            $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p>{Run(text, fs, color, bold)}</a:p></a:txBody><a:tcPr marL=\"91440\" marR=\"91440\" marT=\"45720\" marB=\"45720\" anchor=\"ctr\"><a:lnL w=\"6350\"><a:solidFill><a:srgbClr val=\"D0D5DA\"/></a:solidFill></a:lnL><a:lnR w=\"6350\"><a:solidFill><a:srgbClr val=\"D0D5DA\"/></a:solidFill></a:lnR><a:lnT w=\"6350\"><a:solidFill><a:srgbClr val=\"D0D5DA\"/></a:solidFill></a:lnT><a:lnB w=\"6350\"><a:solidFill><a:srgbClr val=\"D0D5DA\"/></a:solidFill></a:lnB><a:solidFill><a:srgbClr val=\"{fill}\"/></a:solidFill></a:tcPr></a:tc>";
        sb.Append($"<a:tr h=\"{rh}\">{string.Concat(cols.Select(c => Cell(c, Teal, "FFFFFF", true)))}</a:tr>");
        for (int r = 0; r < rows.Length; r++)
        {
            sb.Append($"<a:tr h=\"{rh}\">");
            for (int c = 0; c < cols.Length; c++)
            {
                var v = c < rows[r].Length ? rows[r][c] : default;
                sb.Append(Cell(v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? "" : v.ToString(), r % 2 == 1 ? "EEF5F4" : "FFFFFF", "2B2B2E", false));
            }
            sb.Append("</a:tr>");
        }
        return sb.Append("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>").ToString();
    }
}
