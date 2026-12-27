using System.Text.Json;

namespace Eychi.Services;

public sealed record ReplayStep(string Tool, string Args);

/// <summary>Remembers the actions of a finished task. The same command later runs with no AI call.</summary>
public static class Replay
{
    private static string File_ => Path.Combine(Paths.DataFolder, "replays.json");
    private static readonly string[] Ignored = ["batch", "screen_snapshot", "wait", "wait_for"];
    private static readonly string[] Starters = ["launch_app", "open_item", "switch_window"];

    public static string Key(string request)
    {
        var words = new string(request.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '\'' or '’' or '‘' ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.SkipWhile(w => w is "eychi" or "hey"));
    }

    /// <summary>Null when the task is not safe to repeat blindly.</summary>
    public static List<ReplayStep>? Keep(string request, IEnumerable<(string Tool, string Args, string Result)> trace)
    {
        var steps = new List<ReplayStep>();
        foreach (var (tool, args, result) in trace)
        {
            if (result.StartsWith("ERROR") || result.StartsWith("DENIED") || result.Contains("[no-change]")) return null;
            if (Ignored.Contains(tool)) continue;
            using var d = JsonDocument.Parse(args);
            var a = d.RootElement;
            string Get(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            bool safe = tool switch
            {
                "launch_app" or "open_item" or "switch_window" or "wait_for_window" => true,
                // typed text must be words the user said, never something read from the screen (it would be stale)
                "act" => Get("ref") == "" && Get("name") != "" && request.Contains(Get("text"), StringComparison.OrdinalIgnoreCase),
                "press_keys" => !new[] { "ctrl+v", "ctrl+c", "ctrl+x", "delete", "alt+f4" }.Any(k => Get("keys").ToLowerInvariant().Contains(k)),
                _ => false,
            };
            if (!safe) return null;
            steps.Add(new(tool, args));
        }
        return steps.Count > 0 && Starters.Contains(steps[0].Tool) ? steps : null;
    }

    private static Dictionary<string, List<ReplayStep>> Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, List<ReplayStep>>>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (JsonException e) { Diagnostics.Damaged(File_, e); return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("saved shortcuts not read", e); return new(); }
    }

    public static List<ReplayStep>? Find(string request) => Load().GetValueOrDefault(Key(request));

    /// <summary>steps == null forgets the command.</summary>
    public static void Save(string request, List<ReplayStep>? steps)
    {
        var all = Load();
        if (steps == null) all.Remove(Key(request)); else all[Key(request)] = steps;
        try { AppSettings.WriteAtomic(File_, JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("saved shortcuts not written", e); }
    }
}
