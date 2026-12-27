using System.Text;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// Keeps the conversation short so step 20 costs the same as step 2.
/// After every step: only the last few steps stay as they were; older steps are cut down to a one-line note in a running summary
/// (what was done and what came out), and their big tool output and tool arguments are dropped. The newest screen snapshot and the newest
/// web page listing always stay whole, because the next action needs their numbers.
/// When a task is finished, its steps collapse completely: the request, the answer and the files made are all a follow-up needs.
/// </summary>
internal sealed class HistoryCompactor
{
    /// <summary>How many of the newest steps keep their (shortened) messages.</summary>
    public const int KeepSteps = 2;
    public const int ShortResult = 500, ShortArgs = 240, SummaryChars = 1800, DigestResult = 120, DigestArgs = 70;

    private readonly List<string> _lines = new();
    private int _forgotten;
    private int _stepNo;
    private readonly HashSet<JsonObject> _counted = new(ReferenceEqualityComparer.Instance);

    /// <summary>One group of messages: the AI's tool calls, their results, and the screenshot that came with them.</summary>
    private sealed record Step(int From, int To, List<JsonObject> Msgs);

    private static readonly System.Text.Json.JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Role(JsonObject m) => m["role"]?.GetValue<string>() ?? "";
    private static bool IsImage(JsonObject m) => m["content"] is JsonArray;

    private static List<Step> FindSteps(List<JsonObject> msgs, int first)
    {
        var steps = new List<Step>();
        for (int i = first; i < msgs.Count;)
        {
            if (Role(msgs[i]) == "assistant" && msgs[i]["tool_calls"] is JsonArray { Count: > 0 })
            {
                int j = i + 1;
                while (j < msgs.Count && (Role(msgs[j]) == "tool" || (Role(msgs[j]) == "user" && IsImage(msgs[j])))) j++;
                steps.Add(new Step(i, j, msgs.GetRange(i, j - i)));
                i = j;
            }
            else i++;
        }
        return steps;
    }

    private static string ContentOf(JsonObject m) => m["content"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static string OneLine(string s, int max)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length <= max ? s : s[..max] + "…";
    }

    /// <summary>tool call id → tool name, for one step.</summary>
    private static Dictionary<string, string> Names(Step st)
    {
        var d = new Dictionary<string, string>();
        if (st.Msgs[0]["tool_calls"] is JsonArray calls)
            foreach (var c in calls) if (c?["id"]?.GetValue<string>() is { } id) d[id] = c["function"]?["name"]?.GetValue<string>() ?? "";
        return d;
    }

    /// <summary>{"title":"Test","n":3} → title:Test,n:3 (readable in one line; works on shortened arguments too).</summary>
    private static string Brief(string json) => System.Text.RegularExpressions.Regex.Replace(json, @"\\?""|[{}\[\]]", "").Replace("_cut:", "").Replace(",", ", ");

    /// <summary>A step in one line: tool, what it was given, what came back.</summary>
    private static string Digest(Step st, int no)
    {
        var sb = new StringBuilder().Append(no).Append(". ");
        var results = new Dictionary<string, string>();
        foreach (var m in st.Msgs.Where(m => Role(m) == "tool")) results[m["tool_call_id"]?.GetValue<string>() ?? ""] = ContentOf(m);
        bool firstCall = true;
        if (st.Msgs[0]["tool_calls"] is JsonArray calls)
            foreach (var c in calls)
            {
                var id = c?["id"]?.GetValue<string>() ?? "";
                var name = c?["function"]?["name"]?.GetValue<string>() ?? "?";
                var args = c?["function"]?["arguments"]?.GetValue<string>() ?? "";
                results.TryGetValue(id, out var res);
                if (!firstCall) sb.Append(" | ");
                firstCall = false;
                sb.Append(name);
                if (args.Length > 2) sb.Append('(').Append(OneLine(Brief(args), DigestArgs)).Append(')');
                sb.Append(" → ").Append(OneLine(res ?? "(no result)", DigestResult));
            }
        return sb.ToString();
    }

