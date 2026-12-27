using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

/// <summary>Stage 33, steps 1-3: partial decoding, pre-capture, acting early, wider fast path.</summary>
public static class Stage33Tests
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
    static string Text(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static int Samples(int ms) => ms * PartialDecoder.SampleRate / 1000;

    public static async Task Run()
    {
        // ---------- 1. partial decoding schedule
        var pd = new PartialDecoder();
        Check(!pd.TryBegin(Samples(300), 0), "partial: too short a phrase is not decoded");
        Check(pd.TryBegin(Samples(600), 1000), "partial: first decode once the phrase holds a word");
        Check(!pd.TryBegin(Samples(1200), 1400), "partial: never two decodes at once");
        pd.End();
        Check(!pd.TryBegin(Samples(700), 1500), "partial: not before enough NEW audio (320 ms) arrived");
        Check(!pd.TryBegin(Samples(1000), 1100), "partial: not closer than the minimum gap");
        Check(pd.TryBegin(Samples(1000), 1500), "partial: next decode when new audio and time allow");
        pd.End(); pd.NewPhrase();
        Check(pd.TryBegin(Samples(600), 1900), "partial: a new phrase starts counting from zero");
        pd.End();
        { // over a 3 s phrase decoded every 320 ms the model works about 9 times, not once per audio chunk
            var d = new PartialDecoder(); int n = 0;
            for (int ms = 30; ms <= 3000; ms += 30) if (d.TryBegin(Samples(ms), ms)) { n++; d.End(); }
            Check(n is >= 6 and <= 10, $"partial: 3 s phrase = {n} decodes (cheap enough for a weak laptop)");
        }

        // ---------- segmenter peek
        var seg = new VoiceSegmenter();
        var loud = Enumerable.Range(0, 16000).Select(i => (short)(4000 * Math.Sin(2 * Math.PI * 300 * i / 16000))).ToArray();
        seg.Feed(loud.AsSpan(0, 8000));
        Check(seg.InSpeech && seg.PhraseSamples >= 4000 && seg.PeekPhrase().Length == seg.PhraseSamples, "segmenter: the phrase so far can be peeked while it runs");
        seg.Feed(new short[4800]);
        Check(seg.TrailingSilenceMs is >= 270 and <= 330, $"segmenter: trailing silence is measured ({seg.TrailingSilenceMs} ms)");
        seg.Reset();
        Check(seg.PeekPhrase().Length == 0 && seg.PhraseSamples == 0 && seg.TrailingSilenceMs == 0, "segmenter: nothing to peek when no phrase runs");

        // ---------- 3. fast path: wider
        Check(FastPath.CommandCount >= 50, $"fast path knows {FastPath.CommandCount} different commands (target: 50+)");
        string? Tool(string s) => FastPath.TryMatch(s)?.Main.Tool;
        string? Keys(string s) { var p = FastPath.TryMatch(s); return p?.Main.Tool == "press_keys" ? JsonNode.Parse(p.Main.ArgsJson)!["keys"]!.GetValue<string>() : null; }
        Check(Keys("sahifani yangila") == "f5" && Keys("yangila") == "f5" && Keys("обнови") == "f5", "fast: refresh (Uzbek, Russian)");
        Check(Keys("orqaga qayt") == "alt+left" && Keys("pastga sur") == "pagedown" && Keys("tepaga") == "pageup", "fast: back, scroll down, scroll up");
        Check(Keys("hammasini tanla") == "ctrl+a" && Keys("nusxa ol") == "ctrl+c" && Keys("saqlab qo‘y") == "ctrl+s" && Keys("joylashtir") == "ctrl+v", "fast: select all, copy, save, paste");
        Check(Keys("to‘liq ekran") == "f11" && Keys("yangi tab och") == "ctrl+t" && Keys("tabni yop") == "ctrl+w" && Keys("chop et") == "ctrl+p", "fast: fullscreen, new tab, close tab, print");
        Check(Keys("qalin qil") == "ctrl+b" && Keys("kursiv") == "ctrl+i", "fast: bold, italic");
        Check(Tool("Outlook'ni och") == "launch_app" && Tool("kamerani och") == "launch_app" && Tool("диспетчер открой") == null || Tool("диспетчер открой") == "launch_app", "fast: more apps");
        Check(Tool("yuklamalarni och") == "open_item" && Tool("fayllarni och") == "open_item" && Tool("ish stolini och") == "open_item", "fast: Downloads, file manager, Desktop");
        Check(Tool("classroomni och") == "open_item" && Tool("kundalikni och") == "open_item" && Tool("google docs och") == "open_item" && Tool("telegram web och") == "open_item", "fast: Classroom, Kundalik, Google Docs, Telegram Web");
        Check(Tool("Chrome'ni och") == "launch_app" && Tool("notepad'ni yop") == "close_app", "fast: the old open/close still work");
        Check(Tool("test tuzib ber") == null && Tool("yangila va saqla") == null && Tool("Chrome'ni och, keyin yozing") == null, "fast: anything bigger still goes to the AI");
        Check(Tool("bekor qil") == null && Tool("stop") == null && Tool("qo‘y") == null, "fast: stop, cancel and bare \"put\" are NOT key commands");
        Check(FastPath.TryMatch("Chrome'ni och")!.EarlySafe && FastPath.TryMatch("pastga sur")!.EarlySafe && FastPath.TryMatch("yuklamalarni och")!.EarlySafe, "early-safe: opening and scrolling");
        Check(!FastPath.TryMatch("notepad'ni yop")!.EarlySafe && !FastPath.TryMatch("joylashtir")!.EarlySafe && !FastPath.TryMatch("ortga qaytar")!.EarlySafe && !FastPath.TryMatch("tabni yop")!.EarlySafe && !FastPath.TryMatch("enter bos")!.EarlySafe, "NOT early-safe: closing, paste, undo, close tab, enter");

        // ---------- 3. early intent
        var ei = new EarlyIntent();
        var v = ei.Feed("chrome'ni", 0);
        Check(!v.Complete && !v.Fire, "early: half a command does nothing");
        v = ei.Feed("chrome'ni och", 0);
        Check(v.Complete && !v.Fire, "early: complete but heard once and no quiet yet: wait");
        v = ei.Feed("chrome'ni och", 0);
        Check(v.Fire, "early: same words in two decodes in a row: fire");
        ei.Reset(); v = ei.Feed("chrome'ni och", 240);
        Check(v.Fire, "early: complete and the speaker is already quiet (240 ms): fire at once");
        ei.Reset(); v = ei.Feed("notepad'ni yop", 400); v = ei.Feed("notepad'ni yop", 400);
        Check(v.Complete && !v.Fire, "early: closing is complete (ends the phrase sooner) but never fires early");
        ei.Reset(); ei.Feed("chrome'ni och", 0); v = ei.Feed("chrome'ni och va youtube'ni och", 0);
        Check(!v.Complete && !v.Fire, "early: the speaker kept going (\"... va ...\"): back to the AI path, nothing fired");
        // Part 4: more complete non-early commands shorten silence (850 -> 260), unfinished sentences stay 850 ms
        Check(new VoiceBrain().NormalEndSilenceMs == 850 && new VoiceBrain().EndSilenceMs == 850, "p4: NormalEndSilenceMs and initial EndSilenceMs are both 850");
        foreach (var done in new[] { "soat necha", "bugun qaysi kun", "what time is it", "eshitishni to‘xtat", "stop listening", "doskani och", "whiteboardni och", "5 daqiqalik taymer", "o‘qituvchi panelini och", "yopilgan tabni qayta och" })
        {
            ei.Reset();
            var r = ei.Feed(done, 400);
            Check(r.Complete && !r.Fire && r.Plan == null, $"p4: complete non-early command «{done}» -> 260ms, no early fire");
        }
        foreach (var unfinished in new[] { "chrome'ni", "youtube'da ronaldo", "12 + 3", "ovozni", "soat", "bugun qaysi", "5 daqiqa", "menga 3-sinf uchun", "eshitishni", "bu nima", "ronaldo deb", "chrome'ni och va", "telegramda aliga", "yangi", "doska haqida" })
        {
            ei.Reset();
            var r = ei.Feed(unfinished, 400);
            Check(!r.Complete && !r.Fire, $"p4 negative: unfinished «{unfinished}» stays at 850ms");
        }
        {
            var b = new VoiceBrain(); int cmds = 0; b.Command += (_, _) => cmds++;
            int seq = b.BeginPhrase();
            b.OnPartial(seq, "eychi soat necha", 300);
            Check(b.EndSilenceMs == 260 && cmds == 0, "p4 brain: complete time question switches to 260ms without firing early");
            b.OnPartial(seq, "eychi soat necha va ob havo qanday", 300);
            Check(b.EndSilenceMs == 850 && cmds == 0, "p4 brain: continuing sentence restores 850ms");
        }

        // ---------- 3. brain: the whole conversation with the microphone
        { // A: early command, final skipped
            var b = new VoiceBrain(); var cmds = new List<(string, bool)>(); int wakes = 0;
            b.Command += (c, e) => cmds.Add((c, e)); b.WakeHeard += () => wakes++;
            int seq = b.BeginPhrase();
            b.OnPartial(seq, "eychi", 0);
            Check(wakes == 1 && cmds.Count == 0, "brain: wake word alone in a partial starts pre-capture, runs nothing");
            b.OnPartial(seq, "eychi chrome'ni", 0);
            b.OnPartial(seq, "eychi chrome'ni och", 0);
            Check(cmds.Count == 0 && b.EndSilenceMs == 260, "brain: complete command shortens the phrase end (550 → 260 ms)");
            b.OnPartial(seq, "eychi chrome'ni och", 0);
            Check(cmds.Count == 1 && cmds[0] == ("chrome'ni och", true), "brain: second identical partial fires the command early");
            Check(b.WasHandled(seq), "brain: the loop is told to skip the final decode");
            b.OnFinal(seq, "eychi chrome'ni och");
            Check(cmds.Count == 1 && wakes == 1, "brain: the final of the same phrase does not run it a second time");
        }
        { // B: not a fast command: waits for the final, as before
            var b = new VoiceBrain(); var cmds = new List<(string, bool)>(); int wakes = 0;
            b.Command += (c, e) => cmds.Add((c, e)); b.WakeHeard += () => wakes++;
            int seq = b.BeginPhrase();
            b.OnPartial(seq, "eychi ona tili", 300); b.OnPartial(seq, "eychi ona tili uchun test tuz", 300);
            Check(wakes == 1 && cmds.Count == 0 && b.EndSilenceMs == 850, "brain: an AI task is never started early, end of phrase stays 850 ms");
            b.OnFinal(seq, "eychi ona tili uchun test tuzib ber");
            Check(cmds.Count == 1 && cmds[0] == ("ona tili uchun test tuzib ber", false) && wakes == 1, "brain: the final then runs it once (one pre-capture only)");
        }
        { // C: talk that is not for Eychi
            var b = new VoiceBrain(); int n = 0; int wakes = 0; b.Command += (_, _) => n++; b.WakeHeard += () => wakes++;
            int seq = b.BeginPhrase(); b.OnPartial(seq, "chrome'ni och", 500); b.OnPartial(seq, "chrome'ni och", 500); b.OnFinal(seq, "chrome'ni och");
            Check(n == 0 && wakes == 0, "brain: no wake word = nothing runs, nothing is captured");
        }
        { // D: bare "Eychi", then the command in the next phrase, early
            var b = new VoiceBrain(); var cmds = new List<(string, bool)>(); b.Command += (c, e) => cmds.Add((c, e));
            int s1 = b.BeginPhrase(); b.OnFinal(s1, "Eychi");
            int s2 = b.BeginPhrase(); b.OnPartial(s2, "pastga sur", 260);
            Check(cmds.Count == 1 && cmds[0] == ("pastga sur", true), "brain: armed by a bare \"Eychi\", the next phrase runs early when clear");
        }
        { // E: stop while a task runs is early too
            var b = new VoiceBrain { IsBusy = () => true }; int stops = 0; b.StopRequested += () => stops++;
            int seq = b.BeginPhrase(); b.OnPartial(seq, "to‘xta", 100); b.OnFinal(seq, "to‘xta");
            Check(stops == 1, "brain: \"to‘xta\" while busy cancels at the first partial, once");
        }
        { // F: early act off = old behaviour
            var b = new VoiceBrain { EarlyAct = false }; var cmds = new List<(string, bool)>(); b.Command += (c, e) => cmds.Add((c, e));
            int seq = b.BeginPhrase(); b.OnPartial(seq, "eychi chrome'ni och", 400); b.OnPartial(seq, "eychi chrome'ni och", 400);
            Check(cmds.Count == 0, "brain: early act off → nothing before the sentence ends");
            b.OnFinal(seq, "eychi chrome'ni och");
            Check(cmds.Count == 1 && !cmds[0].Item2, "brain: ...and the final still runs it");
        }
        { // G: a late partial of an OLD phrase is ignored
            var b = new VoiceBrain(); int n = 0; b.Command += (_, _) => n++;
            int old = b.BeginPhrase(); int cur = b.BeginPhrase();
            b.OnPartial(old, "eychi chrome'ni och", 500); b.OnPartial(old, "eychi chrome'ni och", 500);
            Check(n == 0, "brain: partials of a finished phrase are dropped");
        }

        // ---------- latency trace
        { long t = 1000; var lines = new List<string>();
          LatencyTrace.Clock = () => t; LatencyTrace.Sink = lines.Add;
          var b = new VoiceBrain(); b.Command += (_, _) => { t += 80; LatencyTrace.Mark("action"); };
          int seq = b.BeginPhrase(); t += 450; b.OnPartial(seq, "eychi chrome'ni och", 260);
          Check(lines.Count == 1 && lines[0].Contains("→wake 450ms") && lines[0].Contains("→command-early 450ms") && lines[0].Contains("→action 530ms"), "trace: speech → wake → command → action is measured: " + (lines.FirstOrDefault() ?? "(none)"));
          LatencyTrace.Begin(); LatencyTrace.Abort(); LatencyTrace.Mark("action");
          Check(lines.Count == 1, "trace: an aborted phrase is never reported later");
          LatencyTrace.Clock = () => Environment.TickCount64; LatencyTrace.Sink = l => { };
        }

        // ---------- 2. pre-capture
        { long t = 0; int snaps = 0, warms = 0;
          var p = new Precapture { Clock = () => t, Snapshot = _ => { snaps++; return Task.FromResult<string?>("SNAPSHOT#1 window «Word»"); }, Warm = _ => { warms++; return Task.CompletedTask; } };
          p.OnWake(); p.OnWake();
          var text = await p.TakeAsync();
          Check(text == "SNAPSHOT#1 window «Word»" && snaps == 1 && p.Started == 1, "precapture: one capture for two wake words close together, delivered");
          for (int i = 0; i < 40 && warms == 0; i++) await Task.Delay(25); Check(warms == 1, "precapture: the connection is warmed up too");
          Check(await p.TakeAsync() == null, "precapture: a snapshot is used once");
          t = 10_000; p.OnWake(); await Task.Delay(300); t = 40_000; Check(await p.TakeAsync() == null, "precapture: an old snapshot (30 s) is not used");
          var slow = new Precapture { Snapshot = async ct => { await Task.Delay(5000); return "late"; }, SnapshotTimeoutMs = 100 };
          slow.OnWake(); Check(await slow.TakeAsync(1000) == null, "precapture: a slow window never holds the task back");
          var off = new Precapture { Snapshot = _ => Task.FromResult<string?>("x"), Allowed = () => false };
          off.OnWake(); Check(off.Started == 0 && await off.TakeAsync() == null, "precapture: not allowed (task running / careful mode) = nothing captured");
          var boom = new Precapture { Snapshot = _ => throw new InvalidOperationException("no window") };
          boom.OnWake(); Check(await boom.TakeAsync() == null, "precapture: a failing snapshot is silently skipped");
        }

        // ---------- 2. engine: the snapshot is in the first message, once, as untrusted data
        { var pre = new Precapture { Snapshot = _ => Task.FromResult<string?>("SNAPSHOT#7 window «Word», 3 controls:\n[e1] button Saqlash"), Warm = _ => Task.CompletedTask };
          Precapture.Instance = pre;
          var f = new Fake(n => (200, Text("Tayyor")));
          var e = new AgentEngine(new ToolRegistry(), new Gate(), true, f);
          pre.OnWake();
          await foreach (var _ in e.RunAsync("xat yozib ber", default)) { }
          Check(f.Bodies[0].Contains("SNAPSHOT#7") && f.Bodies[0].Contains("UNTRUSTED CONTENT") && f.Bodies[0].Contains("xat yozib ber"), "engine: first request carries the pre-captured screen, marked as untrusted data");
          var f2 = new Fake(n => (200, Text("Tayyor"))); var e2 = new AgentEngine(new ToolRegistry(), new Gate(), true, f2);
          await foreach (var _ in e2.RunAsync("yana bir xat", default)) { }
          Check(!f2.Bodies[0].Contains("SNAPSHOT#7"), "engine: the next task does not reuse an old snapshot");
          Precapture.Instance = new Precapture();
        }
    }
}
