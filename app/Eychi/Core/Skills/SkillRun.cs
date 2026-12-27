using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// What a skill works with. Skills never call Windows themselves: they call the existing TOOLS, so every safety question,
/// hands-off pause, dry run and log line stays in one place, and skills can be tested with fake tools on any OS.
/// </summary>
public sealed class SkillRun(ToolRegistry tools, ToolContext ctx, IReadOnlyDictionary<string, string> args)
{
    public ToolContext Context => ctx;

    /// <summary>True once a tool that changes something has run: after that, the AI must not blindly start over.</summary>
    public bool Touched { get; private set; }

    /// <summary>Set when the user refused a permission: stop, do not try another way.</summary>
    public bool Denied { get; private set; }

    /// <summary>The person took the mouse or keyboard: stop at once.</summary>
    public bool Stopped { get; private set; }

    public Func<int, CancellationToken, Task> Delay { get; init; } = Task.Delay; // tests replace it

    /// <summary>The same PC with other arguments. A refusal or a change made through it is not copied back, so use it as the skill's last step.</summary>
    public SkillRun With(IReadOnlyDictionary<string, string> other) => new(tools, ctx, other) { Delay = Delay };

    public string Arg(string name) => args.TryGetValue(name, out var v) ? v : "";

    public sealed record ToolAnswer(bool Ok, string Text);

    private static readonly HashSet<string> Harmless = new(StringComparer.Ordinal) { "list_windows", "switch_window", "wait_for_window", "read_window_text", "screen_snapshot", "screen_text", "read_screen", "look_screen", "wait_for", "wait", "find_files", "list_folder", "office_read", "scroll_view", "highlight_control" };

    public async Task<ToolAnswer> Call(string tool, object arguments)
    {
        ctx.Ct.ThrowIfCancellationRequested();
        if (Denied) return new(false, "DENIED");
        if (Stopped) return new(false, "ERROR: STOPPED");
        if (tools.Find(tool) is not { } def) return new(false, "ERROR: missing tool " + tool);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(arguments));
        // What a skill reads is checked by code and never shown to the AI, so it must not mark the conversation as holding outside text.
        bool outside = ctx.ReadOutsideText;
        var text = await ToolRunner.Run(def, doc.RootElement.Clone(), ctx);
        ctx.ReadOutsideText = outside;
        ctx.Actions++;
        if (text.Contains("STOPPED: the user took", StringComparison.Ordinal)) Stopped = true;
        if (text.StartsWith("DENIED", StringComparison.Ordinal)) { Denied = true; return new(false, text); }
        bool ok = !text.StartsWith("ERROR", StringComparison.Ordinal) && !text.StartsWith("DRY RUN", StringComparison.Ordinal);
        // screen_text reads, except when it is asked to click
        bool clicked = tool == "screen_text" && doc.RootElement.TryGetProperty("click", out _);
        if (ok && (clicked || !Harmless.Contains(tool))) Touched = true;
        return new(ok, text);
    }

    /// <summary>Looks again and again until <paramref name="good"/> is true. This is the proof that something happened.</summary>
    public async Task<bool> Until(Func<Task<bool>> good, int timeoutMs = 4000, int stepMs = 150)
    {
        for (int waited = 0; ; waited += stepMs)
        {
            if (await good()) return true;
            if (waited >= timeoutMs || Denied || Stopped) return false;
            await Delay(stepMs, ctx.Ct);
        }
    }

    /// <summary>Titles of the open windows.</summary>
    public async Task<IReadOnlyList<string>> Windows()
    {
        var r = await Call("list_windows", new { });
        if (!r.Ok) return [];
        return r.Text.Split('\n')
            .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\d+\. (.*)$"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value.Trim()).ToList();
    }

    public SkillResult Verified(Say s) => new(SkillStatus.Verified, s);
    public SkillResult Unverified(Say s) => new(SkillStatus.Unverified, s);

    /// <summary>Failed, or NotStarted when nothing was changed yet (then the AI may try).</summary>
    public SkillResult Fail(Say s) => Stopped
        ? new(SkillStatus.Failed, new Say("You took the mouse, so I stopped.", "Sichqonchani oldingiz, to‘xtadim.", "Вы взяли мышь, я остановился."))
        : new(Touched || Denied ? SkillStatus.Failed : SkillStatus.NotStarted,
        Denied ? new Say("You did not allow it.", "Ruxsat berilmadi.", "Вы не разрешили.") : s);
}