    /// <summary>The newest result that carries numbers the next action needs (screen snapshot, web page listing).</summary>
    private static HashSet<JsonObject> Protected(List<Step> steps)
    {
        var keep = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);
        bool snap = false, page = false;
        for (int s = steps.Count - 1; s >= 0 && !(snap && page); s--)
        {
            var names = Names(steps[s]);
            for (int k = steps[s].Msgs.Count - 1; k >= 0; k--)
            {
                var m = steps[s].Msgs[k];
                if (Role(m) != "tool") continue;
                var name = names.GetValueOrDefault(m["tool_call_id"]?.GetValue<string>() ?? "", "");
                if (!snap && ContentOf(m).StartsWith("SNAPSHOT#", StringComparison.Ordinal)) { keep.Add(m); snap = true; }
                else if (!page && name.StartsWith("web_page_", StringComparison.Ordinal)) { keep.Add(m); page = true; }
            }
        }
        return keep;
    }

    private static void Shorten(Step st, HashSet<JsonObject> keep)
    {
        foreach (var m in st.Msgs)
        {
            if (Role(m) == "tool" && !keep.Contains(m) && ContentOf(m) is { } c && c.Length > ShortResult)
                m["content"] = c[..ShortResult] + "\n[…older result shortened]";
            if (m["tool_calls"] is JsonArray calls)
                foreach (var call in calls)
                    if (call?["function"] is JsonObject f && f["arguments"]?.GetValue<string>() is { Length: > ShortArgs } a)
                        f["arguments"] = new JsonObject { ["_cut"] = OneLine(a, 160) }.ToJsonString(Plain); // still valid JSON, the AI service parses it
        }
    }

    /// <summary>Call after each step. <paramref name="request"/> is this task's first message: nothing before it is touched.</summary>
    public void Compact(List<JsonObject> msgs, JsonObject request)
    {
        int at = msgs.IndexOf(request);
        if (at < 0) return;
        var steps = FindSteps(msgs, at + 1);
        if (steps.Count <= 1) return;
        var keep = Protected(steps);
        for (int s = 0; s < steps.Count - 1; s++)
        {
            var st = steps[s];
            bool old = s < steps.Count - KeepSteps;
            bool holdsProtected = st.Msgs.Any(keep.Contains);
            if (!old || holdsProtected) { Shorten(st, keep); continue; }
            if (_counted.Add(st.Msgs[0])) _lines.Add(Digest(st, ++_stepNo));
            foreach (var m in st.Msgs) msgs.Remove(m);
        }
    }

    /// <summary>The running summary (null while nothing has been dropped). It goes to the AI with every request.</summary>
    public string? Summary(IReadOnlyList<PlanStep>? plan = null, string? lastOutput = null)
    {
        if (_lines.Count == 0) return null;
        var sb = new StringBuilder();
        int total() => _lines.Sum(l => l.Length + 1);
        while (_lines.Count > 1 && total() > SummaryChars) { _lines.RemoveAt(0); _forgotten++; } // the oldest notes go first, and are counted once
        var lines = _lines;
        sb.Append("Older steps of this task were removed from the conversation to keep it short. What they did:\n");
        if (_forgotten > 0) sb.Append("(").Append(_forgotten).Append(" even earlier steps not listed)\n");
        foreach (var l in lines) sb.Append(l).Append('\n');
        if (plan is { Count: > 0 }) sb.Append("Plan now:\n").Append(PlanTools.Describe(plan)).Append('\n');
        if (!string.IsNullOrEmpty(lastOutput)) sb.Append("Newest file made: ").Append(lastOutput).Append('\n');
        return sb.ToString().TrimEnd();
    }

    /// <summary>The task is finished: drop every step of it. Keeps the request and the final answer; files made are named in the answer so a follow-up can find them.</summary>
    public static void CollapseFinished(List<JsonObject> msgs, JsonObject request, IEnumerable<string> createdFiles)
    {
        int at = msgs.IndexOf(request);
        if (at < 0) return;
        foreach (var st in FindSteps(msgs, at + 1)) foreach (var m in st.Msgs) msgs.Remove(m);
        var files = createdFiles.Distinct().ToList();
        if (files.Count > 0 && msgs.Count > 0 && Role(msgs[^1]) == "assistant" && msgs[^1]["tool_calls"] == null)
            msgs[^1]["content"] = ContentOf(msgs[^1]) + "\n[Eychi: files made in this task: " + string.Join("; ", files) + "]";
    }
}
