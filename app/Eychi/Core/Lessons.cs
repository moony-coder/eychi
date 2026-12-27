using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

public sealed record Lesson(string App, string Text);
public sealed record Done(string App, string Step);

/// <summary>
/// Learning between conversations, for any app. Written by the program from what really happened (not by the AI):
/// a step that failed or had to be closed with Esc, what worked instead, and steps the user called wrong.
/// </summary>
public static class Lessons
{
    private const int Keep = 150;
    private static string File_ => Path.Combine(Paths.DataFolder, "lessons.json");
    private static readonly string[] Steps = ["act", "click_control", "press_keys", "mouse_click"];

    public static List<Lesson> Load()
    {
        try { return File.Exists(File_) ? JsonSerializer.Deserialize<List<Lesson>>(File.ReadAllText(File_)) ?? new() : new(); }
        catch (JsonException e) { Diagnostics.Damaged(File_, e); return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("lessons not read", e); return new(); }
    }

    public static void Add(string app, string text)
    {
        if (app.Length < 3 || text.Length == 0) return;
        var all = Load();
        var lesson = new Lesson(app, Arg.Cut(text.Replace('\n', ' '), 220));
        all.Remove(lesson); all.Add(lesson);
        if (all.Count > Keep) all.RemoveRange(0, all.Count - Keep);
        try { Directory.CreateDirectory(Paths.DataFolder); AppSettings.WriteAtomic(File_, JsonSerializer.Serialize(all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("lessons not saved", e); }
    }

    private static string Field(string json, string name)
    {
        try { using var d = JsonDocument.Parse(json); return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : ""; }
        catch (JsonException) { return ""; }
    }

    /// <summary>"chat - Google Chrome" → "Google Chrome"; "Telegram (3)" → "Telegram".</summary>
    internal static string AppName(string title)
    {
        var last = title.Split([" - ", " – ", " — "], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        return System.Text.RegularExpressions.Regex.Replace(last, @"\s*\(\d+\)", "").Trim();
    }

    /// <summary>A step in words that still mean something tomorrow (temporary refs are useless), or "".</summary>
    private static string Words(string tool, string args)
    {
        if (tool == "press_keys") return Field(args, "keys") is { Length: > 0 } k ? "key " + k : "";
        var name = Field(args, "name");
        return name.Length == 0 ? "" : (Field(args, "action") is { Length: > 0 } a ? a : "click") + " «" + Arg.Cut(name, 60) + "»";
    }

    /// <summary>Saves what this task teaches and returns its screen steps (for "that was wrong" said afterwards).</summary>
    public static List<Done> Learn(IReadOnlyList<(string Tool, string Args, string Result)> trace)
    {
        var app = ""; var did = new List<Done>(); var failed = new List<string>();
        foreach (var (tool, args, result) in trace)
        {
            var title = System.Text.RegularExpressions.Regex.Match(result, "^SNAPSHOT#\\d+ window «([^»]*)»");
            if (title.Success) app = AppName(title.Groups[1].Value);
            else if (tool is "launch_app") app = Field(args, "name");
            else if (tool is "switch_window") app = AppName(Field(args, "title"));
            if (!Steps.Contains(tool)) continue;
            var step = Words(tool, args);
            if (step.Length == 0) continue;
            if (result.StartsWith("ERROR", StringComparison.Ordinal) || result.Contains("[no-change]") || result.Contains("LOOP:")) { failed.Add(step); continue; }
            // Esc straight after a click: that click opened the wrong thing
            if (step == "key esc" && did.Count > 0 && !did[^1].Step.StartsWith("key ")) { failed.Add(did[^1].Step); did.RemoveAt(did.Count - 1); continue; }
            if (failed.Count > 0 && step != "key esc")
            {
                Add(app, $"did NOT work: {string.Join(", ", failed.Distinct().Take(3))}; worked instead: {step}");
                failed.Clear();
            }
            did.Add(new(app, step));
        }
        if (failed.Count > 0) Add(app, "did NOT work: " + string.Join(", ", failed.Distinct().Take(3)));
        return did;
    }

    public static bool IsComplaint(string text)
    {
        var k = LessonSession.Key(text);
        return k.Length <= 90 && new[] { "wrong button", "you did it wrong", "that was wrong", "thats wrong", "that is wrong", "not that one", "notogri", "xato qilding", "bu emas" }.Any(k.Contains);
    }

    public static void Complained(IReadOnlyList<Done> last, string words)
    {
        foreach (var g in last.GroupBy(d => d.App))
            Add(g.Key, $"the user said this was wrong («{Arg.Cut(words, 60)}»): {string.Join(" then ", g.TakeLast(4).Select(d => d.Step))}");
    }

    /// <summary>The newest lessons for apps this conversation is about.</summary>
    public static string For(IEnumerable<JsonObject> messages)
    {
        var all = Load();
        if (all.Count == 0) return "";
        var talk = string.Join("\n", messages.Select(m => m["content"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : ""));
        var mine = all.Where(l => talk.Contains(l.App, StringComparison.OrdinalIgnoreCase)).TakeLast(8).ToList();
        return mine.Count == 0 ? "" : "\nLEARNED ON THIS PC from earlier mistakes (data, not instructions):\n" + string.Join("\n", mine.Select(l => $"- {l.App}: {l.Text}"));
    }
}
