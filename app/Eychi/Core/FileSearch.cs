using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Apostrophe-forgiving, typo-tolerant, date-filtered, and content/Windows-Search-index file search helpers (Part 10).</summary>
public static class FileSearch
{
    private static readonly string[] ContentExt = [".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".docx", ".xlsx", ".pptx", ".pdf"];

    /// <summary>Lower-case, Cyrillic transliterated, all apostrophe variants removed so o'quvchi / o‘quvchi / oquvchi / ўқувчи match.</summary>
    public static string Normalize(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var t = FastPath.Translit(s.ToLowerInvariant());
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t)
        {
            if (ch is '\'' or '’' or '‘' or 'ʻ' or 'ʼ' or '`' or '´') continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string[] QueryWords(string query) =>
        Normalize(query).Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>0 = no match. Higher = better match. Forgives apostrophes and small typos (edit distance 1 for 5-7 chars, 2 for 8+ chars).</summary>
    public static int ScoreName(string fileName, IReadOnlyList<string> queryWords)
    {
        if (queryWords.Count == 0) return 1;
        var normFull = Normalize(fileName);
        var stem = Normalize(Path.GetFileNameWithoutExtension(fileName));
        var tokens = Regex.Split(stem, @"[\s\-_\.()\[\]]+").Where(t => t.Length > 0).ToArray();
        int score = 0;
        foreach (var q in queryWords)
        {
            if (q.Length == 0) continue;
            if (normFull.Contains(q, StringComparison.Ordinal)) { score += 10; continue; }
            if (q.Length >= 5)
            {
                int maxDist = q.Length >= 8 ? 2 : 1;
                if (tokens.Any(tok => Distance(q, tok, maxDist) <= maxDist)) { score += 4; continue; }
            }
            return 0;
        }
        if (string.Join(' ', queryWords) == stem || string.Concat(queryWords) == Regex.Replace(stem, @"\s+", "")) score += 5;
        return score;
    }

    private static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        var cur = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (cur[j] < rowMin) rowMin = cur[j];
            }
            if (rowMin > limit) return limit + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Parses relative Uzbek/English/Russian date words or ISO YYYY-MM-DD into an inclusive start / exclusive end range.</summary>
    public static (DateTime? From, DateTime? To) ParseDateFilter(string? filter, DateTime today, string? after = null, string? before = null)
    {
        var day = today.Date;
        DateTime? from = null, to = null;
        var k = Normalize(filter ?? "").Trim();
        switch (k)
        {
            case "today" or "bugun" or "bugungi" or "segodnya":
                from = day; to = day.AddDays(1); break;
            case "yesterday" or "kecha" or "kechagi" or "vchera":
                from = day.AddDays(-1); to = day; break;
            case "last_week" or "last week" or "oxirgi hafta" or "otgan hafta" or "hafta" or "nedelya":
                from = day.AddDays(-7); to = day.AddDays(1); break;
            case "this_week" or "this week" or "bu hafta" or "shu hafta":
                int diff = ((int)day.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                from = day.AddDays(-diff); to = day.AddDays(1); break;
            case "this_month" or "this month" or "bu oy" or "shu oy":
                from = new DateTime(day.Year, day.Month, 1); to = day.AddDays(1); break;
            case "last_month" or "last month" or "oxirgi oy" or "otgan oy" or "30 days":
                from = day.AddDays(-30); to = day.AddDays(1); break;
            default:
                if (DateTime.TryParseExact(k, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
                { from = exact.Date; to = exact.Date.AddDays(1); }
                else if (k.Length > 0) // silently ignoring it returned files from any date
                    throw new ToolException($"Unknown date '{Arg.Cut(filter!, 30)}'. Use today, yesterday, last_week, this_week, this_month, last_month, YYYY-MM-DD, or after/before.");
                break;
        }
        if (DateTime.TryParseExact((after ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var a))
            from = a.Date;
        if (DateTime.TryParseExact((before ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var b))
            to = b.Date.AddDays(1);
        return (from, to);
    }

    public static bool MatchesDate(DateTime lastWriteTime, DateTime? from, DateTime? to) =>
        (from == null || lastWriteTime >= from.Value) && (to == null || lastWriteTime < to.Value);

    /// <summary>Sanitizes query text into plain alphanumeric terms safe for Windows Search SQL CONTAINS().</summary>
    public static string[] SanitizeIndexWords(string query) =>
        Regex.Matches(query ?? "", @"[\p{L}\p{N}]{2,}")
             .Select(m => m.Value)
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .Take(6)
             .ToArray();

    /// <summary>Queries the Windows Search index (SystemIndex) inside allowed roots via late-bound ADODB. Returns empty list if unavailable.</summary>
    public static List<string> QueryWindowsIndex(string query, IReadOnlyList<string> roots, int maxResults = 30)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var words = SanitizeIndexWords(query);
        if (words.Length == 0 || roots.Count == 0) return [];
        var prog = Type.GetTypeFromProgID("ADODB.Connection");
        if (prog == null) return [];
        dynamic? conn = null;
        dynamic? rs = null;
        var results = new List<string>();
        try
        {
            var scopes = string.Join(" OR ", roots.Select(r => $"SCOPE='file:{r.Replace('\\', '/').Replace("'", "''")}'"));
            var contains = string.Join(" AND ", words.Select(w => $"\"{w}\""));
            var sql = $"SELECT TOP {Math.Clamp(maxResults, 1, 60)} System.ItemPathDisplay FROM SystemIndex WHERE ({scopes}) AND CONTAINS('{contains}')";
            conn = Activator.CreateInstance(prog)!;
            conn.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            rs = conn.Execute(sql);
            while (!rs.EOF && results.Count < maxResults)
            {
                string? path = rs.Fields["System.ItemPathDisplay"]?.Value as string;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && !Paths.IsSecret(path) && roots.Any(r => Paths.IsInside(path, r)))
                    results.Add(path);
                rs.MoveNext();
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or ArgumentException) { }
        finally
        {
            try { rs?.Close(); } catch { }
            try { conn?.Close(); } catch { }
        }
        return results;
    }

    public static bool CanSearchContent(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ContentExt.Contains(ext) && new FileInfo(path).Length is > 0 and <= 5_000_000;
        }
        catch { return false; }
    }

    public static bool SearchInsideFile(string path, IReadOnlyList<string> normWords)
    {
        if (normWords.Count == 0 || !CanSearchContent(path) || Paths.IsSecret(path)) return false;
        try
        {
            var text = Normalize(DocReader.Read(path, 25_000, 10));
            return normWords.All(w => text.Contains(w, StringComparison.Ordinal));
        }
        catch { return false; }
    }

    public static string FormatMatches(IReadOnlyList<(FileSystemInfo Info, string How)> found, Func<long, string> formatSize)
    {
        if (found.Count == 0) return "No files found. Try fewer words, a date filter (today/yesterday/last_week), or another folder.";
        var lines = found.Select(f =>
            $"{f.Info.FullName}  ({(f.Info is FileInfo file ? formatSize(file.Length) : "folder")}, {f.Info.LastWriteTime:yyyy-MM-dd}{(f.How.Length > 0 ? ", " + f.How : "")})");
        var text = string.Join("\n", lines);
        if (found.Count >= 2)
            text += "\n[Multiple files match: ask the user which one they mean before opening, reading, or modifying it.]";
        return text;
    }
}
