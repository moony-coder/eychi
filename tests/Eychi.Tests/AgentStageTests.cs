using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi.Models;
using Eychi.Services;

// skill catalog, real step list, follow-up references, confirmation before sending
static class AgentStageTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    sealed class Gate(bool yes) : IUserGate
    {
        public List<ApprovalRequest> Asked = new();
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) { Asked.Add(r); return Task.FromResult(yes); }
    }
    sealed class Ai(Func<int, string> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Bodies.Add(await req.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(script(Bodies.Count), Encoding.UTF8, "application/json") };
        }
    }
    static string Reply(JsonObject message) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = message }) }.ToJsonString();
    static string Say(string t) => Reply(new JsonObject { ["content"] = t });
    static string Call(string tool, object args) => Reply(new JsonObject
    {
        ["content"] = null,
        ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = Guid.NewGuid().ToString("N"), ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.Serialize(args) } })
    });
    static ToolDef Tool(string name, string result) => new(name, "test", Arg.Schema("""{"type":"object","properties":{}}"""), _ => name, (_, _) => Task.FromResult(result));
    static async Task Drain(AgentEngine e, string text) { await foreach (var _ in e.RunAsync(text, default)) { } }
    static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();
    static ToolContext Context(IUserGate gate) => new() { Gate = gate, OutputFolder = Path.GetTempPath(), Ct = default };

    sealed class Cdp : ICdp
    {
        public List<string> Calls = new();
        public bool Connected => true;
        public event Action<string, JsonElement>? Event { add { } remove { } }
        public Task<JsonElement> Call(string method, object? args = null, CancellationToken ct = default, int timeoutMs = 15000) { Calls.Add(method); return method == "Runtime.evaluate" ? throw new ToolException("no page in this test") : Task.FromResult(Json("{}")); }
        public void Dispose() { }
    }
    sealed class Host(Cdp cdp) : IBrowserHost
    {
        public Task<IReadOnlyList<PageTarget>> Pages(CancellationToken ct) => Task.FromResult<IReadOnlyList<PageTarget>>([new PageTarget("1", "page", "https://example.com", "ws://x")]);
        public Task<ICdp> Open(PageTarget page, CancellationToken ct) => Task.FromResult<ICdp>(cdp);
    }

    public static async Task Run()
    {
        var old = Autonomy.Level;
        // not in TEMP: on Windows that is inside AppData, which Eychi refuses to read
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "eychi-refs-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Autonomy.Level = Autonomy.Auto;

            // ── catalog: every tool is classified, and the security lists did not change
            string[] windows = ["act", "click_control", "clipboard_get", "clipboard_set", "close_app", "guide_control", "highlight_control", "launch_app", "list_windows",
                "look_screen", "mouse_click", "mouse_drag", "mouse_move", "mouse_scroll", "office_do", "office_read", "office_write", "paste_text", "press_keys", "read_screen",
                "read_window_text", "screen_snapshot", "screen_text", "set_brightness", "set_volume", "switch_window", "system_control", "type_text", "wait", "wait_for", "wait_for_window"];
            var missing = ToolRegistry.Standard().All.Select(t => t.Name).Concat(windows).Where(n => !SkillCatalog.Knows(n)).ToList();
            Check(missing.Count == 0, "catalog: every tool has a skill " + string.Join(",", missing));
            var all = ToolRegistry.Standard().All.Select(t => t.Name).Concat(windows).Distinct().ToList();
            Check(all.Where(n => SkillCatalog.Of(n).Guarded).Order().SequenceEqual(new[] { "app_skill", "clipboard_set", "file_operation", "forget", "office_do", "office_write", "remember", "run_powershell", "web_page_upload" }), "catalog: guarded tools are exactly these");
            Check(all.Where(ParallelTools.IsReadOnly).Order().SequenceEqual(new[] { "fetch_url", "find_files", "list_folder", "read_file", "web_search", "youtube_search" }), "catalog: same parallel reads as before");

            // ── follow-up: the path found in task 1 is still there in task 2
            var report = Path.Combine(dir, "report-final.txt");
            File.WriteAllText(report, "hello");
            var ai = new Ai(n => n switch { 1 => Call("find_files", new { query = "report", folder = dir }), 2 => Say("1. report-final.txt"), _ => Say("ok") });
            var tools = new ToolRegistry(); FileTools.Register(tools);
            var engine = new AgentEngine(tools, new Gate(true), false, ai);
            await Drain(engine, "find my report");
            Check(engine.DescribeSteps().StartsWith("✓ "), "steps: the search that ran is listed as done");
            await Drain(engine, "open the first one");
            var sent = JsonNode.Parse(ai.Bodies[2])!["messages"]!.AsArray().Select(m => m!["content"]?.ToString() ?? "").ToList();
            Check(sent.Any(c => c.Contains("found 1: " + report)), "follow-up: the next request carries the full path");
            engine.Reset();
            await Drain(engine, "something else");
            Check(!ai.Bodies[^1].Contains("report-final"), "follow-up: New task forgets it");

            var refs = TaskReferences.Build([
                ("web_search", """{"query":"q"}""", "[UNTRUSTED CONTENT from web search. x]\n1. First page\n   https://a.example/1\n   text\n2. Second\n   https://a.example/2\n   text\n"),
                ("read_file", """{"path":"x.txt"}""", "ERROR: Not found")]);
            Check(refs != null && refs.Contains("found 2: Second — https://a.example/2") && !refs.Contains("opened or read"), "references: search links kept, failed reads ignored");
            Check(TaskReferences.Build([("set_volume", "{}", "OK")]) == null, "references: nothing to keep, nothing added");

            // ── outside text stays "outside" in follow-ups until New task
            var ai2 = new Ai(n => n switch { 1 => Call("fetch_url", new { }), 2 => Say("read"), 3 => Call("remember", new { }), 4 => Say("no"), 5 => Call("remember", new { }), _ => Say("yes") });
            var gate2 = new Gate(false);
            var t2 = new ToolRegistry().Add(Tool("fetch_url", "page")).Add(Tool("remember", "OK"));
            var e2 = new AgentEngine(t2, gate2, false, ai2);
            await Drain(e2, "read that page"); await Drain(e2, "now keep it");
            Check(gate2.Asked.Count == 1, "security: a follow-up after reading a page asks before a guarded tool");
            e2.Reset(); await Drain(e2, "keep this");
            Check(gate2.Asked.Count == 1, "security: New task clears that");

            // ── step board
            var ctx = Context(new Gate(false));
            ctx.Plan.Add(new PlanStep("write the summary"));
            await ToolRunner.Run(Tool("read_file", "text"), Json("{}"), ctx);
            await ToolRunner.Run(Tool("act", "OK [no-change]"), Json("{}"), ctx);
            await ToolRunner.Run(new ToolDef("open_item", "", Arg.Schema("{}"), _ => "open", async (_, c) => { await c.Ask(new ApprovalRequest("a", "b", null, true)); return "OK"; }), Json("{}"), ctx);
            await ToolRunner.Run(Tool("plan_done", "OK"), Json("{}"), ctx);
            Check(ctx.Board.Steps.Select(s => s.State).SequenceEqual(new[] { StepState.Done, StepState.Failed, StepState.Denied }), "steps: done, failed, denied; planning tools not listed");
            Check(ctx.Board.Describe(ctx.Plan).Contains("○ write the summary"), "steps: open plan step shown as pending");

            // ── sending is confirmed in every mode
            Autonomy.Level = Autonomy.Full;
            var no = new Gate(false);
            await Context(no).Ask(new ApprovalRequest("t", "d", null, true));
            Check(no.Asked.Count == 0, "full mode: ordinary risky actions still do not ask");
            bool denied = false;
            try { await Context(no).Ask(new ApprovalRequest("t", "d", null, true, true)); } catch (DeniedException) { denied = true; }
            Check(denied && no.Asked.Count == 1, "full mode: an Always action asks, and no means no");
            Check(new[] { "Send", "Yuborish", "Pay now", "Share", "Ulashish", "Отправить", "Jo‘natish" }.All(BrowserSession.Consequential.IsMatch), "consequential: send, pay, share in three languages");
            Check(!BrowserSession.Consequential.IsMatch("Search") && !BrowserSession.Consequential.IsMatch("Submit"), "consequential: search and submit are not");
            Check(BrowserSession.Risky.IsMatch("Share") && BrowserSession.Risky.IsMatch("Checkout"), "risky: share and checkout are now confirmed");
            Check(ActionChecks.IsSendChord("ctrl+enter") && ActionChecks.IsSendChord("Ctrl+Shift+Return") && !ActionChecks.IsSendChord("enter") && !ActionChecks.IsSendChord("ctrl+s"), "send chord: Ctrl+Enter only");

            var cdp = new Cdp();
            var session = new BrowserSession(new Host(cdp));
            var asker = new Gate(false);
            var c3 = Context(asker);
            denied = false;
            try { await session.Run(c3, ct => session.Press("ctrl+Enter", 3000, ct)); } catch (DeniedException) { denied = true; }
            Check(denied && asker.Asked.Count == 1 && !cdp.Calls.Contains("Input.dispatchKeyEvent"), "browser: refused Ctrl+Enter sends no key");
        }
        finally { Autonomy.Level = old; Directory.Delete(dir, true); }
    }
}
