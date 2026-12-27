using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

public enum AnswerState { Clear, Blank, Unclear }

public sealed record ParsedAnswer(int Number, string? Choice, AnswerState State, string Raw, string? FlagReason = null);

public sealed record StudentGrade(
    string StudentName,
    int Total,
    int Correct,
    int Wrong,
    int Blank,
    int Unclear,
    double Percent,
    bool NeedsReview,
    IReadOnlyList<ParsedAnswer> Details,
    IReadOnlyList<int> FlaggedQuestions);

public sealed record QuestionMistake(int Number, string CorrectChoice, int WrongCount, int UnclearCount, int GradedClearCount, double MissRatePercent);

/// <summary>
/// Multiple-choice paper checker (Part 18).
/// Strict safety rule: blank, ambiguous, double-marked, or OCR-unclear answers are ALWAYS flagged for the teacher and never guessed.
/// </summary>
public static class PaperChecker
{
    private static readonly Regex KeyLineRx = new(@"^\s*(\d{1,3})\s*[.):\-–—]?\s*([A-Ea-e])\s*$", RegexOptions.Compiled);
    private static readonly Regex StudentLineRx = new(@"^\s*(\d{1,3})\s*[.):\-–—]\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex SimplePairRx = new(@"^\s*(\d{1,3})\s+(.+)$", RegexOptions.Compiled);

    public static Dictionary<int, string> ParseAnswerKey(string text)
    {
        var key = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(text)) throw new ToolException("Answer key is empty.");
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var m = KeyLineRx.Match(line);
            if (!m.Success) throw new ToolException($"Invalid answer key line: «{Arg.Cut(line, 60)}». Expected format like '1. A'.");
            int q = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (q <= 0) throw new ToolException($"Question number must be >= 1: «{line}».");
            if (!key.TryAdd(q, m.Groups[2].Value.ToUpperInvariant()))
                throw new ToolException($"Duplicate question number {q} in answer key.");
        }
        if (key.Count == 0) throw new ToolException("Answer key has no valid answers.");
        return key;
    }

    public static List<ParsedAnswer> ParseStudentAnswers(string ocrText, IReadOnlyDictionary<int, string> key)
    {
        var byQ = new Dictionary<int, ParsedAnswer>();
        var lines = (ocrText ?? "").Replace("\r\n", "\n").Split('\n');
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("--- Page ", StringComparison.Ordinal) || line.StartsWith("[OCR ", StringComparison.Ordinal)) continue;
            var m = StudentLineRx.Match(line);
            if (!m.Success) m = SimplePairRx.Match(line);
            if (!m.Success) continue;
            int q = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (!key.ContainsKey(q)) continue;
            var rest = m.Groups[2].Value.Trim();
            var parsed = Classify(q, rest, line);
            if (byQ.ContainsKey(q))
                byQ[q] = new ParsedAnswer(q, null, AnswerState.Unclear, line, "duplicate entry for question");
            else
                byQ[q] = parsed;
        }
        var result = new List<ParsedAnswer>();
        foreach (var q in key.Keys.Order())
        {
            if (byQ.TryGetValue(q, out var ans)) result.Add(ans);
            else result.Add(new ParsedAnswer(q, null, AnswerState.Blank, "", "missing or blank"));
        }
        return result;
    }

    private static ParsedAnswer Classify(int q, string rest, string raw)
    {
        if (string.IsNullOrWhiteSpace(rest) || Regex.IsMatch(rest, @"^(?:blank|empty|bo[‘’ʻ']?sh|-+|_+)$", RegexOptions.IgnoreCase))
            return new ParsedAnswer(q, null, AnswerState.Blank, raw, "blank");

        if (rest.Contains("[? unclear]", StringComparison.OrdinalIgnoreCase)
            || rest.Contains('?')
            || rest.Contains('~')
            || rest.Contains("unclear", StringComparison.OrdinalIgnoreCase)
            || rest.Contains("noaniq", StringComparison.OrdinalIgnoreCase))
            return new ParsedAnswer(q, null, AnswerState.Unclear, raw, "marked unclear");

        var letters = Regex.Matches(rest.ToUpperInvariant(), @"\b([A-Z])\b").Select(x => x.Groups[1].Value).ToList();
        if (letters.Count == 0 && Regex.IsMatch(rest, @"^[A-Za-z]{2,}$"))
            return new ParsedAnswer(q, null, AnswerState.Unclear, raw, "multiple or unclear letters");
        if (letters.Count > 1)
            return new ParsedAnswer(q, null, AnswerState.Unclear, raw, "multiple choices marked");
        var cleaned = Regex.Replace(rest, @"[\s.,;:()\[\]/\\]+", "").ToUpperInvariant();
        if (cleaned.Length != 1 || cleaned[0] is < 'A' or > 'E')
            return new ParsedAnswer(q, null, AnswerState.Unclear, raw, "unrecognized answer");
        return new ParsedAnswer(q, cleaned, AnswerState.Clear, raw);
    }

    public static StudentGrade Grade(string studentName, IReadOnlyDictionary<int, string> key, string ocrText)
    {
        var details = ParseStudentAnswers(ocrText, key);
        int correct = 0, wrong = 0, blank = 0, unclear = 0;
        var flagged = new List<int>();
        foreach (var d in details)
        {
            switch (d.State)
            {
                case AnswerState.Clear:
                    if (string.Equals(d.Choice, key[d.Number], StringComparison.OrdinalIgnoreCase)) correct++;
                    else wrong++;
                    break;
                case AnswerState.Blank:
                    blank++;
                    flagged.Add(d.Number);
                    break;
                case AnswerState.Unclear:
                    unclear++;
                    flagged.Add(d.Number);
                    break;
            }
        }
        double pct = key.Count == 0 ? 0 : Math.Round(correct * 100.0 / key.Count, 1);
        return new StudentGrade(studentName.Trim(), key.Count, correct, wrong, blank, unclear, pct, flagged.Count > 0, details, flagged);
    }

    public static List<QuestionMistake> AnalyzeMistakes(IReadOnlyDictionary<int, string> key, IReadOnlyList<StudentGrade> grades)
    {
        var list = new List<QuestionMistake>();
        foreach (var q in key.Keys.Order())
        {
            int wrong = 0, unclear = 0, clearCount = 0;
            foreach (var g in grades)
            {
                var ans = g.Details.FirstOrDefault(d => d.Number == q);
                if (ans == null || ans.State == AnswerState.Blank) continue;
                if (ans.State == AnswerState.Unclear) { unclear++; continue; }
                clearCount++;
                if (!string.Equals(ans.Choice, key[q], StringComparison.OrdinalIgnoreCase)) wrong++;
            }
            double missRate = clearCount == 0 ? 0 : Math.Round(wrong * 100.0 / clearCount, 1);
            list.Add(new QuestionMistake(q, key[q], wrong, unclear, clearCount, missRate));
        }
        return list.OrderByDescending(m => m.MissRatePercent).ThenByDescending(m => m.WrongCount).ThenBy(m => m.Number).ToList();
    }

    private static JsonElement J(object v) => JsonSerializer.SerializeToElement(v);

    public static string SaveGradebook(string path, string title, IReadOnlyDictionary<int, string> key, IReadOnlyList<StudentGrade> grades, Func<StudentGrade, int?>? mark = null)
    {
        var resultRows = new List<JsonElement[]>();
        for (int i = 0; i < grades.Count; i++)
        {
            var g = grades[i];
            int rowNo = i + 2;
            var flaggedStr = g.FlaggedQuestions.Count == 0 ? "" : string.Join(", ", g.FlaggedQuestions);
            resultRows.Add([
                J(g.StudentName),
                J(g.Correct),
                J(g.Wrong),
                J(g.Blank),
                J(g.Unclear),
                J($"=ROUND(B{rowNo}/{key.Count.ToString(CultureInfo.InvariantCulture)}*100,1)"),
                J(g.NeedsReview ? "NEEDS REVIEW" : "OK"),
                J(flaggedStr),
                J(mark?.Invoke(g) is { } m ? m : "")
            ]);
        }
        if (grades.Count > 0)
        {
            int last = grades.Count + 1;
            resultRows.Add([
                J("Class average"),
                J($"=ROUND(AVERAGE(B2:B{last}),1)"),
                J($"=ROUND(AVERAGE(C2:C{last}),1)"),
                J($"=SUM(D2:D{last})"),
                J($"=SUM(E2:E{last})"),
                J($"=ROUND(AVERAGE(F2:F{last}),1)"),
                J(grades.Any(g => g.NeedsReview) ? "CHECK FLAGGED" : "OK"),
                J(""),
                J("")
            ]);
        }
        var mistakes = AnalyzeMistakes(key, grades);
        var mistakeRows = mistakes.Select(m => new[]
        {
            J(m.Number), J(m.CorrectChoice), J(m.WrongCount), J(m.UnclearCount), J(m.GradedClearCount), J(m.MissRatePercent)
        }).ToArray();

        Xlsx.Save(path, [
            new SheetData("Results", ["Student", "Correct", "Wrong", "Blank", "Unclear", "%", "Status", "Flagged Questions", "Baho"], resultRows.ToArray()),
            new SheetData("Mistake Analysis", ["Question", "Key", "Wrong", "Unclear", "Clearly Answered", "Miss %"], mistakeRows)
        ]);
        return path;
    }

    public static string SavePracticeSheet(string path, string title, IReadOnlyList<QuestionMistake> mistakes, IReadOnlyDictionary<int, string>? prompts = null)
    {
        var weak = mistakes.Where(m => m.MissRatePercent >= 25 && m.WrongCount > 0).ToList();
        if (weak.Count == 0) weak = mistakes.Take(Math.Min(5, mistakes.Count)).ToList();

        var b = new Docx.Builder();
        b.Body.Append(Docx.Para(title, "Title"));
        b.Body.Append(Docx.Para("Ism: ____________________   Sinf: ________   Sana: ____________"));
        b.Body.Append(Docx.Para("Eng ko‘p xato qilingan savollar bo‘yicha mashq varaqasi", "Heading1"));
        var numId = b.NewNumbered();
        foreach (var m in weak)
        {
            var body = prompts != null && prompts.TryGetValue(m.Number, out var qtext) && !string.IsNullOrWhiteSpace(qtext)
                ? qtext
                : $"Savol #{m.Number} mavzusini qayta yeching (xato ulushi: {m.MissRatePercent}%).";
            b.Body.Append(Docx.Numbered(body, numId));
        }
        b.Body.Append(Docx.PageBreak());
        b.Body.Append(Docx.Para("Javoblar kaliti (o‘qituvchi uchun)", "Heading1"));
        var keyRows = weak.Select(m => new[] { J(m.Number.ToString()), J(m.CorrectChoice), J($"{m.MissRatePercent}%") }).ToArray();
        b.Body.Append(Docx.Table(["Savol", "To‘g‘ri javob", "Xato %"], keyRows));
        Docx.Save(path, title, b, Docx.PortraitSection());
        return path;
    }
}
