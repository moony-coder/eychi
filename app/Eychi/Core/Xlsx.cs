using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

public sealed record SheetData(string Name, string[] Columns, JsonElement[][] Rows, string? Chart = null);

/// <summary>Writes a real, styled .xlsx with no extra libraries. Formulas are allowed only from a safe list.</summary>
public static class Xlsx
{
    public const int MaxCols = 50, MaxRows = 5000;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly HashSet<string> SafeFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "SUM","AVERAGE","MIN","MAX","COUNT","COUNTA","COUNTBLANK","ROUND","ROUNDUP","ROUNDDOWN","IF","IFERROR","AND","OR","NOT","ABS",
        "SUMIF","COUNTIF","AVERAGEIF","SUMIFS","COUNTIFS","AVERAGEIFS","SUMPRODUCT","TODAY","NOW","LEN","UPPER","LOWER","PROPER",
        "CONCATENATE","TEXT","RANK","MEDIAN","INT","MOD","POWER","SQRT","LEFT","RIGHT","MID","TRIM","VLOOKUP","HLOOKUP","INDEX","MATCH",
        "LARGE","SMALL","PRODUCT","DATE","YEAR","MONTH","DAY","STDEV","VALUE"
    };
    private static readonly Regex FormulaChars = new(@"^[A-Za-z0-9_ ,.;:$()+\-*/^<>=&%!""'À-ɏ]+$", RegexOptions.Compiled);
    private static readonly Regex Funcs = new(@"([A-Za-z][A-Za-z0-9_.]*)\s*\(", RegexOptions.Compiled);
    private static readonly Regex PlainNumber = new(@"^-?(0|[1-9]\d{0,14})(\.\d{1,10})?$", RegexOptions.Compiled);

    internal static bool IsTotal(string? s) => TotalWord.IsMatch(s ?? "");

    public static bool IsSafeFormula(string f)
    {
        if (f.Length > 300 || !FormulaChars.IsMatch(f)) return false;
        var noStrings = Regex.Replace(f, "\"[^\"]*\"", "\"\"");
        return Funcs.Matches(noStrings).All(m => SafeFunctions.Contains(m.Groups[1].Value));
    }

    public static string ColName(int zeroBased)
    {
        var s = "";
        for (int n = zeroBased + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    public static string Save(string path, IReadOnlyList<SheetData> sheets)
    {
        if (sheets.Count is 0 or > 20) throw new ToolException("A workbook needs 1 to 20 sheets.");
        var names = new List<string>();
        foreach (var s in sheets)
        {
            if (s.Columns.Length is 0 or > MaxCols) throw new ToolException($"Sheet '{s.Name}' needs 1 to {MaxCols} columns.");
            if (s.Rows.Length > MaxRows) throw new ToolException($"Sheet '{s.Name}' has more than {MaxRows} rows.");
            var n = new string((s.Name ?? "").Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim();
            if (n.Length == 0) n = "Jadval" + (names.Count + 1);
            if (n.Length > 31) n = n[..31];
            for (int i = 2; names.Contains(n, StringComparer.OrdinalIgnoreCase); i++) n = (n.Length > 28 ? n[..28] : n) + " " + i;
            names.Add(n);
        }

        using var zip = new ZipArchive(new FileStream(path, FileMode.CreateNew), ZipArchiveMode.Create);
        var ct = new StringBuilder(Xml.Decl + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        var wbSheets = new StringBuilder(); var wbRels = new StringBuilder();
        for (int i = 0; i < sheets.Count; i++)
        {
            ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            wbSheets.Append($"<sheet name=\"{Xml.Esc(names[i])}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            wbRels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"{Xml.RelNs}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            var sheetXml = SheetXml(sheets[i]);
            if (XlsxChart.Add(zip, i + 1, names[i], sheets[i], ct))
                sheetXml = sheetXml.Replace("</worksheet>", $"<drawing xmlns:r=\"{Xml.RelNs}\" r:id=\"rId1\"/></worksheet>");
            Xml.Part(zip, $"xl/worksheets/sheet{i + 1}.xml", sheetXml);
        }
        ct.Append("</Types>");
        wbRels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"{Xml.RelNs}/styles\" Target=\"styles.xml\"/>");
        Xml.Part(zip, "[Content_Types].xml", ct.ToString());
        Xml.Part(zip, "_rels/.rels", $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\"><Relationship Id=\"rId1\" Type=\"{Xml.RelNs}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Xml.Part(zip, "xl/workbook.xml", $"{Xml.Decl}<workbook xmlns=\"{Main}\" xmlns:r=\"{Xml.RelNs}\"><sheets>{wbSheets}</sheets><calcPr calcId=\"191029\" fullCalcOnLoad=\"1\"/></workbook>");
        Xml.Part(zip, "xl/_rels/workbook.xml.rels", $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\">{wbRels}</Relationships>");
        Xml.Part(zip, "xl/styles.xml", Styles);
        return path;
    }

    private const string Styles = Xml.Decl + "<styleSheet xmlns=\"" + Main + "\">" +
        "<fonts count=\"3\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
        "<fills count=\"4\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF0B7A75\"/><bgColor indexed=\"64\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE6F2F1\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
        "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color rgb=\"FFD0D5DA\"/></left><right style=\"thin\"><color rgb=\"FFD0D5DA\"/></right><top style=\"thin\"><color rgb=\"FFD0D5DA\"/></top><bottom style=\"thin\"><color rgb=\"FFD0D5DA\"/></bottom><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +
        "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf></cellXfs>" +
        "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    private static readonly Regex TotalWord = new(@"^\s*(jami|umumiy|o[‘’ʻ'`]?rtacha|total|average|итого|всего)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string SheetXml(SheetData s)
    {
        int nc = s.Columns.Length;
        var widths = new int[nc];
        for (int c = 0; c < nc; c++) widths[c] = s.Columns[c].Length;
        foreach (var r in s.Rows)
            for (int c = 0; c < Math.Min(nc, r.Length); c++)
                if (r[c].ValueKind != JsonValueKind.Null) widths[c] = Math.Max(widths[c], Math.Min(r[c].ToString().Length, 60));

        var x = new StringBuilder(Xml.Decl + $"<worksheet xmlns=\"{Main}\">");
        x.Append($"<sheetViews><sheetView workbookViewId=\"0\" showGridLines=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        x.Append("<sheetFormatPr defaultRowHeight=\"18\"/><cols>");
        for (int c = 0; c < nc; c++) x.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Math.Clamp(widths[c] + 3, 10, 55).ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        x.Append("</cols><sheetData>");
        x.Append("<row r=\"1\" ht=\"26\" customHeight=\"1\">");
        for (int c = 0; c < nc; c++) x.Append($"<c r=\"{ColName(c)}1\" s=\"1\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Xml.Esc(s.Columns[c])}</t></is></c>");
        x.Append("</row>");
        for (int i = 0; i < s.Rows.Length; i++)
        {
            var r = s.Rows[i];
            bool total = r.Length > 0 && r[0].ValueKind == JsonValueKind.String && TotalWord.IsMatch(r[0].GetString() ?? "");
            int style = total ? 3 : 2;
            x.Append($"<row r=\"{i + 2}\">");
            for (int c = 0; c < nc; c++)
            {
                var addr = $"{ColName(c)}{i + 2}";
                x.Append(c >= r.Length ? $"<c r=\"{addr}\" s=\"{style}\"/>" : Cell(addr, r[c], style));
            }
            x.Append("</row>");
        }
        x.Append("</sheetData>");
        if (s.Rows.Length > 0) x.Append($"<autoFilter ref=\"A1:{ColName(nc - 1)}{s.Rows.Length + 1}\"/>");
        x.Append("<pageMargins left=\"0.6\" right=\"0.6\" top=\"0.7\" bottom=\"0.7\" header=\"0.3\" footer=\"0.3\"/><pageSetup paperSize=\"9\" orientation=\"landscape\" fitToHeight=\"0\"/></worksheet>");
        return x.ToString();
    }

    private static string Cell(string addr, JsonElement v, int style)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                return $"<c r=\"{addr}\" s=\"{style}\"><v>{v.GetRawText()}</v></c>";
            case JsonValueKind.True or JsonValueKind.False:
                return $"<c r=\"{addr}\" s=\"{style}\" t=\"b\"><v>{(v.GetBoolean() ? 1 : 0)}</v></c>";
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return $"<c r=\"{addr}\" s=\"{style}\"/>";
        }
        var t = v.ToString();
        if (t.StartsWith('=') && IsSafeFormula(t[1..])) return $"<c r=\"{addr}\" s=\"{style}\"><f>{Xml.Esc(t[1..])}</f></c>";
        if (PlainNumber.IsMatch(t.Trim())) return $"<c r=\"{addr}\" s=\"{style}\"><v>{t.Trim()}</v></c>";
        return $"<c r=\"{addr}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Xml.Esc(t)}</t></is></c>";
    }
}
