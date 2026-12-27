using System.Globalization;
using System.Text.RegularExpressions;
namespace Eychi.Services;

public sealed record JournalGrade(string StudentName, string RawGrade, double? Grade);
public sealed record JournalMatch(string ExcelName, string JournalName, double Grade);
public sealed record JournalValidation(
    IReadOnlyList<JournalMatch> Matched,
    IReadOnlyList<string> Issues,
    bool CanFill);
public sealed record JournalFillPlan(
    IReadOnlyList<JournalMatch> Entries,
    bool PressSave,
    string HandoffNote);

/// <summary>
/// Safe Excel -> preview -> fill plan for eMaktab (Part 19).
/// Before running on a real class, confirm eMaktab's terms of service permit assisted entry.
/// Never guesses ambiguous names, never writes out-of-range grades, and NEVER presses Save (the teacher presses Save).
/// </summary>
public static class EmaktabBridge
{
    public const string TermsReminder =
        "Verify eMaktab Terms of Service allow assisted journal filling before testing with a real class.";

    /// <summary>Reads Student|Grade pairs from the FIRST sheet. The grade column must say so in its header: a gradebook's
    /// "Correct" count must never be typed into the journal as a grade.</summary>
    public static List<JournalGrade> ReadExcelGrades(string xlsxPath, int nameCol = 0, int gradeCol = 1)
    {
        if (Paths.IsSecret(xlsxPath)) throw new ToolException("Protected/secret path refused.");
        var text = DocReader.Read(xlsxPath, 100_000);
        var rows = new List<JournalGrade>();
        bool firstRow = true, headerSeen = false;
        int sheets = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("=== Sheet:", StringComparison.Ordinal)) { if (++sheets > 1) break; continue; }
            if (line.Length == 0) continue;
            if (line.StartsWith("[…", StringComparison.Ordinal)) continue;
            var cols = line.Split('|').Select(c => c.Trim()).ToArray();
            if (firstRow) // header row
            {
                firstRow = false; headerSeen = true;
                if (!IsGradeHeader(cols, gradeCol)) gradeCol = Array.FindIndex(cols, c => GradeHeaders.Contains(NormName(c)));
                if (gradeCol < 0) throw new ToolException("No grade column. Add a column with the header «Baho» (or «Grade») holding each student's mark.");
                continue;
            }
            if (cols.Length <= nameCol) continue;
            var name = cols[nameCol];
            if (name.Length == 0 || name.Equals("Class average", StringComparison.OrdinalIgnoreCase) || name.Equals("Jami", StringComparison.OrdinalIgnoreCase)) continue;
            var rawGrade = gradeCol < cols.Length ? cols[gradeCol] : ""; // an empty mark is reported, never skipped
            double? parsed = double.TryParse(rawGrade.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && double.IsFinite(g) ? g : null;
            rows.Add(new JournalGrade(name, rawGrade, parsed));
        }
        if (!headerSeen) throw new ToolException("The spreadsheet is empty.");
        return rows;
    }

    private static readonly string[] GradeHeaders = ["baho", "bahosi", "grade", "mark", "оценка"];
    private static bool IsGradeHeader(string[] cols, int i) => i >= 0 && i < cols.Length && GradeHeaders.Contains(NormName(cols[i]));

    private static string NormName(string s) =>
        Regex.Replace(FileSearch.Normalize(s), @"\s+", " ").Trim();

    public static JournalValidation ValidateAndMatch(
        IReadOnlyList<JournalGrade> fromExcel,
        IReadOnlyList<string> journalStudents,
        double minGrade = 2,
        double maxGrade = 5)
    {
        var issues = new List<string>();
        var matched = new List<JournalMatch>();

        // Detect duplicate names in Excel or journal (never guess which student row to fill).
        var excelDup = fromExcel.GroupBy(x => NormName(x.StudentName)).Where(g => g.Key.Length > 0 && g.Count() > 1).ToList();
        foreach (var d in excelDup) issues.Add($"Duplicate student in Excel: «{d.First().StudentName}» ({d.Count()} rows)");

        var journalByNorm = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var j in journalStudents)
        {
            var k = NormName(j);
            if (k.Length == 0) continue;
            if (!journalByNorm.TryGetValue(k, out var list)) journalByNorm[k] = list = [];
            list.Add(j);
        }
        foreach (var (k, list) in journalByNorm.Where(kv => kv.Value.Count > 1))
            issues.Add($"Duplicate student in journal: «{list[0]}» ({list.Count} rows)");

        var seenExcel = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in fromExcel)
        {
            var k = NormName(row.StudentName);
            if (k.Length == 0) { issues.Add("Blank student name row in Excel"); continue; }
            if (row.Grade is not { } g || g < minGrade || g > maxGrade)
            {
                issues.Add($"Invalid grade for «{row.StudentName}»: «{row.RawGrade}» (expected {minGrade}–{maxGrade})");
                continue;
            }
            if (!journalByNorm.TryGetValue(k, out var candidates))
            {
                issues.Add($"Not found in journal: «{row.StudentName}»");
                continue;
            }
            if (candidates.Count > 1 || excelDup.Any(d => d.Key == k)) continue;
            seenExcel.Add(k);
            matched.Add(new JournalMatch(row.StudentName, candidates[0], g));
        }

        foreach (var j in journalStudents)
        {
            var k = NormName(j);
            if (k.Length > 0 && !seenExcel.Contains(k) && journalByNorm[k].Count == 1)
                issues.Add($"Missing from Excel (still empty in journal): «{j}»");
        }

        return new JournalValidation(matched, issues, issues.Count == 0 && matched.Count > 0);
    }

    public static string BuildPreview(JournalValidation v)
    {
        var lines = new List<string> { "eMaktab fill preview (Save will NOT be pressed automatically):" };
        for (int i = 0; i < v.Matched.Count; i++)
            lines.Add($"{i + 1}. {v.Matched[i].JournalName} → {v.Matched[i].Grade}");
        if (v.Issues.Count > 0)
        {
            lines.Add("Issues that block filling until resolved:");
            foreach (var issue in v.Issues) lines.Add("⚠ " + issue);
        }
        lines.Add("Note: " + TermsReminder);
        return string.Join('\n', lines);
    }

    /// <summary>Builds a fill plan ONLY after teacher approval and clean validation. PressSave is permanently false.</summary>
    public static JournalFillPlan BuildFillPlan(JournalValidation validation, bool teacherApproved)
    {
        if (!teacherApproved)
            throw new DeniedException();
        if (!validation.CanFill)
            throw new ToolException("Cannot fill eMaktab until all mismatches/issues are resolved:\n" + string.Join("\n", validation.Issues));
        return new JournalFillPlan(
            validation.Matched,
            PressSave: false,
            HandoffNote: $"Filled {validation.Matched.Count} grade(s). STOP here: check the preview on screen and press Save yourself.");
    }
}
