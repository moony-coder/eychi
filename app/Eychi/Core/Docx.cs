using System.IO.Compression;
using System.Text;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>Writes a clean .docx from scratch (own styles, bullets, numbered lists, tables, page numbers).</summary>
public static class Docx
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Teal = "0B7A75", Ink = "1D1D1F", Gray = "6E6E73";
    private const int PageW = 11906, PageH = 16838, Margin = 1134;

    public sealed class Builder
    {
        public StringBuilder Body { get; } = new();
        public List<int> NumberedLists { get; } = new();
        private int _nextNum = 10;
        public int NewNumbered() { var id = _nextNum++; NumberedLists.Add(id); return id; }
    }

    // ───────────── inline text ─────────────

    /// <summary>Text with **bold** and line breaks turned into runs.</summary>
    public static string Runs(string? text, string extraProps = "")
    {
        var sb = new StringBuilder();
        bool bold = false;
        var parts = (text ?? "").Replace("\r\n", "\n").Split("**");
        foreach (var part in parts)
        {
            var lines = part.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length > 0)
                    sb.Append($"<w:r><w:rPr>{(bold ? "<w:b/>" : "")}{extraProps}</w:rPr><w:t xml:space=\"preserve\">{Xml.Esc(lines[i])}</w:t></w:r>");
                if (i < lines.Length - 1) sb.Append("<w:r><w:br/></w:r>");
            }
            bold = !bold;
        }
        return sb.ToString();
    }

    public static string Para(string? text, string? style = null, string pPr = "", string rPr = "") =>
        $"<w:p><w:pPr>{(style != null ? $"<w:pStyle w:val=\"{style}\"/>" : "")}{pPr}</w:pPr>{Runs(text, rPr)}</w:p>";

    public static string Bullet(string text) =>
        $"<w:p><w:pPr><w:pStyle w:val=\"ListParagraph\"/><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr>{Runs(text)}</w:p>";

    public static string Numbered(string text, int numId) =>
        $"<w:p><w:pPr><w:pStyle w:val=\"ListParagraph\"/><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"{numId}\"/></w:numPr></w:pPr>{Runs(text)}</w:p>";

    public static string PageBreak() => "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>";

    public static string Table(string[] columns, JsonElement[][] rows)
    {
        int n = columns.Length;
        if (n is 0 or > 12) throw new ToolException("A table needs 1 to 12 columns.");
        int w = (PageW - 2 * Margin) / n;
        var t = new StringBuilder("<w:tbl><w:tblPr><w:tblStyle w:val=\"TableGrid\"/><w:tblW w:w=\"0\" w:type=\"auto\"/><w:tblLayout w:type=\"fixed\"/><w:tblLook w:val=\"04A0\" w:firstRow=\"1\" w:lastRow=\"0\" w:firstColumn=\"0\" w:lastColumn=\"0\" w:noHBand=\"0\" w:noVBand=\"1\"/></w:tblPr><w:tblGrid>");
        for (int i = 0; i < n; i++) t.Append($"<w:gridCol w:w=\"{w}\"/>");
        t.Append("</w:tblGrid><w:tr><w:trPr><w:cantSplit/><w:tblHeader/></w:trPr>");
        foreach (var c in columns)
            t.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{w}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{Teal}\"/><w:vAlign w:val=\"center\"/></w:tcPr>{Para(c, null, "<w:spacing w:before=\"60\" w:after=\"60\"/>", "<w:b/><w:color w:val=\"FFFFFF\"/>")}</w:tc>");
        t.Append("</w:tr>");
        for (int r = 0; r < rows.Length; r++)
        {
            t.Append("<w:tr><w:trPr><w:cantSplit/></w:trPr>");
            for (int c = 0; c < n; c++)
            {
                var v = c < rows[r].Length ? rows[r][c] : default;
                var text = v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? "" : v.ToString();
                var shade = r % 2 == 1 ? "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F2F7F6\"/>" : "";
                t.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{w}\" w:type=\"dxa\"/>{shade}</w:tcPr>{Para(text, null, "<w:spacing w:before=\"50\" w:after=\"50\"/>")}</w:tc>");
            }
            t.Append("</w:tr>");
        }
        // an empty paragraph after a table keeps Word from gluing the next block to it
        return t.Append("</w:tbl><w:p><w:pPr><w:spacing w:after=\"60\"/></w:pPr></w:p>").ToString();
    }

    // ───────────── package ─────────────

    public static string Save(string path, string title, Builder b, string sectPr, string? footerText = null)
    {
        using var zip = new ZipArchive(new FileStream(path, FileMode.CreateNew), ZipArchiveMode.Create);
        Xml.Part(zip, "[Content_Types].xml", $"{Xml.Decl}<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/><Override PartName=\"/word/numbering.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml\"/><Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/><Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>");
        Xml.Part(zip, "_rels/.rels", $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\"><Relationship Id=\"rId1\" Type=\"{Xml.RelNs}/officeDocument\" Target=\"word/document.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>");
        Xml.Part(zip, "docProps/core.xml", $"{Xml.Decl}<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dc:title>{Xml.Esc(title)}</dc:title><dc:creator>Eychi</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</dcterms:created></cp:coreProperties>");
        Xml.Part(zip, "word/_rels/document.xml.rels", $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\"><Relationship Id=\"rId1\" Type=\"{Xml.RelNs}/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId2\" Type=\"{Xml.RelNs}/numbering\" Target=\"numbering.xml\"/><Relationship Id=\"rId3\" Type=\"{Xml.RelNs}/footer\" Target=\"footer1.xml\"/></Relationships>");
        Xml.Part(zip, "word/document.xml", $"{Xml.Decl}<w:document xmlns:w=\"{W}\" xmlns:r=\"{Xml.RelNs}\"><w:body>{b.Body}{sectPr}</w:body></w:document>");
        Xml.Part(zip, "word/styles.xml", Styles);
        Xml.Part(zip, "word/numbering.xml", Numbering(b));
        Xml.Part(zip, "word/footer1.xml", $"{Xml.Decl}<w:ftr xmlns:w=\"{W}\"><w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:t xml:space=\"preserve\">{Xml.Esc(footerText)}</w:t></w:r><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:t>1</w:t></w:r><w:r><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"18\"/></w:rPr><w:fldChar w:fldCharType=\"end\"/></w:r></w:p></w:ftr>");
        return path;
    }

    public static string PortraitSection() =>
        $"<w:sectPr><w:footerReference w:type=\"default\" r:id=\"rId3\"/><w:pgSz w:w=\"{PageW}\" w:h=\"{PageH}\"/><w:pgMar w:top=\"1134\" w:right=\"{Margin}\" w:bottom=\"1134\" w:left=\"{Margin}\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/></w:sectPr>";

    public static string CertificateSection() =>
        $"<w:sectPr><w:footerReference w:type=\"default\" r:id=\"rId3\"/><w:pgSz w:w=\"{PageH}\" w:h=\"{PageW}\" w:orient=\"landscape\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/>" +
        $"<w:pgBorders w:offsetFrom=\"page\"><w:top w:val=\"double\" w:sz=\"18\" w:space=\"28\" w:color=\"{Teal}\"/><w:left w:val=\"double\" w:sz=\"18\" w:space=\"28\" w:color=\"{Teal}\"/><w:bottom w:val=\"double\" w:sz=\"18\" w:space=\"28\" w:color=\"{Teal}\"/><w:right w:val=\"double\" w:sz=\"18\" w:space=\"28\" w:color=\"{Teal}\"/></w:pgBorders><w:vAlign w:val=\"center\"/></w:sectPr>";

    private static string Numbering(Builder b)
    {
        var sb = new StringBuilder($"{Xml.Decl}<w:numbering xmlns:w=\"{W}\">");
        sb.Append("<w:abstractNum w:abstractNumId=\"0\"><w:multiLevelType w:val=\"hybridMultilevel\"/><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"•\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"567\" w:hanging=\"283\"/></w:pPr><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:hint=\"default\"/><w:color w:val=\"" + Teal + "\"/></w:rPr></w:lvl></w:abstractNum>");
        sb.Append("<w:abstractNum w:abstractNumId=\"1\"><w:multiLevelType w:val=\"hybridMultilevel\"/><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"567\" w:hanging=\"340\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"" + Teal + "\"/></w:rPr></w:lvl></w:abstractNum>");
        sb.Append("<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>");
        foreach (var id in b.NumberedLists)
            sb.Append($"<w:num w:numId=\"{id}\"><w:abstractNumId w:val=\"1\"/><w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"1\"/></w:lvlOverride></w:num>");
        return sb.Append("</w:numbering>").ToString();
    }

    private static readonly string Styles = Xml.Decl + $"<w:styles xmlns:w=\"{W}\">" +
        "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:eastAsia=\"Calibri\" w:cs=\"Calibri\"/><w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/><w:lang w:val=\"uz-Latn-UZ\" w:eastAsia=\"en-US\" w:bidi=\"ar-SA\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
        "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
        $"<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:pBdr><w:bottom w:val=\"single\" w:sz=\"12\" w:space=\"6\" w:color=\"{Teal}\"/></w:pBdr><w:spacing w:before=\"0\" w:after=\"200\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Ink}\"/><w:sz w:val=\"52\"/><w:szCs w:val=\"52\"/></w:rPr></w:style>" +
        $"<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:spacing w:after=\"240\"/></w:pPr><w:rPr><w:color w:val=\"{Gray}\"/><w:sz w:val=\"26\"/></w:rPr></w:style>" +
        $"<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"360\" w:after=\"120\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Teal}\"/><w:sz w:val=\"34\"/><w:szCs w:val=\"34\"/></w:rPr></w:style>" +
        $"<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"280\" w:after=\"100\"/><w:outlineLvl w:val=\"1\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Ink}\"/><w:sz w:val=\"28\"/><w:szCs w:val=\"28\"/></w:rPr></w:style>" +
        $"<w:style w:type=\"paragraph\" w:styleId=\"Heading3\"><w:name w:val=\"heading 3\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"200\" w:after=\"80\"/><w:outlineLvl w:val=\"2\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"{Gray}\"/><w:sz w:val=\"24\"/><w:szCs w:val=\"24\"/></w:rPr></w:style>" +
        "<w:style w:type=\"paragraph\" w:styleId=\"ListParagraph\"><w:name w:val=\"List Paragraph\"/><w:basedOn w:val=\"Normal\"/><w:qFormat/><w:pPr><w:spacing w:after=\"60\"/><w:contextualSpacing/></w:pPr></w:style>" +
        "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:uiPriority w:val=\"99\"/><w:semiHidden/><w:tblPr><w:tblInd w:w=\"0\" w:type=\"dxa\"/><w:tblCellMar><w:top w:w=\"0\" w:type=\"dxa\"/><w:left w:w=\"108\" w:type=\"dxa\"/><w:bottom w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"108\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>" +
        "<w:style w:type=\"table\" w:styleId=\"TableGrid\"><w:name w:val=\"Table Grid\"/><w:basedOn w:val=\"TableNormal\"/><w:tblPr><w:tblBorders><w:top w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/><w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/><w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/><w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/><w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/><w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"C8CDD2\"/></w:tblBorders></w:tblPr></w:style>" +
        "</w:styles>";
}
