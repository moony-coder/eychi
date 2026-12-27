using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Makes a spoken word and a button's name comparable: one alphabet, no apostrophes, marks, shortcut hints or Uzbek endings.</summary>
public static class ControlText
{
    private static readonly Regex Shortcut = new(@"\((?:(?:ctrl|alt|shift|win)\s*\+|f\d)[^)]*\)|\t.*$|\b(?:ctrl|alt|shift)\+\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NotWord = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);

    public static bool IsCyrillic(string? s) => (s ?? "").Any(c => c is >= '\u0400' and <= '\u04FF');

    public static string Normalize(string? s)
    {
        var t = Shortcut.Replace(s ?? "", " ").Replace("&", "").ToLowerInvariant();
        t = Regex.Replace(t, "[‘’ʻ'`´]", "");
        t = FastPath.Translit(t);
        return NotWord.Replace(t, " ").Trim();
    }

    /// <summary>Words people add around a name: "saqlash tugmasini", "the Save button", "кнопку Сохранить".</summary>
    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal)
    { "tugma", "tugmasi", "tugmani", "tugmasini", "tugmachasi", "tugmachasini", "knopka", "knopku", "button", "the", "a", "an", "ustiga", "degan", "yozuvi", "yozuvini", "katak", "katagi", "katagini", "belgisi", "belgisini", "tumbler", "tumblerini", "switch", "toggle", "checkbox", "box", "menu", "tab", "menyusi" };

    /// <summary>The normalized name without the filler words, plus the same without the Uzbek "-ni" ending. The first is what was said.</summary>
    public static IReadOnlyList<string> Forms(string? spoken)
    {
        var said = Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var words = said.Where(w => !Noise.Contains(w)).ToList();
        if (words.Count == 0) words = said; // a button really named "Menu" or "Switch"
        if (words.Count > 1 && words[^1] == "ni") words.RemoveAt(words.Count - 1);
        if (words.Count == 0) return [];
        var full = string.Join(' ', words);
        var last = words[^1];
        if (last.Length > 4 && last.EndsWith("ni", StringComparison.Ordinal))
            return [full, string.Join(' ', words.Take(words.Count - 1).Append(last[..^2]))];
        return [full];
    }

    /// <summary>A name for an icon button from what the app's programmer called it: "btnSearch_2" becomes "search". Empty when it says nothing.</summary>
    public static string NameFromHints(string? help, string? automationId)
    {
        var h = (help ?? "").Trim();
        if (h.Length is > 1 and <= 60) return h;
        var id = (automationId ?? "").Trim();
        if (id.Length is 0 or > 60 || id.All(c => char.IsDigit(c) || c is '-' or '_') || Guid.TryParse(id, out _)) return "";
        id = Regex.Replace(id, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|[_\\-.]+", " ");
        var words = id.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("btn" or "button" or "img" or "icon" or "ctrl" or "control" or "id" or "part" or "pb") && !w.All(char.IsDigit)).ToList();
        var name = string.Join(' ', words);
        return name.Length > 2 && words.Count <= 5 ? name : "";
    }
}
