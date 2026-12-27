using System.Diagnostics;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>One saved routine. VerifiedOn is the app fingerprint it last passed its check on (null = never).</summary>
public sealed record AppSkill(string App, string Name, string Steps, string? VerifiedOn, string Source);

/// <summary>Application Intelligence Repository, first version: per-app routines that are trusted only for the app build they passed on.</summary>
public static class AppRepository
{
    private static string FilePath => Path.Combine(Paths.DataFolder, "app-skills.json");

    /// <summary>Version, size and date of the running app's program file (null when it cannot be read).</summary>
    public static Func<string, string?> Fingerprint { get; set; } = app =>
    {
        try
        {
            foreach (var p in Process.GetProcessesByName(app))
                using (p)
                    if (p.MainModule?.FileName is { } exe)
                        return Describe(exe);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        // not running: look up the installed program file instead
        var known = AppInventory.Load().FirstOrDefault(a => a.Name == app);
        return known != null && File.Exists(known.Exe) ? Describe(known.Exe) : null;
    };

    internal static string Describe(string exe)
    {
        var f = new FileInfo(exe);
        return $"{FileVersionInfo.GetVersionInfo(exe).FileVersion}|{f.Length}|{f.LastWriteTimeUtc:O}";
    }

    public static List<AppSkill> Load()
    {
        try { return JsonSerializer.Deserialize<List<AppSkill>>(File.ReadAllText(FilePath)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private static void Put(AppSkill s)
    {
        var all = Load();
        all.RemoveAll(x => x.App == s.App && x.Name == s.Name);
        all.Add(s);
        AppSettings.WriteAtomic(FilePath, JsonSerializer.Serialize(all));
    }

    private static string State(AppSkill s) =>
        s.VerifiedOn == null ? "candidate" : Fingerprint(s.App) is not { } now ? "unchecked (app not running)" : now == s.VerifiedOn ? "verified" : "outdated (app changed)";

    public static void Register(ToolRegistry r) => r.Add(new ToolDef("app_skill",
        "Saved routines for apps, to avoid working out the same steps again. action=list (app) first; action=run (app, name); " +
        "action=save (app, name, actions) after a job worked: actions are batch steps that find controls by 'name' (never ref or id), and the LAST must be wait_for, which proves the result. app = process name, e.g. winword.",
        Arg.Schema("""{"type":"object","properties":{"action":{"type":"string","enum":["list","run","save"]},"app":{"type":"string"},"name":{"type":"string"},"actions":{"type":"array","items":{"type":"object","properties":{"tool":{"type":"string"},"name":{"type":"string"},"action":{"type":"string"},"text":{"type":"string"},"keys":{"type":"string"},"target":{"type":"string"},"title":{"type":"string"},"gone":{"type":"boolean"},"seconds":{"type":"integer"}},"required":["tool"]}}},"required":["action","app"]}"""),
        a => "Ilova ko‘nikmasi: " + a.Str("app", false, 60),
        async (a, ctx) =>
        {
            var app = a.Str("app", true, 60).Trim().ToLowerInvariant();
            if (app.EndsWith(".exe")) app = app[..^4];
            var action = a.Str("action", true, 10);
            if (action == "list")
            {
                var mine = Load().Where(s => s.App == app).ToList();
                return mine.Count == 0 ? "OK. No saved routines for this app." : "OK. " + string.Join("; ", mine.Select(s => $"{s.Name}: {State(s)}"));
            }
            var name = a.Str("name", true, 80).Trim();
            if (action == "save")
            {
                var steps = a.Items("actions", BatchTools.MaxSteps);
                bool temporary = steps.Any(s => s.ValueKind != JsonValueKind.Object || s.TryGetProperty("ref", out _) || s.TryGetProperty("id", out _));
                if (steps.Length == 0 || temporary || steps[^1].Str("tool", false, 40) != "wait_for")
                    throw new ToolException("A routine needs steps without ref or id, ending with wait_for.");
                var json = JsonSerializer.Serialize(steps);
                // a stored routine runs later, so the user sees it first (protects against instructions planted in a page or file)
                await ctx.Ask(new ApprovalRequest("Save routine", $"{app}: {name}", json, Danger: true));
                Put(new(app, name, json, null, "saved from task: " + Arg.Cut(ctx.Request, 200)));
                return "OK. Saved as a candidate; it becomes verified after it runs and passes its check.";
            }
            if (action != "run") throw new ToolException("action must be list, run or save.");
            var skill = Load().FirstOrDefault(s => s.App == app && s.Name == name) ?? throw new ToolException("No such routine. Use action=list.");
            using var d = JsonDocument.Parse($"{{\"actions\":{skill.Steps}}}");
            var batch = r.Find("batch") ?? throw new ToolException("batch is not available.");
            var result = await ToolRunner.Run(batch, d.RootElement.Clone(), ctx);
            // a refusal or a redirection says nothing about whether the routine works
            if (result.StartsWith("OK. Batch finished", StringComparison.Ordinal)) Put(skill with { VerifiedOn = Fingerprint(app) });
            else if (result.StartsWith("ERROR", StringComparison.Ordinal)) Put(skill with { VerifiedOn = null });
            return result;
        }));
}
