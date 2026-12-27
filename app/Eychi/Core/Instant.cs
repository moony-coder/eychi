using System.Globalization;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Questions this PC can answer itself at once: the time, today's date and a two-number sum. No AI call, no cost.</summary>
public static class Instant
{
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private static string Normalize(string request) =>
        request.Trim().ToLowerInvariant().Replace('’', '‘').Replace('ʻ', '‘').TrimEnd('?', '.', '!', ' ');

    /// <summary>True only for complete time/date questions (excludes arithmetic like "12 + 3" which the speaker may continue).</summary>
    public static bool IsTimeOrDateQuestion(string request)
    {
        var t = Normalize(request);
        return t is "soat nechchi" or "soat necha" or "soat nechchi boldi" or "what time is it" or "который час" or "сколько времени"
            or "bugun qaysi kun" or "bugun nechanchi sana" or "bugungi sana" or "what is the date" or "какое сегодня число";
    }

    public static string? Answer(string request)
    {
        var t = Normalize(request);
        if (t is "soat nechchi" or "soat necha" or "soat nechchi boldi" or "what time is it" or "который час" or "сколько времени")
            return "Soat " + Now().ToString("HH:mm", CultureInfo.InvariantCulture);
        if (t is "bugun qaysi kun" or "bugun nechanchi sana" or "bugungi sana" or "what is the date" or "какое сегодня число")
            return "Bugun " + Now().ToString("dd.MM.yyyy, dddd", CultureInfo.GetCultureInfo("uz-Latn-UZ"));
        var m = Regex.Match(t, @"^(\d{1,9}(?:[.,]\d{1,6})?)\s*([-+*/x×÷])\s*(\d{1,9}(?:[.,]\d{1,6})?)(?:\s*(?:=|nechchi|necha))?$");
        if (!m.Success) return null;
        decimal Num(int i) => decimal.Parse(m.Groups[i].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        decimal a = Num(1), b = Num(3);
        var op = m.Groups[2].Value;
        if (op is "/" or "÷" && b == 0) return "Nolga bo‘lib bo‘lmaydi.";
        decimal r = op switch { "+" => a + b, "-" => a - b, "/" or "÷" => a / b, _ => a * b };
        return Math.Round(r, 6).ToString("0.######", CultureInfo.InvariantCulture);
    }
}
