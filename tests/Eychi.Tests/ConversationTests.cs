using System.Net;
using System.Text;
using Eychi;
using Eychi.Services;

public static class ConversationTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Yes : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Speaker : IVolume
    {
        int _level = 40; bool _muted; public int Writes;
        public int Level { get => _level; set { _level = value; Writes++; } }
        public bool Muted { get => _muted; set { _muted = value; Writes++; } }
    }
    sealed class Net(Func<int, string> reply) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Bodies.Add(await r.Content!.ReadAsStringAsync(ct));
            return new(HttpStatusCode.OK) { Content = new StringContent(reply(Bodies.Count), Encoding.UTF8, "application/json") };
        }
    }
    static string Say(string t) => "{\"choices\":[{\"message\":{\"content\":\"" + t + "\"}}]}";
    static string Call(string tool) => "{\"choices\":[{\"message\":{\"content\":null,\"tool_calls\":[{\"id\":\"c1\",\"type\":\"function\",\"function\":{\"name\":\"" + tool + "\",\"arguments\":\"{}\"}}]}}]}";
    static async Task Drain(AgentEngine e, string text, CancellationToken ct = default) { await foreach (var _ in e.RunAsync(text, ct)) { } }

    public static async Task Run()
    {
        // state machine
        var talk = new ConversationSession(); var seen = new List<TalkState>(); talk.Changed += seen.Add;
        int opened = 0;
        talk.Start(() => ++opened > 0); talk.Start(() => ++opened > 0);
        Check(opened == 1 && talk.State == TalkState.Listening, "session: a repeated hotkey opens one microphone");
        for (int i = 0; i < 2; i++) { talk.Move(TalkState.SpeechDetected); talk.TaskStarted(); talk.Move(TalkState.Executing); talk.TaskEnded(); }
        Check(talk.State == TalkState.Listening && seen.Count(s => s == TalkState.ResumingListening) == 2, "session: returns to listening after every task");
        talk.End();
        Check(!talk.Active && !talk.Move(TalkState.Listening), "session: after Esc late events change nothing");
        Check(!talk.Start(() => throw new IOException("no mic")) && talk.State == TalkState.Idle, "session: a microphone that will not open ends cleanly");
        talk.Start(() => true); int tries = 0;
        Check(!talk.MicFailed(() => { tries++; return false; }) && tries == ConversationSession.MaxMicRetries && !talk.Active, "session: a lost microphone is retried, then the session ends");
        var now = DateTime.UtcNow; talk.Now = () => now; talk.Start(() => true);
        bool first = talk.Accept("Excel och."), again = talk.Accept("excel och"); now = now.AddSeconds(3);
        Check(first && !again && talk.Accept("excel och"), "session: an immediate duplicate is dropped, a later repeat is not");

        // hotkey
        var chord = new HotkeyChord(); int fired = 0;
        void Feed(bool c, bool a, bool la, bool sp = false, bool other = false) { if (chord.Feed(c, a, la, sp, other, 100)) fired++; }
        Feed(true, true, true); Feed(true, true, true); Feed(false, false, false); Feed(false, false, false);
        Check(fired == 1, "hotkey: fires once however long it is polled");
        Feed(true, true, false); Feed(false, false, false);                       // AltGr
        Feed(true, true, true, other: true); Feed(false, false, false);           // another key
        Check(fired == 1, "hotkey: AltGr and Ctrl+Alt+key do not fire");
        chord.NeedsSpace = true; Feed(true, true, true); Feed(false, false, false); Feed(true, true, true, sp: true); Feed(false, false, false);
        Check(fired == 2, "hotkey: the Space alternative needs Space");

        // volume
        var spk = new Speaker(); var reg = new ToolRegistry(); VolumeTool.Register(reg, spk);
        var net = new Net(_ => Say("x"));
        var e = new AgentEngine(reg, new Yes(), false, net);
        await Drain(e, "ovozni nol foizga"); await Drain(e, "ovozni nol foizga");
        Check(spk.Level == 0 && spk.Writes == 1 && net.Bodies.Count == 0, "volume: already at 0% does nothing the second time, no AI call");
        await Drain(e, "ovozni o‘chir"); await Drain(e, "ovozni o‘chir");
        Check(spk.Muted && spk.Writes == 2, "volume: mute twice stays muted");

        // context across turns, and after a stop
        using var stop = new CancellationTokenSource();
        var steps = new ToolRegistry().Add(new ToolDef("make_table", "x", Arg.Schema("""{"type":"object"}"""), _ => "x", (a, c) => Task.FromResult("OK made")));
        var ai = new Net(n => n switch { 1 => Call("make_table"), 2 => Say("stop-here"), _ => Say("ok") });
        var engine = new AgentEngine(steps, new Yes(), false, ai);
        try { await foreach (var p in engine.RunAsync("talabalar jadvalini tuz", stop.Token)) if (ai.Bodies.Count == 1 && p.Kind == Eychi.Models.ProgressKind.Thinking) stop.Cancel(); }
        catch (OperationCanceledException) { }
        await Drain(engine, "davom et, baholarni qo‘sh");
        Check(ai.Bodies[^1].Contains("talabalar jadvalini tuz") && ai.Bodies[^1].Contains("Already done"), "context: after a stop the next turn knows what was done");
        engine.Steer("diagramma ham qo‘sh");
        Check(engine.TakeUnseen() == "diagramma ham qo‘sh" && engine.TakeUnseen() == null, "steer: words the task never saw are handed back once");

        // voice decisions
        var brain = new VoiceBrain { Session = true, IsBusy = () => true };
        var steer = new List<string>(); int ends = 0, stops = 0;
        brain.Steer += steer.Add; brain.EndRequested += () => ends++; brain.StopRequested += () => stops++;
        void Hear(string t) => brain.OnFinal(brain.BeginPhrase(), t);
        Hear("bugun havo issiq ekan"); Hear("yo‘q, ta’lim haqida qil");
        Check(steer.Count == 1, "voice: a correction changes the running task, room talk does not");
        var q = brain.BeginPhrase(); brain.OnPartial(q, "stop", 0); brain.OnFinal(q, "stop listening");
        Check(ends == 1, "voice: 'stop listening' ends the session even after an early 'stop'");
        brain.Session = false; Hear("stop listening");
        Check(ends == 1, "voice: without a session or the name nothing is ended");

        // Chunk 2 regressions
        Check(WakeWord.IsStop("buni bekor qil") && WakeWord.IsStop("to'xta"), "voice: 'buni bekor qil' and 'to'xta' stop");
        Check(VoiceBrain.IsCorrection("Yo'q, boshqacha qil") && VoiceBrain.IsCorrection("Yo'q, faqat ikkinchisini och"), "voice: Uzbek corrections recognized");
        Check(AgentEngine.IsContinueRequest("Davom et") && AgentEngine.IsContinueRequest("continue"), "context: continue phrases recognized");

        // ConversationSession Changed invoked outside lock (no deadlock when handler calls back into Active/Move)
        var re = new ConversationSession();
        bool reEntered = false;
        re.Changed += s => { if (s == TalkState.Listening) reEntered = re.Active; };
        re.Start(() => true);
        Check(reEntered, "session: Changed subscriber can inspect Active without deadlocking");

        // Stop with 0 completed tools still preserves original instruction and stop reason
        using var stop0 = new CancellationTokenSource();
        var ai0 = new Net(n => n == 1 ? Call("slow_tool") : Say("resumed"));
        var slowReg = new ToolRegistry().Add(new ToolDef("slow_tool", "x", Arg.Schema("""{"type":"object"}"""), _ => "x", async (a, c) => { stop0.Cancel(); await Task.Delay(50, c.Ct); return "OK"; }));
        var eng0 = new AgentEngine(slowReg, new Yes(), false, ai0);
        try { await Drain(eng0, "fayllarni top va tartibla", stop0.Token); } catch (OperationCanceledException) { }
        Check(eng0.HasStoppedTask, "context: stopped task sets HasStoppedTask even with 0 completed tools");
        await Drain(eng0, "Davom et");
        Check(ai0.Bodies[^1].Contains("fayllarni top va tartibla") && ai0.Bodies[^1].Contains("Stopped before finishing"), "context: stop with 0 tools still remembers original request");

        // Non-cancellable hung tool does not block Stop indefinitely and prevents duplicate overlapping work
        var releaseHung = new TaskCompletionSource<string>();
        var hungReg = new ToolRegistry().Add(new ToolDef("hung_com", "x", Arg.Schema("""{"type":"object"}"""), _ => "x", (a, c) => releaseHung.Task));
        var aiHung = new Net(_ => Call("hung_com"));
        var engHung = new AgentEngine(hungReg, new Yes(), false, aiHung);
        using var stopHung = new CancellationTokenSource();
        var runTask = Task.Run(async () => { try { await Drain(engHung, "hung office job", stopHung.Token); } catch (OperationCanceledException) { } });
        await Task.Delay(80);
        stopHung.Cancel();
        bool stoppedPromptly = await Task.WhenAny(runTask, Task.Delay(2000)) == runTask;
        Check(stoppedPromptly && engHung.HasLingeringTool, "cancel: hung tool unblocks Stop promptly and marks HasLingeringTool");
        string blockedMsg = "";
        await foreach (var p in engHung.RunAsync("second job", default)) if (p.Kind == Eychi.Models.ProgressKind.Error) blockedMsg = p.Detail;
        Check(blockedMsg.Length > 0, "cancel: overlapping task is refused while lingering tool runs");
        releaseHung.TrySetResult("OK");
        await Task.Delay(50);
        Check(!engHung.HasLingeringTool, "cancel: lingering flag clears once external tool finishes");

        // AppSettings migration preserves saved AlwaysListen=true
        var cfgPath = Path.Combine(Paths.DataFolder, "settings.json");
        Directory.CreateDirectory(Paths.DataFolder);
        File.WriteAllText(cfgPath, "{\"Onboarded\":true,\"AcceptedPrivacyVersion\":\"2026-12-b\",\"AlwaysListen\":true}");
        var loaded = AppSettings.Load();
        Check(loaded.AlwaysListen && loaded.PushToTalkApplied, "settings: upgrade preserves AlwaysListen=true");

        // ToolRunner gates clipboard_set after reading outside text
        var oldAuto = Autonomy.Level; Autonomy.Level = Autonomy.Auto;
        try
        {
            int askedClip = 0;
            var clipGate = new CountGate(() => askedClip++);
            var clipCtx = new ToolContext { Gate = clipGate, OutputFolder = Path.GetTempPath(), Ct = default };
            using var ej = System.Text.Json.JsonDocument.Parse("{}");
            await ToolRunner.Run(new ToolDef("fetch_url", "", Arg.Schema("{}"), _ => "f", (_, _) => Task.FromResult("data")), ej.RootElement, clipCtx);
            var clipRes = await ToolRunner.Run(new ToolDef("clipboard_set", "", Arg.Schema("{}"), _ => "c", (_, _) => Task.FromResult("OK")), ej.RootElement, clipCtx);
            Check(askedClip == 1 && clipRes.StartsWith("DENIED"), "security: clipboard_set asks after reading outside text");
        }
        finally { Autonomy.Level = oldAuto; }

        // FileTools create_folder is state-aware when folder already exists (place temp dir outside AppData so Paths.IsSecret stays strict)
        var fReg = new ToolRegistry(); FileTools.Register(fReg);
        var existingDir = Path.Combine(AppContext.BaseDirectory, "chunk2-existing-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(existingDir);
        try
        {
            using var dirArgs = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(new { action = "create_folder", path = existingDir }));
            var dirRes = await ToolRunner.Run(fReg.Find("file_operation")!, dirArgs.RootElement, new ToolContext { Gate = new Yes(), OutputFolder = Path.GetDirectoryName(existingDir)!, Ct = default });
            Check(dirRes.Contains("already exists", StringComparison.OrdinalIgnoreCase), "state: create_folder reports already exists without duplicating");
        }
        finally { try { Directory.Delete(existingDir, true); } catch { } }

        // PlanRunner runs independent ready reads in parallel even when a write is listed first
        var pReg = new ToolRegistry();
        int inRead = 0, maxRead = 0;
        pReg.Add(new ToolDef("write_x", "", Arg.Schema("{}"), _ => "w", (_, _) => Task.FromResult("OK")));
        pReg.Add(new ToolDef("read_file", "", Arg.Schema("{}"), _ => "r", async (_, _) =>
        {
            int cur = Interlocked.Increment(ref inRead);
            maxRead = Math.Max(maxRead, cur);
            await Task.Delay(120);
            Interlocked.Decrement(ref inRead);
            return "OK";
        }));
        PlanRunner.Register(pReg);
        using var pArgs = System.Text.Json.JsonDocument.Parse("""{"steps":[{"id":"w1","tool":"write_x","args":"{}"},{"id":"r1","tool":"read_file","args":"{}"},{"id":"r2","tool":"read_file","args":"{}"}]}""");
        await ToolRunner.Run(pReg.Find("run_plan")!, pArgs.RootElement, new ToolContext { Gate = new Yes(), OutputFolder = Paths.Output, Ct = default });
        Check(maxRead == 2, "plan_runner: independent ready reads execute concurrently even after a ready write");
    }

    sealed class CountGate(Action onAsk) : IUserGate
    {
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) { onAsk(); return Task.FromResult(false); }
    }
}
