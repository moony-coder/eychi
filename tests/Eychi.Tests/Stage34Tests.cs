using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

/// <summary>Stage 34, steps 4-5: reads that run together, where the time of a task goes, live words in the pill.</summary>
public static class Stage34Tests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Fake(Func<int, (int code, string body)> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Bodies.Add(await req.Content!.ReadAsStringAsync(ct));
            var (code, body) = script(Bodies.Count);
            return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
    static string Calls(params (string id, string tool)[] c) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(c.Select(x => (JsonNode)new JsonObject { ["id"] = x.id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = x.tool, ["arguments"] = "{}" } }).ToArray()) } }) }.ToJsonString();
    static string Text(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    /// <summary>A registry whose tools only wait, and remember how many ran at the same moment.</summary>
    sealed class Probe
    {
        public int Running, Max;
        public readonly List<string> Order = new();
        public ToolRegistry Registry()
        {
            var r = new ToolRegistry();
            foreach (var name in new[] { "read_file", "list_folder", "web_search", "mouse_click" })
                r.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name, async (a, ctx) =>
                {
                    int now = Interlocked.Increment(ref Running);
                    lock (Order) { Max = Math.Max(Max, now); Order.Add(name); }
                    await Task.Delay(150, ctx.Ct);
                    Interlocked.Decrement(ref Running);
                    return "OK " + name;
                }));
            return r;
        }
    }

    static async Task<List<TaskProgress>> Run(AgentEngine e, string text) { var l = new List<TaskProgress>(); await foreach (var p in e.RunAsync(text, default)) l.Add(p); return l; }

    public static async Task Run()
    {
        // ---------- 4a. which calls may run together
        static string Show(List<(int Start, int Count)> r) => string.Join(",", r.Select(x => $"{x.Start}+{x.Count}"));
        Check(Show(ParallelTools.Runs(["read_file", "read_file", "mouse_click", "list_folder"], true)) == "0+2", "parallel: two reads in front run together, the lone read after a click does not");
        Check(Show(ParallelTools.Runs(["read_file", "mouse_click", "read_file"], true)) == "", "parallel: single reads separated by an action stay one by one");
        Check(Show(ParallelTools.Runs(["act", "read_file", "web_search", "fetch_url", "create_document", "find_files", "list_folder"], true)) == "1+3,5+2", "parallel: every run of two or more reads is found");
        Check(Show(ParallelTools.Runs(["read_file", "read_file"], false)) == "", "parallel: not allowed (careful mode) = nothing runs together");
        Check(Show(ParallelTools.Runs(["read_file", "", "read_file"], true)) == "", "parallel: a call that must not start early (unknown tool, broken arguments) breaks the run");
        Check(!ParallelTools.IsReadOnly("act") && !ParallelTools.IsReadOnly("paste_text") && !ParallelTools.IsReadOnly("create_document") && !ParallelTools.IsReadOnly("file_operation") && !ParallelTools.IsReadOnly("run_powershell") && !ParallelTools.IsReadOnly("clipboard_get") && !ParallelTools.IsReadOnly("screen_snapshot"),
            "parallel: nothing that touches the screen, clipboard, files or shell is ever on the list");

        // ---------- 4b. the engine really overlaps them, keeps the order of the results, and falls back to one by one
        {
            var pr = new Probe();
            var fake = new Fake(n => n == 1 ? (200, Calls(("c1", "read_file"), ("c2", "list_folder"), ("c3", "web_search"))) : (200, Text("Tayyor")));
            var e = new AgentEngine(pr.Registry(), new Gate(), true, fake);
            Autonomy.Level = Autonomy.Auto;
            var prog = await Run(e, "hisobot fayllarini solishtir");
            Check(prog.Last().Kind == ProgressKind.Done, "engine: the task with three reads completes");
            Check(pr.Max == 3, "engine: three reads in one turn were running at the same moment");
            var msgs = JsonNode.Parse(fake.Bodies[1])!["messages"]!.AsArray();
            var toolIds = msgs.Where(m => m!["role"]!.GetValue<string>() == "tool").Select(m => m!["tool_call_id"]!.GetValue<string>()).ToList();
            Check(string.Join(",", toolIds) == "c1,c2,c3", "engine: the results go back to the AI in the order it asked, not the order they finished");
            Check(prog.Any(p => p.Detail == "3 ta amal bir vaqtda"), "engine: the pill is told \"3 ta amal bir vaqtda\"");
            Check(e.LastTiming.StartsWith("timing steps 2 | model ", StringComparison.Ordinal) && e.LastTiming.Contains("| parallel runs 1", StringComparison.Ordinal), "engine: the timing line has both AI turns and the parallel run: " + e.LastTiming);
        }
        {
            var pr = new Probe();
            var fake = new Fake(n => n == 1 ? (200, Calls(("c1", "read_file"), ("c2", "list_folder"))) : (200, Text("Tayyor")));
            var e = new AgentEngine(pr.Registry(), new Gate(), true, fake);
            Autonomy.Level = Autonomy.Careful;
            try { await Run(e, "hisobot fayllarini solishtir"); } finally { Autonomy.Level = Autonomy.Auto; }
            Check(pr.Max == 1, "engine: in careful mode (every read may ask) they run one by one");
            Check(!e.LastTiming.Contains("parallel", StringComparison.Ordinal), "engine: ... and the timing line says no parallel run");
        }
        {
            var pr = new Probe();
            var fake = new Fake(n => n == 1 ? (200, Calls(("c1", "read_file"), ("c2", "mouse_click"), ("c3", "list_folder"))) : (200, Text("Tayyor")));
            var e = new AgentEngine(pr.Registry(), new Gate(), true, fake);
            Autonomy.Level = Autonomy.Auto;
            await Run(e, "hisobot fayllarini solishtir");
            Check(pr.Max == 1 && string.Join(",", pr.Order) == "read_file,mouse_click,list_folder", "engine: reads on both sides of a mouse action stay in order, one by one");
        }

        // ---------- 4c. the timing line
        {
            long t = 0; var st = new StepTimer { Clock = () => t };
            Check(st.Summary() == "", "timer: nothing before the first AI turn");
            st.ModelStart(); t = 1900; st.ModelEnd();
            st.ToolsStart(); t = 2300; st.ToolsEnd(1);
            st.ModelStart(); t = 3500; st.ModelEnd();
            Check(st.Summary() == "timing steps 2 | model 1.9 1.2 = 3.1s | tools 0.4 = 0.4s | parallel runs 1", "timer: one line, seconds with one decimal: " + st.Summary());
            Check(st.ModelMs == 3100 && st.ToolsMs == 400 && st.Steps == 2, "timer: totals");
        }

        // ---------- 4d. the system prompt keeps its static part first, so the AI service can reuse its cached prefix
        {
            var c1 = new AgentEngine(new ToolRegistry(), new Gate(), true, new Fake(_ => (200, Text("x"))));
            var ctx = (JsonObject)typeof(AgentEngine).GetMethod("Context", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(c1, null)!;
            var date = ctx["date"]!.GetValue<string>();
            Check(!date.Contains(':'), "prompt: the date has no clock time, so it does not change between steps (cache-friendly): " + date);
        }

        // ---------- 5. the pill's live text
        Check(PillText.Tail(null) == "" && PillText.Tail("   ") == "", "pill: nothing in, nothing out");
        Check(PillText.Tail("Chrome'ni och") == "Chrome'ni och", "pill: a short command is shown whole");
        Check(PillText.Tail("a   b\n c") == "a b c", "pill: spaces and line breaks are tidied");
        Check(PillText.Tail("Chrome'ni ochib YouTube'dan Ronaldo haqidagi eng yangi videoni qidirib top va ijro et") == "…eng yangi videoni qidirib top va ijro et", "pill: a long command shows its newest words, from a whole word, with …");
        Check(PillText.Tail("bir ikki uch to‘rt besh olti yetti sakkiz to‘qqiz o‘n o‘n bir o‘n ikki") == "…yetti sakkiz to‘qqiz o‘n o‘n bir o‘n ikki", "pill: Uzbek apostrophes (o‘, g‘) survive the cut");
        {
            var long1 = new string('a', 60); var r = PillText.Tail(long1);
            Check(r.Length == PillText.LiveMax && r[0] == '…' && r.EndsWith("aaaa", StringComparison.Ordinal), "pill: one very long word is cut to the maximum, not dropped");
            Check(PillText.Tail(new string('x', 200) + " oxiri", 20).EndsWith(" oxiri", StringComparison.Ordinal) && PillText.Tail(new string('x', 200) + " oxiri", 20).Length <= 20, "pill: the last word is always visible and the limit is kept");
        }
        { // the brain hands the pill the words: partial ones while speaking, the final ones at the end
            var b = new VoiceBrain(); var shown = new List<string>(); b.Partial += shown.Add;
            int seq = b.BeginPhrase();
            b.OnPartial(seq, "eychi", 0);
            Check(shown.Count == 0, "pill: just the wake word shows no text");
            b.OnPartial(seq, "eychi ona tili", 300); b.OnPartial(seq, "eychi ona tili uchun test tuz", 300);
            Check(string.Join("|", shown) == "ona tili|ona tili uchun test tuz", "pill: only the words AFTER the wake word are shown, growing");
            b.OnFinal(seq, "eychi ona tili uchun test tuzib ber");
            Check(shown.Last() == "ona tili uchun test tuzib ber", "pill: the final words are shown too, before the task starts");
        }
        { // talk that is not for Eychi never reaches the pill
            var b = new VoiceBrain(); var shown = new List<string>(); b.Partial += shown.Add;
            int seq = b.BeginPhrase(); b.OnPartial(seq, "bugun havo yaxshi", 300); b.OnFinal(seq, "bugun havo yaxshi ekan");
            Check(shown.Count == 0, "pill: ordinary conversation is never displayed (privacy)");
        }
    }
}
