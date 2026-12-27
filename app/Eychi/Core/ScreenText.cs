using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>A word as on-device OCR saw it, in pixels of the captured region.</summary>
public sealed record OcrWordBox(string Text, double X, double Y, double W, double H);
public sealed record OcrRow(IReadOnlyList<OcrWordBox> Words)
{
    public string Text => string.Join(' ', Words.Select(w => w.Text));
}

/// <summary>One numbered OCR target box (pixel coords relative to the captured region).</summary>
public sealed record MarkTarget(int Id, string Text, double X, double Y, double W, double H);

/// <summary>Active numbered screenshot targets scoped to the view they were captured from.</summary>
public sealed record ScreenMarkSet(IReadOnlyList<MarkTarget> Marks, int ViewX, int ViewY, int ViewW, int ViewH);

/// <summary>Turns OCR words into what the AI reads and what Eychi can click.</summary>
public static class ScreenText
{
    public const int MaxRows = 120;
    public const int MaxMarks = 60;

    /// <summary>Is there enough text that it can stand in for a picture?</summary>
    public static bool Enough(IReadOnlyList<OcrRow> rows) => rows.Count >= 3 && rows.Sum(r => r.Text.Length) >= 40;

    /// <summary>Builds numbered clickable OCR boxes. Wide horizontal gaps split toolbar items into separate marks.</summary>
    public static List<MarkTarget> BuildMarks(IReadOnlyList<OcrRow> rows, int maxMarks = MaxMarks)
    {
        var raw = new List<(string Text, double X, double Y, double W, double H)>();
        foreach (var r in rows)
        {
            if (r.Words.Count == 0) continue;
            var ordered = r.Words.OrderBy(w => w.X).ToList();
            double avgH = Math.Max(8, ordered.Average(w => w.H));
            double gapLimit = Math.Max(22, avgH * 1.8);
            var group = new List<OcrWordBox> { ordered[0] };
            void Flush()
            {
                var txt = string.Join(' ', group.Select(w => w.Text)).Trim();
                if (txt.Any(char.IsLetterOrDigit))
                {
                    double minX = group.Min(w => w.X), minY = group.Min(w => w.Y);
                    double maxX = group.Max(w => w.X + w.W), maxY = group.Max(w => w.Y + w.H);
                    raw.Add((Mask(txt), minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY)));
                }
                group.Clear();
            }
            for (int i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1]; var cur = ordered[i];
                if (cur.X - (prev.X + prev.W) > gapLimit || group.Count >= 5) Flush();
                group.Add(cur);
            }
            Flush();
        }
        var sorted = raw.OrderBy(b => (int)(b.Y / 12)).ThenBy(b => b.X).ToList();
        var marks = new List<MarkTarget>();
        foreach (var b in sorted)
        {
            double cx = b.X + b.W / 2, cy = b.Y + b.H / 2;
            bool dup = marks.Any(m => Math.Abs((m.X + m.W / 2) - cx) <= 8 && Math.Abs((m.Y + m.H / 2) - cy) <= 8);
            if (dup) continue;
            marks.Add(new MarkTarget(marks.Count + 1, Arg.Cut(b.Text, 80), b.X, b.Y, b.W, b.H));
            if (marks.Count >= maxMarks) break;
        }
        return marks;
    }

    /// <summary>Short masked legend matching the numbers drawn on the screenshot.</summary>
    public static string FormatMarks(IReadOnlyList<MarkTarget> marks) =>
        string.Join("\n", marks.Select(m => $"[{m.Id}] \"{Arg.Cut(Mask(m.Text), 60)}\""));

    /// <summary>Turns a mark number from the latest numbered screenshot into real desktop pixels, or null if invalid/out of bounds.</summary>
    public static (int Px, int Py, string Text)? ResolveMark(ScreenMarkSet? set, int id)
    {
        if (set == null || id < 1 || set.ViewW <= 0 || set.ViewH <= 0) return null;
        var m = set.Marks.FirstOrDefault(x => x.Id == id);
        if (m == null) return null;
        double cx = m.X + m.W / 2, cy = m.Y + m.H / 2;
        if (cx < 0 || cy < 0 || cx >= set.ViewW || cy >= set.ViewH) return null;
        return (set.ViewX + (int)Math.Round(cx), set.ViewY + (int)Math.Round(cy), m.Text);
    }

    /// <summary>Card-like numbers never leave the PC.</summary>
    public static string Mask(string s) => Regex.Replace(s, @"(?<!\d)(?:\d[ \-]?){12,18}\d(?!\d)", "‹number hidden›");

    /// <summary>"text" @x,y per line, x,y = centre of the line from 0 to 1000 (the same scale the mouse tools use).</summary>
    public static string Format(IReadOnlyList<OcrRow> rows, int width, int height, string? query = null)
    {
        var sb = new StringBuilder(); int n = 0;
        foreach (var r in rows.Where(r => r.Words.Count > 0).OrderBy(r => (int)(r.Words.Min(w => w.Y) / 12)).ThenBy(r => r.Words.Min(w => w.X)))
        {
            if (!string.IsNullOrEmpty(query) && !r.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
            if (++n > MaxRows) { sb.Append("\n[more lines not shown: use query]"); break; }
            var (x, y) = Centre(r.Words);
            sb.Append($"\n\"{Arg.Cut(Mask(r.Text), 160)}\" @{Scale(x, width)},{Scale(y, height)}");
        }
        return sb.ToString();
    }

    public static (double x, double y) Centre(IReadOnlyList<OcrWordBox> w) =>
        ((w.Min(a => a.X) + w.Max(a => a.X + a.W)) / 2, (w.Min(a => a.Y) + w.Max(a => a.Y + a.H)) / 2);

    private static int Scale(double v, int size) => size <= 1 ? 0 : Math.Clamp((int)Math.Round(v / (size - 1) * 1000), 0, 1000);

    private static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Every place where the phrase stands as whole words ("OK" does not match "Look"). Punctuation and apostrophes are ignored, because OCR often gets them wrong.</summary>
    public static List<(string Row, List<OcrWordBox> Words)> Find(IReadOnlyList<OcrRow> rows, string phrase)
    {
        var want = Plain(phrase);
        var hits = new List<(string, List<OcrWordBox>)>();
        if (want.Length == 0) return hits;
        foreach (var r in rows)
            for (int i = 0; i < r.Words.Count; i++)
            {
                if (Plain(r.Words[i].Text).Length == 0) continue;
                var have = "";
                for (int j = i; j < r.Words.Count && have.Length < want.Length; j++)
                {
                    have += Plain(r.Words[j].Text);
                    if (have == want) { hits.Add((r.Text, r.Words.Skip(i).Take(j - i + 1).ToList())); i = j; break; }
                }
            }
        return hits;
    }
}
