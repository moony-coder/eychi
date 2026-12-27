using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

public static class EngineLoopTests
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
    static string Calls(params (string id, string tool, string args)[] c) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(c.Select(x => (JsonNode)new JsonObject { ["id"] = x.id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = x.tool, ["arguments"] = x.args } }).ToArray()) } }) }.ToJsonString();
    static string Text(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();
    static int Count(string s, string needle) { int n = 0, i = 0; while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; } return n; }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolRegistry Tools(Action<ToolContext>? onClick = null)
    {
        var r = new ToolRegistry();
        int shot = 0;
        r.Add(new ToolDef("look_screen", "look", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "looking", (a, ctx) => { ctx.PendingImage = "data:image/jpeg;base64,SHOT" + (++shot); return Task.FromResult("OK screenshot attached"); }));
        r.Add(new ToolDef("mouse_click", "click", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "clicking", (a, ctx) => { onClick?.Invoke(ctx); ctx.Ct.ThrowIfCancellationRequested(); ctx.PendingImage = "data:image/jpeg;base64,SHOT" + (++shot); return Task.FromResult("OK clicked"); }));
        return r;
    }
    static ToolRegistry PlanReg() { var r = Tools(); PlanTools.Register(r); return r; }
    static async Task<List<TaskProgress>> Run(AgentEngine e, string text, CancellationToken ct = default) { var l = new List<TaskProgress>(); await foreach (var p in e.RunAsync(text, ct)) l.Add(p); return l; }

    public static async Task Run()
    {
        // A: screenshots are attached after the tool results, only the newest one is kept, and a finished task drops them all
        var fa = new Fake(n => n switch { 1 => (200, Calls(("c1", "look_screen", "{}"))), 2 => (200, Calls(("c2", "look_screen", "{}"))), 3 => (200, Calls(("c3", "mouse_click", "{}"))), 4 => (200, Text("Tayyor")), _ => (200, Text("Yana")) });
        var ea = new AgentEngine(Tools(), new Gate(), true, fa);
        var ra = await Run(ea, "bosh");
        Check(ra.Last().Kind == ProgressKind.Done && ra.Last().Detail == "Tayyor", "A: task completes with the final answer");
        Check(Count(fa.Bodies[1], "data:image") == 1, "A: request 2 carries the first screenshot");
        Check(Count(fa.Bodies[2], "data:image") == 1 && fa.Bodies[2].Contains("an older screenshot was removed"), "A: request 3 keeps only the newest screenshot");
        Check(Count(fa.Bodies[3], "data:image") == 1 && fa.Bodies[3].Contains("SHOT3") && !fa.Bodies[3].Contains("SHOT2\""), "A: request 4 has the click's fresh screenshot only");
        var json = JsonNode.Parse(fa.Bodies[2])!["messages"]!.AsArray();
        int ti = json.ToList().FindLastIndex(m => m!["role"]!.GetValue<string>() == "tool"), ui = json.ToList().FindLastIndex(m => m!["content"] is JsonArray);
        Check(ui == ti + 1, "A: the screenshot message comes right after the tool result");
        await Run(ea, "yana");
        Check(Count(fa.Bodies[4], "data:image") == 0, "A: next task in the same conversation sends no old screenshot");

        // DRY: the whole loop, no click happens, the answer says so itself and nothing is saved for replay
        int clicks = 0;
        var fd = new Fake(n => n == 1 ? (200, Calls(("c1", "mouse_click", "{}"))) : (200, Text("Bosiladi.")));
        var dr = await Run(new AgentEngine(Tools(_ => clicks++), new Gate(), true, fd), "sinov rejimi: tugmani bos");
        Check(clicks == 0 && dr.Last().Kind == ProgressKind.Done && dr.Last().Detail.StartsWith("Sinov rejimi: hech narsa bajarilmadi.\n1. clicking"), "DRY: nothing is clicked and the answer lists the held step");
        Check(fd.Bodies[0].Contains("[DRY RUN") && !fd.Bodies[0].Contains("sinov rejimi: tugmani"), "DRY: the AI is told, without the prefix");
        Check(Replay.Find("tugmani bos") == null, "DRY: not remembered as a shortcut");

        // B: a tool can stop the whole task (Esc pressed)
        var fb = new Fake(n => (200, Calls(("c1", "mouse_click", "{}"))));
        var eb = new AgentEngine(Tools(ctx => ctx.Stop!()), new Gate(), true, fb);
        bool cancelled = false; try { await Run(eb, "bos"); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "B: tool Stop() ends the task as a cancellation");
        Check(fb.Bodies.Count == 1, "B: no further AI calls after Stop");

        // C: an empty answer with no work is an error, not fake success
        var ec = new AgentEngine(Tools(), new Gate(), true, new Fake(n => (200, Text(""))));
        Check((await Run(ec, "x")).Last().Kind == ProgressKind.Error, "C: empty answer is reported as an error");

        // D: a server problem reaches the user and the log
        var ed = new AgentEngine(Tools(), new Gate(), true, new Fake(n => (504, """{"error":{"message":"gateway timeout"}}""")));
        var rd = await Run(ed, "x");
        Check(rd.Last().Kind == ProgressKind.Error && rd.Last().Detail.Length > 5, "D: server error shown: " + rd.Last().Detail);

        // E: unknown tool and endless tool loop are bounded
        var ee = new AgentEngine(Tools(), new Gate(), true, new Fake(n => (200, Calls(("c" + n, "look_screen", "{}")))));
        var re = await Run(ee, "loop");
        Check(re.Last().Kind == ProgressKind.Error && re.Count < AgentEngine.MaxSteps * 3, "E: endless loop stops after MaxSteps (" + AgentEngine.MaxSteps + ")");

        // E2: a task that costs too much is stopped, long before MaxSteps
        var fc = new Fake(n => (200, Calls(("c" + n, "look_screen", "{}"))));
        var ec2 = new AgentEngine(Tools(), new Gate(), true, fc) { MaxTaskUsd = 0 };
        var rc = await Run(ec2, "loop");
        Check(rc.Last().Kind == ProgressKind.Error && rc.Last().Detail == Strings.TaskTooCostly && fc.Bodies.Count == 0, "E2: per-task cost limit stops the task");

        // F: a plan makes "done" mean done. Open step -> the AI is sent back to work; with all steps done the answer is accepted.
        var ff = new Fake(n => n switch
        {
            1 => (200, Calls(("p1", "plan", """{"steps":["copy the answer","paste it into the document"]}"""))),
            2 => (200, Calls(("p2", "plan_done", """{"step":1}"""))),
            3 => (200, Text("Tayyor")),
            4 => (200, Calls(("p3", "plan_done", """{"step":2}"""))),
            _ => (200, Text("Haqiqatan tayyor"))
        });
        var rf = await Run(new AgentEngine(PlanReg(), new Gate(), true, ff), "ikki bosqichli ish");
        Check(rf.Last().Kind == ProgressKind.Done && rf.Last().Detail == "Haqiqatan tayyor", "F: final answer only after every plan step is done");
        Check(ff.Bodies.Count == 5 && ff.Bodies[3].Contains("still open") && ff.Bodies[3].Contains("paste it into the document"), "F: premature 'done' is sent back with the open step named");

        // G: a stubborn AI that never finishes the plan is refused only twice, then the user gets the answer (no endless loop)
        var fg = new Fake(n => n == 1 ? (200, Calls(("p1", "plan", """{"steps":["a","b"]}"""))) : (200, Text("men tugatdim")));
        var rg = await Run(new AgentEngine(PlanReg(), new Gate(), true, fg), "ish");
        Check(rg.Last().Kind == ProgressKind.Done && fg.Bodies.Count == 4, "G: guard refuses at most twice (" + fg.Bodies.Count + " requests)");

        // H: a several-part request without a plan gets ONE double-check, a one-part request none
        var fh = new Fake(n => n == 1 ? (200, Calls(("c1", "look_screen", "{}"))) : (200, Text("Tayyor")));
        var rh = await Run(new AgentEngine(Tools(), new Gate(), true, fh), "chatgpt ga kir, keyin javobni olib docs ichiga solgin");
        Check(rh.Last().Kind == ProgressKind.Done && fh.Bodies.Count == 3 && fh.Bodies[2].Contains("several parts"), "H: multi-step request is double-checked once");
        var fi = new Fake(n => n == 1 ? (200, Calls(("c1", "look_screen", "{}"))) : (200, Text("Tayyor")));
        await Run(new AgentEngine(Tools(), new Gate(), true, fi), "ekranga qara");
        Check(fi.Bodies.Count == 2, "H: simple request is not double-checked");

        // I: only the newest screen_snapshot stays in the conversation
        var reg = Tools(); reg.Add(new ToolDef("screen_snapshot", "s", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "s", (a, ctx) => Task.FromResult("SNAPSHOT#1 window «x»\ne1 [button] Send")));
        var fj = new Fake(n => n switch { 1 => (200, Calls(("s1", "screen_snapshot", "{}"))), 2 => (200, Calls(("s2", "screen_snapshot", "{\"query\":\"a\"}"))), _ => (200, Text("Tayyor")) });
        await Run(new AgentEngine(reg, new Gate(), true, fj), "ekran");
        Check(Count(fj.Bodies[2], "SNAPSHOT#1") == 1 && fj.Bodies[2].Contains("older snapshot removed"), "I: older snapshot is replaced by a note, newest kept");

        // J: [no-change] results: warning at 3 in a row, hard stop at 7
        var reg2 = Tools(); reg2.Add(new ToolDef("act", "a", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "a", (a, ctx) => Task.FromResult("OK. Clicked. [no-change] Nothing visible changed.")));
        int k = 0;
        var fk = new Fake(n => (200, Calls(("a" + n, "act", "{\"ref\":\"e" + (++k) + "\"}"))));
        var rk = await Run(new AgentEngine(reg2, new Gate(), true, fk), "bos");
        Check(rk.Last().Kind == ProgressKind.Error && fk.Bodies.Count == 7 && fk.Bodies[3].Contains("STALL"), "J: stuck agent warned at 3, stopped at 7 (" + fk.Bodies.Count + " requests)");

        // K: looking or pressing keys between dead clicks must not reset the stall counter; a real same-screen click counts
        var reg3 = Tools();
        reg3.Add(new ToolDef("act", "a", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "a", (a, ctx) => Task.FromResult("OK. Clicked. [no-change] Nothing visible changed.")));
        int m = 0;
        var fl = new Fake(n => (200, n % 2 == 0 ? Calls(("l" + n, "look_screen", "{}")) : Calls(("a" + n, "act", "{\"ref\":\"e" + (++m) + "\"}"))));
        var el = new AgentEngine(reg3, new Gate(), true, fl);
        var rl = await Run(el, "bos");
        Check(rl.Last().Detail == LoopGuard.Question && fl.Bodies.Count == 13, "K: click, look, click stops after 7 dead clicks (" + fl.Bodies.Count + " requests)");
        int before = fl.Bodies.Count;
        await Run(el, "menyudan och");
        Check(fl.Bodies.Skip(before).Any(x => x.Contains("You asked the user") && x.Contains("menyudan och")), "K: the reply to the question keeps the task context");

        // L: moving the pointer by a pixel or two does not get around the repeat limit, and three refusals end in a question
        int done = 0;
        var reg4 = new ToolRegistry();
        reg4.Add(new ToolDef("mouse_click", "c", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "c", (a, ctx) => { done++; return Task.FromResult("OK. Clicked."); }));
        var fm = new Fake(n => (200, Calls(("p" + n, "mouse_click", "{\"x\":" + (500 + n % 3) + ",\"y\":300}"))));
        var rm = await Run(new AgentEngine(reg4, new Gate(), true, fm), "bos");
        Check(done == 3 && fm.Bodies.Count == 6 && rm.Last().Detail == LoopGuard.Question, "L: 3 clicks run, 3 refused, then it asks (" + done + " run, " + fm.Bodies.Count + " requests)");
        Check(!LoopGuard.SamePointer("{\"x\":500,\"y\":300}", "{\"x\":540,\"y\":300}") && !LoopGuard.SamePointer("{\"x\":500,\"y\":300}", "{\"x\":500,\"y\":300,\"double\":true}"),
            "L: a different button or a double click is not the same action");
        Check(LoopGuard.Mark("mouse_click", "OK. Clicked. " + LoopGuard.SameScreen + ".").Contains("[no-change]")
            && !LoopGuard.Mark("look_screen", "OK. " + LoopGuard.SameScreen + ".").Contains("[no-change]"), "M: an unchanged screen after a click is marked, a plain look is not");

        // O: screenshot numbers are judged by where they point, and expire after one action
        var reg6 = new ToolRegistry(); int marked = 0;
        reg6.Add(new ToolDef("mouse_click", "c", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "c", (a, ctx) => { marked++; return Task.FromResult("OK. Clicked."); }));
        reg6.Add(new ToolDef("press_keys", "k", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "k", (a, ctx) => Task.FromResult("OK.")));
        var mctx = new ToolContext { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };
        var one = JsonDocument.Parse("{\"mark\":1}").RootElement;
        for (int i = 0; i < 5; i++)
        {
            mctx.Marks = new ScreenMarkSet([new MarkTarget(1, "t", 100 * i, 50, 20, 20)], 0, 0, 1000, 1000);
            await ToolRunner.Run(reg6.Find("mouse_click")!, one, mctx);
        }
        Check(marked == 5, "O: the same number on five different screens is five different buttons (" + marked + ")");
        mctx.Marks = new ScreenMarkSet([new MarkTarget(1, "t", 10, 10, 20, 20)], 0, 0, 1000, 1000);
        await ToolRunner.Run(reg6.Find("press_keys")!, JsonDocument.Parse("{\"keys\":\"pagedown\"}").RootElement, mctx);
        Check(mctx.Marks == null, "O: numbers from before a scroll or key press are dropped");

        // N: a caret or clock change is not progress; a change near the click, or a big change, is
        static ScreenFrame Frame(params (int x, int y)[] dots)
        {
            var px = new byte[256 * 160 * 3];
            foreach (var (x, y) in dots) Array.Fill(px, (byte)255, (y * 256 + x) * 3, 3);
            return ScreenFrame.FromBgr24(px, 256, 160, 256 * 3, (0, 0, 256, 160));
        }
        var still = Frame();
        Check(still.BarelyChanged(Frame((250, 155), (251, 155)), (20.0, 20.0)), "N: the clock ticking far from the click is noise");
        Check(!still.BarelyChanged(Frame((22, 20)), (20.0, 20.0)), "N: one cell next to the click counts (a checkbox)");
        Check(!still.BarelyChanged(Frame(Enumerable.Range(100, 20).Select(x => (x, 100)).ToArray()), (20.0, 20.0)), "N: a big change elsewhere counts");
        var now = still; var next = still;
        LoopGuard.Look = () => now; LoopGuard.KeySettleMs = 0;
        var reg5 = new ToolRegistry();
        reg5.Add(new ToolDef("press_keys", "k", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "k", (a, ctx) => { now = next; return Task.FromResult("OK. Keys pressed."); }));
        var kctx = new ToolContext { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };
        async Task<string> Press(string keys, ScreenFrame then) { now = still; next = then; return await ToolRunner.Run(reg5.Find("press_keys")!, JsonDocument.Parse("{\"keys\":\"" + keys + "\"}").RootElement, kctx); }
        var dead = await Press("enter", Frame((250, 155)));
        Check(dead.Contains("[same-screen]") && LoopGuard.Of("press_keys", dead) == LoopGuard.Effect.Nothing, "N: Enter that did nothing is noticed");
        var alive = await Press("down", Frame(Enumerable.Range(0, 30).Select(x => (x, 50)).ToArray()));
        Check(LoopGuard.Of("press_keys", alive) == LoopGuard.Effect.Changed, "N: a key that moved the selection counts as progress");
        Check(await Press("ctrl+c", still) == "OK. Keys pressed.", "N: copy is not judged");
        Check(LoopGuard.Of("batch", "OK. step 1 " + LoopGuard.Barely) == LoopGuard.Effect.Changed, "N: one quiet step does not spoil a batch");
        LoopGuard.Look = null; LoopGuard.KeySettleMs = 400;
    }
}
