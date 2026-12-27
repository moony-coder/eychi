using System.Text.Json;
namespace Eychi.Services;

/// <summary>One step of the task plan the AI wrote for itself.</summary>
public sealed class PlanStep(string text) { public string Text { get; } = text; public bool Done { get; set; } public string Note { get; set; } = ""; }

/// <summary>
/// A task checklist the AI keeps itself, and the engine enforces. Small models like to say "done" after the first half of a multi-step job
/// (copied the answer, never pasted it). With a plan, "done" is refused while a step is still open (see AgentEngine).
/// </summary>
public static class PlanTools
{
    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("plan",
            "For a task with several parts (copy from one place and paste into another, make a file then send it, …): write the steps here FIRST, 2-8 short steps, the last one being the check that the final result really exists. Optional goals are checked by the app before 'done' is accepted. Replaces an earlier plan.",
            Arg.Schema("""{"type":"object","properties":{"steps":{"type":"array","items":{"type":"string"}},"goals":{"type":"array","description":"Optional machine-checked proof of success","items":{"type":"object","properties":{"kind":{"type":"string","enum":["file_exists","file_contains","tool_succeeded","text_in_trace"]},"target":{"type":"string","description":"file path or tool name"},"contains":{"type":"string","description":"required text inside the file or observed tool result"}},"required":["kind","target"]}}},"required":["steps"]}"""),
            a => "Reja tuzilmoqda",
            (a, ctx) =>
            {
                var steps = a.Strings("steps", 8).Select(s => s.Trim()).Where(s => s.Length > 0).Select(s => Arg.Cut(s, 160)).ToList();
                if (steps.Count < 2) throw new ToolException("Give 2-8 steps. A one-step task needs no plan.");
                ctx.Plan.Clear();
                ctx.Goals.Clear();
                foreach (var s in steps) ctx.Plan.Add(new PlanStep(s));
                foreach (var g in a.Items("goals", 6))
                {
                    if (g.ValueKind != JsonValueKind.Object) continue;
                    var kind = g.Str("kind", true, 30).Trim();
                    var target = g.Str("target", true, 500).Trim();
                    var contains = g.Str("contains", false, 300).Trim();
                    ctx.Goals.Add(new TaskGoal(kind, target, contains.Length > 0 ? contains : null));
                }
                ctx.Log?.Write("plan", string.Join(" | ", steps));
                var goalNote = ctx.Goals.Count > 0 ? $"\nGoals to verify before done: {ctx.Goals.Count}." : "";
                return Task.FromResult("OK. Plan saved:\n" + Describe(ctx.Plan) + goalNote + "\nDo step 1 now. Call plan_done(step) only after you SAW that the step really happened.");
            }));

        r.Add(new ToolDef("plan_done",
            "Mark a plan step as finished (only after you saw it happen: a file exists, the text is on screen, the clipboard holds it). Use note 'skipped: reason' for a step that cannot be done.",
            Arg.Schema("""{"type":"object","properties":{"step":{"type":"integer"},"note":{"type":"string"}},"required":["step"]}"""),
            a => "Qadam bajarildi",
            (a, ctx) =>
            {
                if (ctx.Plan.Count == 0) throw new ToolException("There is no plan. Call plan first.");
                int n = a.Int("step", 0, 0, 99);
                if (n < 1 || n > ctx.Plan.Count) throw new ToolException($"Step must be 1-{ctx.Plan.Count}.");
                ctx.Plan[n - 1].Done = true; ctx.Plan[n - 1].Note = a.Str("note", false, 200);
                ctx.Log?.Write("step", $"{n}/{ctx.Plan.Count} {ctx.Plan[n - 1].Text}");
                var open = ctx.OpenSteps();
                return Task.FromResult(open.Count == 0 ? "OK. Every step is done. Give the final answer now (short, plain)."
                                                       : "OK. Still open:\n" + string.Join("\n", open.Select(s => $"{ctx.Plan.IndexOf(s) + 1}. {s.Text}")));
            }));
    }

    public static string Describe(IReadOnlyList<PlanStep> plan) =>
        string.Join("\n", plan.Select((s, i) => $"{i + 1}. [{(s.Done ? "x" : " ")}] {s.Text}{(s.Note.Length > 0 ? " (" + s.Note + ")" : "")}"));

    public static List<PlanStep> OpenSteps(this ToolContext ctx) => ctx.Plan.Where(s => !s.Done).ToList();

    private static readonly string[] Connectors = ["keyin", "so‘ng", "song", "then", "after", "olib", " va uni", " va ", " and ", "ichiga", "solgin", "paste", "copy", "nusxa", "yubor"];

    /// <summary>A request that probably has several parts. Used only to ask a plan-less AI once to double-check before it says done.</summary>
    public static bool LooksMultiStep(string request)
    {
        var t = " " + request.ToLowerInvariant().Replace('’', '‘').Replace('ʻ', '‘') + " ";
        return Connectors.Count(t.Contains) >= 2;
    }
}
