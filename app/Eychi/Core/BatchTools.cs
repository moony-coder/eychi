using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// batch: several screen actions in ONE AI turn. Every AI turn costs 3-15 s and one request of a small free quota, and most screen jobs are
/// "click the field, paste the text, press Enter" - three actions the AI already knows before it starts. A batch runs them in order and answers once.
///
/// Safety is unchanged: each step runs through the ordinary tool (so its own approval prompts, risky-button checks and logging all still happen),
/// and the batch stops by itself at the first ERROR, DENIED, [no-change], or when the window changed under a step that would click a control by name.
/// Only plain "do something in an app" tools are allowed: no shell, no file changes, no Office writers, no screenshots, no nested batch.
/// </summary>
public static class BatchTools
{
    public const int MaxSteps = 12;
    private const int StepChars = 700, LastStepChars = 6000;

    /// <summary>Tools that may appear in a batch. Everything else is refused before the first step runs.</summary>
    internal static readonly string[] Allowed =
    [
        "act", "paste_text", "type_text", "press_keys", "click_control",
        "wait_for", "wait", "wait_for_window", "switch_window", "close_tab", "launch_app", "open_item",
        "clipboard_set", "clipboard_get", "read_window_text", "read_screen",
        "web_page_click", "web_page_type", "web_page_key", "web_page_wait"
    ];

    // One flat step object (tool + the arguments of the allowed tools). A nested free-form "args" object is rejected by Gemini's schema checker
    // ("properties should be non-empty for OBJECT"), and flat steps are also easier for small models to write. Property names match the real tools.
    private static readonly string Schema = """
    {"type":"object","properties":{"actions":{"type":"array","description":"2-__MAX__ steps, run in order","items":{"type":"object","properties":{
      "tool":{"type":"string","enum":[__TOOLS__]},
      "ref":{"type":"string"},"name":{"type":"string"},"role":{"type":"string"},
      "action":{"type":"string","enum":["click","double_click","right_click","hover","focus","type","toggle","select","expand"]},
      "text":{"type":"string"},"replace":{"type":"boolean"},"submit":{"type":"boolean"},
      "keys":{"type":"string"},"field":{"type":"string"},"index":{"type":"integer"},
      "title":{"type":"string"},"target":{"type":"string"},"seconds":{"type":"integer"},"gone":{"type":"boolean"},"enabled":{"type":"boolean"},
      "expect":{"type":"string"},"expect_gone":{"type":"string"},
      "tail":{"type":"boolean"},"id":{"type":"integer"},"enter":{"type":"boolean"},"max_chars":{"type":"integer"}},
      "required":["tool"]}}},"required":["actions"]}
    """.Replace("__MAX__", MaxSteps.ToString()).Replace("__TOOLS__", string.Join(",", Allowed.Select(t => "\"" + t + "\"")));

    /// <summary>How often an act-by-name step looks again for a control that has not appeared yet (400 ms apart).</summary>
    internal static int AppearTries = 20;

