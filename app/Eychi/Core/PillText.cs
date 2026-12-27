namespace Eychi.Services;

/// <summary>
/// Text for the listening pill. The pill is small, and the words the user is saying keep growing, so what it shows is the END of the sentence
/// (the newest words), starting at a whole word, with "…" in front when the beginning was cut. Pure code, tested on any OS.
/// </summary>
public static class PillText
{
    /// <summary>Longest live text the pill shows, in characters.</summary>
    public const int LiveMax = 44;

    /// <summary>The newest words of <paramref name="s"/>, at most <paramref name="max"/> characters including the leading "…".</summary>
    public static string Tail(string? s, int max = LiveMax)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        // one line, single spaces
        var t = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length <= max) return t;
        int keep = max - 1; // room for the "…"
        var cut = t[^keep..];
        // The cut may land in the middle of a word: then drop that half word, unless that would throw away more than half of what fits.
        bool midWord = t[t.Length - keep - 1] != ' ';
        if (midWord)
        {
            int sp = cut.IndexOf(' ');
            if (sp >= 0 && sp < keep / 2) cut = cut[(sp + 1)..];
        }
        return "…" + cut.TrimStart();
    }
}
