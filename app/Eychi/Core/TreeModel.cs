using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>A control as the operating system reported it, before Eychi orders, de-duplicates and numbers it. <paramref name="Handle"/> is the platform object (a UI Automation element).</summary>
public sealed record RawControl(string Role, string Name, double Left, double Top, double Width, double Height, bool Enabled, bool Focused, object? Handle);

/// <summary>A numbered control. The number (<see cref="Ref"/>) is stable: the same control gets the same number in every later snapshot of the same window.</summary>
public sealed record ShapedControl(string Ref, string Key, RawControl Raw, string Value)
{
    public string Role => Raw.Role; public string Name => Raw.Name; public bool Focused => Raw.Focused; public bool Enabled => Raw.Enabled;
    public string Line()
    {
        var pos = Role == "edit" ? (Raw.Top > 520 ? " (bottom)" : Raw.Top < 220 ? " (top)" : "") : "";
        return $"{Ref} [{Role}] {Name}{pos}" + (Value.Length > 0 ? $" =\"{Value}\"" : "") + (Focused ? " *focused*" : "") + (Enabled ? "" : " (disabled)");
    }
}

/// <summary>Remembers which number belongs to which control (role + name + n-th duplicate) so numbers do not jump between snapshots.</summary>
public sealed class RefBook
{
    private readonly Dictionary<string, int> _ids = new();
    private int _next = 1;
    public void Reset() { _ids.Clear(); _next = 1; }
    public string RefFor(string key) { if (!_ids.TryGetValue(key, out var id)) _ids[key] = id = _next++; return "e" + id; }
}

public static class TreeModel
{
    public static string Squash(string? s, int max)
    {
        s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    /// <summary>
    /// Reading order (rows of ~12 px from the top, then left to right), identical neighbours merged (same role, name and place), optional filter by name/role, numbered through the book.
    /// The filter is applied AFTER numbering the full list, so a control has the same number whether or not the AI filtered.
    /// </summary>
    public static List<ShapedControl> Shape(IEnumerable<RawControl> raw, RefBook book, string? query, int limit)
    {
        // Sort by vertical center (rows of ~16 px) so taller right-hand buttons (e.g. YouTube's magnifying glass) do not precede the text box beside them.
        var sorted = raw.OrderBy(r => (int)((r.Top + r.Height / 2) / 16)).ThenBy(r => r.Left).ToList();
        // Drop plain 'text' labels that share the exact same spot as a real clickable control (e.g. YouTube "475 likes" over the Like button).
        var buttonSpots = sorted.Where(r => r.Role is "button" or "link" or "checkbox" or "tab" or "menu" or "item")
            .Select(r => ((int)(r.Left + r.Width / 2) / 20, (int)(r.Top + r.Height / 2) / 20)).ToHashSet();
        var seen = new HashSet<string>(); var dup = new Dictionary<string, int>();
        var all = new List<ShapedControl>();
        foreach (var r in sorted)
        {
            if (r.Role == "text" && buttonSpots.Contains(((int)(r.Left + r.Width / 2) / 20, (int)(r.Top + r.Height / 2) / 20))) continue;
            if (!seen.Add($"{r.Role}|{r.Name}|{(int)r.Left / 6}|{(int)r.Top / 6}")) continue;
            var baseKey = r.Role + "|" + r.Name;
            int nth = dup[baseKey] = dup.GetValueOrDefault(baseKey) + 1;
            var key = nth == 1 ? baseKey : baseKey + "#" + nth;
            all.Add(new ShapedControl(book.RefFor(key), key, r, ""));
        }
        IEnumerable<ShapedControl> q = all;
        if (!string.IsNullOrEmpty(query))
            q = q.Where(c => c.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || c.Role.Equals(query, StringComparison.OrdinalIgnoreCase));
        return q.Take(limit).ToList();
    }

    /// <summary>What changed between two snapshots, in a few words. Contains "[no-change]" when nothing did.</summary>
    public static string Diff(IReadOnlyCollection<string> beforeKeys, string beforeTitle, string beforeFocus, IReadOnlyList<ShapedControl> now, string title)
    {
        var before = beforeKeys.ToHashSet();
        var nowKeys = now.Select(n => n.Key).ToHashSet();
        var added = now.Where(n => !before.Contains(n.Key)).ToList();
        var removed = before.Where(k => !nowKeys.Contains(k)).OrderBy(k => k).ToList();
        string focus = FocusName(now);
        var sb = new StringBuilder();
        if (title != beforeTitle) sb.Append($" Window title now: «{Squash(title, 80)}».");
        if (added.Count > 0) sb.Append(" New: " + string.Join("; ", added.Take(8).Select(a => a.Line())) + (added.Count > 8 ? $" (+{added.Count - 8} more)" : "") + ".");
        if (removed.Count > 0) sb.Append(" Gone: " + string.Join("; ", removed.Take(6).Select(k => k.Replace("|", " "))) + (removed.Count > 6 ? $" (+{removed.Count - 6} more)" : "") + ".");
        if (focus != beforeFocus && focus.Length > 0) sb.Append($" Focus: {focus}.");
        if (sb.Length == 0) sb.Append(" [no-change] Nothing visible changed in the window.");
        return sb.ToString();
    }

    public static string FocusName(IEnumerable<ShapedControl> s) => s.FirstOrDefault(n => n.Focused) is { } f ? $"[{f.Role}] {f.Name}" : "";
}
