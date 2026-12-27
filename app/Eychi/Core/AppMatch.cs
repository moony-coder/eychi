using System.Text.Json;
namespace Eychi.Services;

/// <summary>Which installed app a name means, and whether an open window belongs to it. Pure code, tested on any OS.</summary>
public static class AppMatch
{
    public sealed record App(string Name, string Id);

    // programs whose process is not named like the app
    private static readonly Dictionary<string, string> Processes = new(StringComparer.Ordinal)
    {
        ["word"] = "winword", ["powerpoint"] = "powerpnt", ["edge"] = "msedge", ["microsoftedge"] = "msedge",
        ["googlechrome"] = "chrome", ["visualstudiocode"] = "code", ["telegramdesktop"] = "telegram",
    };

    private static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>The list printed by "Get-StartApps | ConvertTo-Json" (one object or an array).</summary>
    public static List<App> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json.Trim());
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return items.Select(e => new App(e.GetProperty("Name").GetString() ?? "", e.GetProperty("AppID").GetString() ?? ""))
            .Where(a => a.Name.Length > 0 && a.Id.Length > 0).ToList();
    }

    /// <summary>Apps whose name contains the words: the exact name first, then names that start with it, then the shortest.</summary>
    public static List<App> Find(IEnumerable<App> apps, string name) => apps
        .Where(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
        .OrderBy(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? 0 : a.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
        .ThenBy(a => a.Name.Length).Take(5).ToList();

    /// <summary>Strict, so a browser tab or a document that only MENTIONS the app is not taken for it.</summary>
    public static bool IsAppWindow(string app, string title, string process)
    {
        var a = Norm(app);
        if (a.Length == 0) return false;
        var p = Norm(process);
        if (p == a || (Processes.TryGetValue(a, out var known) && p == known)) return true;
        return title.Equals(app, StringComparison.OrdinalIgnoreCase)
            || title.EndsWith(" - " + app, StringComparison.OrdinalIgnoreCase)
            || title.EndsWith(" – " + app, StringComparison.OrdinalIgnoreCase);
    }
}
