using System.Text.Json;
namespace Eychi.Services;

public sealed record RecordedStep(string Tool, string ArgsJson, string ExpectedWindow, string? ExpectedControl = null);
public sealed record SavedRecordingSkill(string Name, IReadOnlyList<RecordedStep> Steps, string CreatedAt);
public sealed record ReplayResult(bool Completed, int StepsRun, int? StoppedAtStep, string Message);

/// <summary>
/// Saves a demonstrated sequence as a named skill with approval preview, and replays it safely (Part 22).
/// If the current window or expected control differs from the recording on any step, replay STOPS immediately and asks the user.
/// </summary>
public static class RecordedSkills
{
    private static readonly HashSet<string> BlockedTools = new(StringComparer.OrdinalIgnoreCase) { "run_powershell", "batch", "need_tools" };
    private static string FilePath => Path.Combine(Paths.DataFolder, "recorded-skills.json");

    public static List<SavedRecordingSkill> LoadAll()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<SavedRecordingSkill>>(File.ReadAllText(FilePath)) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static SavedRecordingSkill? Find(string name) =>
        LoadAll().FirstOrDefault(s => s.Name.Equals((name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    public static string FormatSteps(SavedRecordingSkill skill) =>
        string.Join('\n', skill.Steps.Select((s, i) =>
            $"{i + 1}. {s.Tool} {Arg.Cut(s.ArgsJson, 120)}  [window: «{Arg.Cut(s.ExpectedWindow, 40)}»{(string.IsNullOrWhiteSpace(s.ExpectedControl) ? "" : $", control: «{Arg.Cut(s.ExpectedControl, 40)}»")}]"));

    public static async Task SaveAsync(SavedRecordingSkill skill, ToolContext ctx)
    {
        var name = (skill.Name ?? "").Trim();
        if (name.Length is 0 or > 80) throw new ToolException("Skill name must be 1–80 characters.");
        if (skill.Steps.Count is 0 or > 30) throw new ToolException("Recorded skill must have 1–30 steps.");

        foreach (var (s, i) in skill.Steps.Select((s, i) => (s, i)))
        {
            if (BlockedTools.Contains(s.Tool))
                throw new ToolException($"Step {i + 1}: '{s.Tool}' cannot be stored in a recorded skill.");
            if (string.IsNullOrWhiteSpace(s.ExpectedWindow))
                throw new ToolException($"Step {i + 1}: missing ExpectedWindow for replay verification.");
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(s.ArgsJson) ? "{}" : s.ArgsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && (doc.RootElement.TryGetProperty("ref", out _) || doc.RootElement.TryGetProperty("id", out _)))
                throw new ToolException($"Step {i + 1}: recorded skills must not use temporary 'ref' or 'id' selectors.");
        }

        await ctx.Ask(new ApprovalRequest(
            "Yozib olingan ko‘nikmani saqlash",
            $"«{name}» ({skill.Steps.Count} qadam)",
            FormatSteps(skill),
            Danger: true));

        var all = LoadAll();
        all.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        all.Add(skill with { Name = name });
        AppSettings.WriteAtomic(FilePath, JsonSerializer.Serialize(all));
        ctx.Log?.Write("recorded-skill-save", $"{name} ({skill.Steps.Count} steps)");
    }

    public static async Task<ReplayResult> ReplayAsync(
        SavedRecordingSkill skill,
        ToolRegistry tools,
        ToolContext ctx,
        Func<CancellationToken, Task<(string WindowTitle, string SnapshotText)>> inspectScreen)
    {
        await ctx.Ask(new ApprovalRequest(
            "Yozib olingan ko‘nikmani takrorlash",
            $"«{skill.Name}» ({skill.Steps.Count} qadam). Ekran farq qilsa, darhol to‘xtaydi.",
            FormatSteps(skill),
            Danger: true));

        int run = 0;
        for (int i = 0; i < skill.Steps.Count; i++)
        {
            ctx.Ct.ThrowIfCancellationRequested();
            var step = skill.Steps[i];
            var (winTitle, snap) = await inspectScreen(ctx.Ct);
            if (!winTitle.Contains(step.ExpectedWindow, StringComparison.OrdinalIgnoreCase))
            {
                return new ReplayResult(false, run, i + 1,
                    $"Screen differs at step {i + 1}: expected window «{step.ExpectedWindow}» but saw «{Arg.Cut(winTitle, 60)}». Stopped — please confirm how to proceed?");
            }
            if (!string.IsNullOrWhiteSpace(step.ExpectedControl) && !snap.Contains(step.ExpectedControl, StringComparison.OrdinalIgnoreCase))
            {
                return new ReplayResult(false, run, i + 1,
                    $"Screen differs at step {i + 1}: expected control «{step.ExpectedControl}» is missing. Stopped — please confirm how to proceed?");
            }
            var tool = tools.Find(step.Tool);
            if (tool == null || BlockedTools.Contains(step.Tool))
                return new ReplayResult(false, run, i + 1, $"Step {i + 1}: tool '{step.Tool}' is not available. Stopped.");

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(step.ArgsJson) ? "{}" : step.ArgsJson);
            var res = await ToolRunner.Run(tool, doc.RootElement.Clone(), ctx);
            run++;
            if (res.StartsWith("DENIED", StringComparison.Ordinal) || res.StartsWith("ERROR", StringComparison.Ordinal) || res.Contains("[no-change]", StringComparison.Ordinal))
            {
                return new ReplayResult(false, run, i + 1, $"Stopped at step {i + 1} ({step.Tool}): {Arg.Cut(res, 160)}");
            }
        }
        return new ReplayResult(true, run, null, $"OK. Completed all {run} step(s) of «{skill.Name}».");
    }
}