    /// <summary>A step that picks its control by name, not by a ref: it is safe on a new screen, it only has to wait for the control.</summary>
    private static bool ByName(Step s) => s.Tool.Name == "act" && !s.Args.ContainsKey("ref") && s.Args.ContainsKey("name");

    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("batch",
            "Run 2-" + MaxSteps + " screen actions in ONE step, in order, and get one combined answer: much faster than one call per action. " +
            "Use it when you already know the next actions and need no look in between (click field -> paste text -> press Enter; type a search and submit; wait_for a button and click it). " +
            "Each step is {tool, ...that tool's arguments}. Allowed tools: " + string.Join(", ", Allowed) + ". " +
            "act steps with 'name' (no ref) WAIT for that control to appear, so one batch can cover several screens: open the app, then name the buttons you expect. " +
            "Web page steps: fill several fields by id, then click submit. An id step cannot follow a click, key or enter in the same batch. " +
            "It stops at the first ERROR / DENIED / [no-change] and tells you which step stopped and which were not run. Use refs from your latest screen_snapshot.",
            Arg.Schema(Schema),
            a => $"{a.Items("actions", 99).Length} ta amal ketma-ket",
            (a, ctx) => RunBatch(r, a, ctx)));
    }

    private sealed record Step(ToolDef Tool, JsonObject Args, string Brief, bool Targets);

    private static async Task<string> RunBatch(ToolRegistry reg, JsonElement a, ToolContext ctx)
    {
        var items = a.Items("actions", MaxSteps);
        if (items.Length == 0) throw new ToolException("'actions' is empty. Give 2-" + MaxSteps + " steps, or call the single tool directly.");

        // Check EVERY step before running the first one: a typo in step 5 must not leave steps 1-4 half done.
        var steps = new List<Step>();
        for (int i = 0; i < items.Length; i++)
        {
            var it = items[i];
            if (it.ValueKind != JsonValueKind.Object) throw new ToolException($"Step {i + 1} must be an object like {{\"tool\":\"press_keys\",\"keys\":\"enter\"}}.");
            var name = it.Str("tool", false, 40).Trim();
            if (name.Length == 0) throw new ToolException($"Step {i + 1} has no 'tool'.");
            // a look as the LAST step is what the AI wants to see anyway: run it instead of refusing the whole batch
            if (Array.IndexOf(Allowed, name) < 0 && !(name == "look_screen" && i == items.Length - 1)) throw new ToolException($"Step {i + 1}: '{name}' cannot be used inside a batch. Allowed: {string.Join(", ", Allowed)}. Call it on its own.");
            var tool = reg.Find(name) ?? throw new ToolException($"Step {i + 1}: tool '{name}' is not available here.");
            var args = JsonNode.Parse(it.GetRawText())!.AsObject();
            args.Remove("tool");
            // A screenshot after every step would be thrown away: only the last step may bring one back.
            if (i < items.Length - 1 && (name is "wait_for_window" or "switch_window") && !args.ContainsKey("look")) args["look"] = false;
            steps.Add(new Step(tool, args, Brief(name, args), TargetsControl(name, args)));
        }

        var lines = new List<string>();
        string? stop = null; int ran = 0;
        bool pageMayHaveChanged = false; // after a click, key or Enter the page's ids may point elsewhere
        for (int i = 0; i < steps.Count; i++)
        {
            ctx.Ct.ThrowIfCancellationRequested();
            var s = steps[i];
            if (ctx.Redirected?.Invoke() == true) { stop = "The user added new instructions, so the batch paused."; break; }
            bool web = s.Tool.Name.StartsWith("web_page_", StringComparison.Ordinal);
            if (web && pageMayHaveChanged && s.Args.ContainsKey("id")) { stop = $"The page may have changed before step {i + 1}: call web_page_read, then continue."; break; }
            try { ctx.Notes.Enqueue($"{i + 1}/{steps.Count}: {s.Tool.Label(JsonSerializer.SerializeToElement(s.Args))}"); } catch (ToolException) { }
            var result = await ToolRunner.Run(s.Tool, JsonSerializer.SerializeToElement(s.Args), ctx);
            for (int t = 0; t < AppearTries && ByName(s) && result.StartsWith("ERROR: No control named", StringComparison.Ordinal); t++)
            {
                await Task.Delay(400, ctx.Ct);
                lock (ctx.Trace) if (ctx.Trace.Count > 0) ctx.Trace.RemoveAt(ctx.Trace.Count - 1); // a wait, not a failure
                result = await ToolRunner.Run(s.Tool, JsonSerializer.SerializeToElement(s.Args), ctx);
            }
            ran++;
            if (web) pageMayHaveChanged |= s.Tool.Name != "web_page_type" || s.Args["enter"]?.ToString() == "true";
            bool last = i == steps.Count - 1;
            // Page text is untrusted and wrapped in markers: never cut it in half. Earlier successful web steps just say OK.
            bool failed = result.StartsWith("ERROR", StringComparison.Ordinal) || result.StartsWith("DENIED", StringComparison.Ordinal) || result.Contains("[no-change]", StringComparison.Ordinal);
            var shown = !web ? Arg.Cut(OneLine(result), last ? LastStepChars : StepChars) : last || failed ? result : "OK";
            lines.Add($"{i + 1}. {s.Brief} -> {shown}");

            if (result.StartsWith("DENIED", StringComparison.Ordinal)) { stop = $"DENIED at step {i + 1}: the user refused it. Do not retry or work around it."; break; }
            if (result.StartsWith("ERROR", StringComparison.Ordinal)) { stop = $"ERROR at step {i + 1} ({s.Tool.Name}): it failed."; break; }
            if (result.Contains("[no-change]", StringComparison.Ordinal)) { stop = $"[no-change] at step {i + 1} ({s.Tool.Name}): it changed nothing."; break; }
            // The window title changed: the refs of the next steps may point into a different window. Only matters when the next step picks a control.
            if (!last && result.Contains("Window title now:", StringComparison.Ordinal) && steps[i + 1].Targets && !ByName(steps[i + 1]))
            { stop = $"Window changed after step {i + 1}: the next steps use controls of the old window, so the batch paused. Call screen_snapshot, then continue."; break; }
        }

        ctx.Log?.Write("batch", $"{ran}/{steps.Count} " + string.Join(" > ", steps.Take(ran).Select(s => s.Tool.Name)) + (stop != null ? " | " + Arg.Cut(stop, 80) : ""));

        var sb = new StringBuilder();
        if (stop == null) sb.Append($"OK. Batch finished: all {steps.Count} steps done.");
        else sb.Append($"{(stop.StartsWith("ERROR", StringComparison.Ordinal) ? "ERROR: batch stopped. " : "BATCH STOPPED. ")}{stop} Steps run: {ran} of {steps.Count}; NOT run: {(ran < steps.Count ? string.Join(", ", Enumerable.Range(ran + 1, steps.Count - ran)) : "none")}.");
        sb.Append('\n').Append(string.Join('\n', lines));
        return sb.ToString();
    }

    /// <summary>A short, safe description of a step for the answer and the log: the target, never the text that was typed.</summary>
    internal static string Brief(string tool, JsonObject args)
    {
        foreach (var key in new[] { "ref", "name", "title", "keys", "target", "field" })
            if (args[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0)
                return $"{tool} {Arg.Cut(s.Trim().Replace('\n', ' '), 40)}";
        if (args["text"] is JsonValue t && t.TryGetValue<string>(out var txt)) return $"{tool} ({txt.Length} chars)";
        return tool;
    }

    /// <summary>Does this step find its target by ref/name in the CURRENT window (so a window change makes it unsafe)?</summary>
    internal static bool TargetsControl(string tool, JsonObject args)
    {
        bool Has(string k) => args[k] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0;
        return tool switch
        {
            "act" or "click_control" => true,
            "paste_text" => Has("ref") || Has("name"),
            "type_text" => Has("field"),
            _ => false
        };
    }

    private static string OneLine(string s) => s.Replace("\r", "").Replace('\n', ' ').Trim();
}
