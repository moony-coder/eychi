using System.Diagnostics;
namespace Eychi.Services;

/// <summary>Records which non-visual interfaces a running app appears to offer. Findings are leads to test, not proof that they work.</summary>
public static class AppDiscovery
{
    private static readonly Dictionary<string, string> ComNames = new()
    { ["winword"] = "Word.Application", ["excel"] = "Excel.Application", ["powerpnt"] = "PowerPoint.Application", ["outlook"] = "Outlook.Application", ["photoshop"] = "Photoshop.Application" };

    public static void Register(ToolRegistry r) => r.Add(new ToolDef("app_discover",
        "Find which automation interfaces a RUNNING app seems to offer (app = process name). Use before working out how to control an unfamiliar app.",
        Arg.Schema("""{"type":"object","properties":{"app":{"type":"string"}},"required":["app"]}"""),
        a => "Ilova o‘rganilmoqda",
        (a, ctx) =>
        {
            var app = a.Str("app", true, 60).Trim().ToLowerInvariant().Replace(".exe", "");
            string? exe = null;
            foreach (var p in Process.GetProcessesByName(app))
                using (p)
                    try { exe ??= p.MainModule?.FileName; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            if (exe == null) throw new ToolException("The app is not running, or Windows does not allow reading it.");
            var folder = Path.GetDirectoryName(exe)!;
            var found = new List<string> { "version: " + (AppRepository.Fingerprint(app) ?? "unknown") };
            if (OperatingSystem.IsWindows() && ComNames.TryGetValue(app, out var id) && Type.GetTypeFromProgID(id) != null) found.Add("COM automation registered: " + id);
            if (File.Exists(Path.Combine(folder, "resources", "app.asar")) || File.Exists(Path.Combine(folder, "chrome_100_percent.pak"))) found.Add("Chromium-based: may expose a DevTools port if started with one");
            try
            {
                var libs = Directory.EnumerateFiles(folder, "*.tlb").Select(Path.GetFileName).Take(5).ToList();
                if (libs.Count > 0) found.Add("type libraries: " + string.Join(", ", libs));
                var tools = Directory.EnumerateFiles(folder, "*cli*.exe").Select(Path.GetFileName).Take(5).ToList();
                if (tools.Count > 0) found.Add("possible command-line tools: " + string.Join(", ", tools));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            found.Add("saved routines: " + AppRepository.Load().Count(s => s.App == app));
            return Task.FromResult("OK. " + string.Join("; ", found));
        }));
}
