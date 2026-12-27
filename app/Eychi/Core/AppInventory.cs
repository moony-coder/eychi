using System.Text.Json;
using Microsoft.Win32;
namespace Eychi.Services;

public sealed record InstalledApp(string Name, string Exe, string Fingerprint);

/// <summary>Which apps are installed and which changed since the last look, so only their saved routines need rechecking. Stays on this PC.</summary>
public static class AppInventory
{
    private static string FilePath => Path.Combine(Paths.DataFolder, "app-inventory.json");
    private static readonly object Gate = new();

    /// <summary>(process name, program file) pairs from the Windows "App Paths" list.</summary>
    public static Func<IEnumerable<(string Name, string Exe)>> Source { get; set; } = () =>
    {
        var found = new List<(string, string)>();
        if (!OperatingSystem.IsWindows()) return found;
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            foreach (var sub in key?.GetSubKeyNames() ?? [])
            {
                using var app = key!.OpenSubKey(sub);
                if (app?.GetValue("") is string exe) found.Add((Path.GetFileNameWithoutExtension(sub).ToLowerInvariant(), exe.Trim('"')));
            }
        }
        return found;
    };

    public static List<InstalledApp> Load()
    {
        try { return JsonSerializer.Deserialize<List<InstalledApp>>(File.ReadAllText(FilePath)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Scans again and returns the names of apps whose program file changed.</summary>
    public static List<string> Refresh()
    {
        lock (Gate)
        {
            try
            {
                var old = Load().ToDictionary(a => a.Name, a => a.Fingerprint);
                var now = Source().DistinctBy(a => a.Name).Where(a => File.Exists(a.Exe))
                    .Select(a => new InstalledApp(a.Name, a.Exe, AppRepository.Describe(a.Exe))).ToList();
                AppSettings.WriteAtomic(FilePath, JsonSerializer.Serialize(now));
                return now.Where(a => old.TryGetValue(a.Name, out var was) && was != a.Fingerprint).Select(a => a.Name).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
        }
    }

    public static void Register(ToolRegistry r) => r.Add(new ToolDef("app_inventory",
        "List installed apps (give part of a name), with the ones updated since the last check.",
        Arg.Schema("""{"type":"object","properties":{"filter":{"type":"string"}}}"""),
        a => "Ilovalar tekshirilmoqda",
        (a, ctx) =>
        {
            var changed = Refresh();
            var filter = a.Str("filter", false, 60).Trim();
            var apps = Load().Where(x => x.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            return Task.FromResult($"OK. {apps.Count} apps: {string.Join(", ", apps.Take(60).Select(x => x.Name))}. Updated since last check: {(changed.Count == 0 ? "none" : string.Join(", ", changed))}.");
        }));
}
