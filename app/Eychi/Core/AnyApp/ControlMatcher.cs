namespace Eychi.Services;

/// <summary>One control of the front window, as the snapshot lists it.</summary>
public sealed record UiItem(string Ref, string Role, string Name, string Value, bool Enabled, bool Focused);

public enum MatchKind { None, One, Several }

/// <param name="Items">One: the control. Several: the look-alikes in reading order. None: empty.</param>
public sealed record MatchResult(MatchKind Kind, IReadOnlyList<UiItem> Items, int Score);

/// <summary>Which control did the person mean? Scored, never guessed: a tie is returned as a tie.</summary>
public static class ControlMatcher
{
    public const int Exact = 100, Meaning = 90, Start = 80, Words = 70, Typo = 60;
    private static readonly string[] Clickable = ["button", "menu", "tab", "link", "checkbox", "radio", "dropdown", "item"];

    public static int Score(string name, IReadOnlyList<string> forms)
    {
        var n = ControlText.Normalize(name);
        if (n.Length == 0 || forms.Count == 0) return 0;
        if (forms.Contains(n)) return Exact;
        if (forms.Any(f => ControlLexicon.Same(f, n))) return Meaning;
        int best = 0;
        var nw = n.Split(' ');
        foreach (var form in forms)
            foreach (var v in ControlLexicon.Variants(form))
            {
                if (v.Length < 2) continue;
                if (n.StartsWith(v + " ", StringComparison.Ordinal)) best = Math.Max(best, Start);
                else if (v.Split(' ').All(nw.Contains)) best = Math.Max(best, Words);
                else if (v.Length >= 5 && Distance(v, n) <= (v.Length >= 8 ? 2 : 1)) best = Math.Max(best, Typo);
            }
        return best;
    }

    public static MatchResult Find(IReadOnlyList<UiItem> items, string spoken, IReadOnlyList<string>? roles = null)
    {
        var forms = ControlText.Forms(spoken);
        var scored = items.Where(i => roles == null || roles.Contains(i.Role))
            .Select(i => (Item: i, Score: Score(i.Name, forms))).Where(x => x.Score >= Typo).ToList();
        if (scored.Count == 0) return new(MatchKind.None, [], 0);
        // a real control beats a plain text label with the same words
        if (scored.Any(x => Clickable.Contains(x.Item.Role) || x.Item.Role == "edit")) scored.RemoveAll(x => x.Item.Role is "text" or "page");
        if (scored.Any(x => x.Item.Enabled)) scored.RemoveAll(x => !x.Item.Enabled);
        int top = scored.Max(x => x.Score);
        var winners = scored.Where(x => x.Score == top).Select(x => x.Item).ToList();
        // a weak (misheard or partial) match is never good enough for a button that sends, pays or deletes
        if (top < Meaning && winners.Any(w => IsRisky(w))) return new(MatchKind.None, [], top);
        return new(winners.Count == 1 ? MatchKind.One : MatchKind.Several, winners, top);
    }

    private static bool IsRisky(UiItem i) => RiskWords.Element(i.Role, i.Name)
        || new[] { "delete", "send", "pay", "buy" }.Any(w => ControlText.Normalize(i.Name).Split(' ').Any(x => ControlLexicon.Same(x, w)));

    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return 99;
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        var cur = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
