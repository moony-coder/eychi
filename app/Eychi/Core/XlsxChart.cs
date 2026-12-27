using System.IO.Compression;
using System.Text;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>A native Excel chart beside the data. First column = labels, columns holding only numbers = series.</summary>
internal static class XlsxChart
{
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart", A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static readonly string[] Colors = ["0B7A75", "E07A5F", "3D5A80", "F2A93B", "7B5EA7", "5B8C5A"];

    private static string Paint(string kind, int i)
    {
        var fill = $"<a:solidFill><a:srgbClr val=\"{Colors[i]}\"/></a:solidFill>";
        return kind switch { "pie" => "", "line" => $"<c:spPr><a:ln w=\"28575\">{fill}</a:ln></c:spPr>", _ => $"<c:spPr>{fill}</c:spPr>" };
    }

    public static bool Add(ZipArchive zip, int n, string sheet, SheetData s, StringBuilder types)
    {
        if (string.IsNullOrEmpty(s.Chart)) return false;
        if (s.Chart is not ("bar" or "line" or "pie")) throw new ToolException("chart is bar, line or pie.");
        // a totals row would dwarf the real values, so it stays out of the chart
        int count = s.Rows.Length;
        while (count > 0 && s.Rows[count - 1] is [{ ValueKind: JsonValueKind.String } first, ..] && Xlsx.IsTotal(first.GetString())) count--;
        var cols = Enumerable.Range(1, s.Columns.Length - 1)
            .Where(c => count > 0 && s.Rows.Take(count).All(r => c < r.Length && r[c].ValueKind == JsonValueKind.Number))
            .Take(s.Chart == "pie" ? 1 : 6).ToList();
        if (cols.Count == 0) throw new ToolException($"Sheet '{s.Name}' has no column of plain numbers to chart.");

        var q = "'" + sheet.Replace("'", "''") + "'!";
        string Ref(int c, int from, int to) => Xml.Esc($"{q}${Xlsx.ColName(c)}${from}:${Xlsx.ColName(c)}${to}");
        var series = string.Concat(cols.Select((c, i) =>
            $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>{Ref(c, 1, 1)}</c:f></c:strRef></c:tx>" + Paint(s.Chart, i) +
            $"<c:cat><c:strRef><c:f>{Ref(0, 2, count + 1)}</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>{Ref(c, 2, count + 1)}</c:f></c:numRef></c:val></c:ser>"));
        const string axes = "<c:axId val=\"1\"/><c:axId val=\"2\"/>";
        var plot = s.Chart switch
        {
            "pie" => $"<c:pieChart><c:varyColors val=\"1\"/>{series}</c:pieChart>",
            "line" => $"<c:lineChart><c:grouping val=\"standard\"/>{series}{axes}</c:lineChart>",
            _ => $"<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/>{series}{axes}</c:barChart>"
        };
        if (s.Chart != "pie")
            plot += "<c:catAx><c:axId val=\"1\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:catAx>" +
                    "<c:valAx><c:axId val=\"2\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:majorGridlines/><c:numFmt formatCode=\"General\" sourceLinked=\"1\"/><c:crossAx val=\"1\"/></c:valAx>";
        Xml.Part(zip, $"xl/charts/chart{n}.xml", $"{Xml.Decl}<c:chartSpace xmlns:c=\"{C}\" xmlns:a=\"{A}\"><c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea>{plot}</c:plotArea><c:legend><c:legendPos val=\"b\"/></c:legend><c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>");

        int left = s.Columns.Length + 1;
        Xml.Part(zip, $"xl/drawings/drawing{n}.xml", $"{Xml.Decl}<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{A}\"><xdr:twoCellAnchor><xdr:from><xdr:col>{left}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{left + 8}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>17</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Chart\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"{C}\"><c:chart xmlns:c=\"{C}\" xmlns:r=\"{Xml.RelNs}\" r:id=\"rId1\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>");
        void Rel(string path, string type, string target) => Xml.Part(zip, path, $"{Xml.Decl}<Relationships xmlns=\"{Xml.PkgRelNs}\"><Relationship Id=\"rId1\" Type=\"{Xml.RelNs}/{type}\" Target=\"{target}\"/></Relationships>");
        Rel($"xl/drawings/_rels/drawing{n}.xml.rels", "chart", $"../charts/chart{n}.xml");
        Rel($"xl/worksheets/_rels/sheet{n}.xml.rels", "drawing", $"../drawings/drawing{n}.xml");
        types.Append($"<Override PartName=\"/xl/charts/chart{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/><Override PartName=\"/xl/drawings/drawing{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>");
        return true;
    }
}
