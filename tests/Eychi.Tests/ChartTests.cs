using System.IO.Compression;
using System.Text.Json;
using Eychi.Services;

public static class ChartTests
{
    public static void Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var rows = JsonSerializer.Deserialize<JsonElement[][]>("""[["Ali",5,4],["Vali",3,5],["Jami",8,9]]""")!;
        var path = Path.Combine(Path.GetTempPath(), $"eychi-chart-{Guid.NewGuid():N}.xlsx");
        Xlsx.Save(path, [new SheetData("O'quv", ["Ism", "1-test", "2-test"], rows, "bar")]);
        using (var zip = ZipFile.OpenRead(path))
        {
            using var r = new StreamReader(zip.GetEntry("xl/charts/chart1.xml")!.Open());
            var xml = r.ReadToEnd();
            Check("chart: two series, totals row left out", xml.Split("<c:ser>").Length == 3 && xml.Contains("$B$2:$B$3"));
        }
        Check("chart: workbook passes verification", FileVerifier.Inspect(path).Ok);
        if (Environment.GetEnvironmentVariable("KEEP_CHART") is { } keep) File.Copy(path, keep, true);
        File.Delete(path);
    }
}
