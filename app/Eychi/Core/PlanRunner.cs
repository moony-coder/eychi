using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// run_plan: the model writes the whole job once and this computer runs it. Steps wait for the steps they depend on, independent reads run together,
/// each result is checked, a failure blocks only what depends on it, and a corrected plan does not repeat what already succeeded.
/// </summary>
public static class PlanRunner
{
    private sealed record Step(string Id, ToolDef Tool, string Args, string[] After, string Expect);

    public static void Register(ToolRegistry r) => r.Add(new ToolDef("run_plan",
        "Run a whole multi-step job in one turn, with any of your tools. Each step: id, tool, args (that tool's arguments as a JSON string), after (ids it needs first), " +
        "expect (text its result must contain). Use only when all arguments are known now; if a step needs content you have not read yet, end the plan before it.",
        Arg.Schema("""{"type":"object","properties":{"steps":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string"},"tool":{"type":"string"},"args":{"type":"string"},"after":{"type":"array","items":{"type":"string"}},"expect":{"type":"string"}},"required":["id","tool","args"]}}},"required":["steps"]}"""),
        a => "Reja bajarilmoqda",
        (a, ctx) => Run(r, a, ctx)));

    private static async Task<string> Run(ToolRegistry r, JsonElement a, ToolContext ctx)
    {
        // the whole plan is checked before anything runs
        var steps = new List<Step>();
        foreach (var s in a.Items("steps", 20))
        {
            var id = s.Str("id", false, 30); if (id.Length == 0) id = "step-" + Guid.NewGuid().ToString("N")[..6]; var name = s.Str("tool", true, 40);
            if (name is "run_plan" or "need_tools") throw new ToolException($"'{name}' cannot be a step.");
            var tool = r.Find(name) ?? throw new ToolException($"Unknown tool '{name}'.");
            var args = s.Str("args", true);
            try { using var doc = JsonDocument.Parse(args); args = doc.RootElement.GetRawText(); } catch (JsonException) { throw new ToolException($"Step {id}: args is not valid JSON."); }
            var after = s.Strings("after", 20);
            if (steps.Any(x => x.Id == id) || after.Any(d => steps.All(x => x.Id != d))) throw new ToolException($"Step {id}: ids must be unique and 'after' may only name earlier steps.");
            steps.Add(new(id, tool, args, after, s.Str("expect", false, 200)));
        }
        if (steps.Count == 0) throw new ToolException("The plan is empty.");

        static string StepKey(Step s)
        {
            using var doc = JsonDocument.Parse(s.Args);
            return s.Tool.Name + "\0" + JsonSerializer.Serialize(doc.RootElement);
        }

        var before = ctx.Completed.ToHashSet();
        var ok = new HashSet<string>(); var lines = new List<string>(); bool failed = false;
        var left = steps.ToList();
        while (left.Count > 0)
        {
            ctx.Ct.ThrowIfCancellationRequested();
            if (ctx.Redirected?.Invoke() == true) { lines.Add("Paused: the user added new instructions."); break; }
            var ready = left.Where(s => s.After.All(ok.Contains)).ToList();
            if (ready.Count == 0) break; // the rest depend on a failed step
            // Run all ready independent read-only steps together in one wave (dependencies are already gated by After/ok).
            var wave = Autonomy.Level != Autonomy.Careful ? ready.Where(s => ParallelTools.IsReadOnly(s.Tool.Name)).ToList() : [];
            if (wave.Count == 0) wave = [ready[0]];
            var results = await Task.WhenAll(wave.Select(async s =>
            {
                if (before.Contains(StepKey(s)) && !ParallelTools.IsReadOnly(s.Tool.Name)) return "OK. Already done earlier, not repeated.";
                using var d = JsonDocument.Parse(s.Args);
                ctx.Notes.Enqueue($"{s.Id}: {s.Tool.Name}");
                return await ToolRunner.Run(s.Tool, d.RootElement.Clone(), ctx);
            }));
            for (int i = 0; i < wave.Count; i++)
            {
                var s = wave[i]; var result = results[i];
                left.Remove(s);
                bool good = !result.StartsWith("ERROR") && !result.StartsWith("DENIED") && !result.Contains("[no-change]")
                            && (result.StartsWith("OK. Already done") || result.Contains(s.Expect, StringComparison.OrdinalIgnoreCase));
                if (good) { ok.Add(s.Id); ctx.Completed.Add(StepKey(s)); } else failed = true;
                // untrusted text is wrapped in markers: results are passed on whole, the engine limits the total
                lines.Add($"{s.Id} {(good ? "done" : "FAILED")}: {result}");
            }
        }
        if (left.Count > 0) lines.Add("Not run: " + string.Join(", ", left.Select(s => s.Id)));
        var head = !failed && left.Count == 0 ? "OK. Plan finished and checked." : "ERROR: the plan is incomplete. Change the failed step and send only what is left.";
        return head + "\n" + string.Join("\n", lines);
    }
}
