using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Services;
using Eychi.Models;

public static class VoiceTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class NoAi : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Calls++;
            var body = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = "AI javobi" } }) }.ToJsonString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static string? Tool(string s) => FastPath.TryMatch(s)?.Main.Tool;
    static string? Arg0(string s) { var p = FastPath.TryMatch(s); return p == null ? null : JsonNode.Parse(p.Main.ArgsJson)!.AsObject().First().Value!.GetValue<string>(); }

    static short[] Tone(double seconds, double amp, double hz = 300, int seed = 1)
    {
        var rnd = new Random(seed); var a = new short[(int)(seconds * 16000)];
        for (int i = 0; i < a.Length; i++) a[i] = (short)(amp * Math.Sin(2 * Math.PI * hz * i / 16000) * (0.6 + 0.4 * Math.Sin(i / 900.0)) + rnd.Next(-30, 31));
        return a;
    }
    static short[] Quiet(double seconds, int seed = 2) { var rnd = new Random(seed); var a = new short[(int)(seconds * 16000)]; for (int i = 0; i < a.Length; i++) a[i] = (short)rnd.Next(-60, 61); return a; }
    static short[] Cat(params short[][] parts) => parts.SelectMany(p => p).ToArray();
    static List<short[]> Run(VoiceSegmenter v, short[] audio, int chunk = 777) { var all = new List<short[]>(); for (int i = 0; i < audio.Length; i += chunk) all.AddRange(v.Feed(audio.AsSpan(i, Math.Min(chunk, audio.Length - i)))); return all; }

    public static async Task Run()
    {
        // ---- fast path
        Check(Tool("Chrome'ni och") == "launch_app" && Arg0("Chrome'ni och") == "Chrome", "fast: Chrome'ni och -> launch Chrome");
        Check(Arg0("chromeni ochib ber") == "Chrome", "fast: chromeni ochib ber");
        Check(Arg0("hisoblagichni och") == "Calculator" && Arg0("калькулятор открой") == "Calculator", "fast: Calculator (Uzbek and Russian)");
        Check(Arg0("открой хром") == "Chrome" && Arg0("открой блокнот") == "Notepad", "fast: Russian words");
        Check(Arg0("open the calculator please") == "Calculator" && Arg0("Open Notepad") == "Notepad", "fast: English");
        Check(Arg0("google chrome och") == "Chrome" && Arg0("power point och") == "PowerPoint", "fast: two-word names");
        Check(Tool("youtube och") == "open_item" && Arg0("youtube och") == "https://www.youtube.com", "fast: website -> open_item");
        Check(Tool("Youtubedan och.") == "open_item" && Arg0("Youtubedan och.") == "https://www.youtube.com", "fast: Youtubedan och -> open_item");
        Check(Tool("Ovozni 100% qil.") == "set_volume" && FastPath.TryMatch("Ovozni 100% qil.")?.Main.ArgsJson == """{"level":100}""", "fast: Ovozni 100% qil -> set_volume 100");
        Check(Tool("Ovozni 50 qil") == "set_volume" && FastPath.TryMatch("Ovozni 50 qil")?.Main.ArgsJson == """{"level":50}""", "fast: Ovozni 50 qil -> set_volume 50");
        Check(Tool("Notepad'ni yop") == "close_app" && Arg0("Notepad'ni yop") == "Notepad", "fast: close");
        Check(Tool("Youtubeni yop.") == "close_tab" && Arg0("Youtubeni yop.") == "YouTube", "fast: close YouTube site");
        Check(Tool("yutubni yop") == "close_tab" && Arg0("yutubni yop") == "YouTube", "fast: close yutub alias");
        Check(Tool("закрой ютуб") == "close_tab" && Arg0("закрой ютуб") == "YouTube", "fast: close YouTube (Russian)");
        Check(!FastPath.TryMatch("Youtubeni yop.")!.EarlySafe, "NOT early-safe: closing a site");
        Check(Tool("Chrome'ni och va YouTube'da Ronaldo ni qidir") == null, "fast: several parts -> AI");
        Check(Tool("Chrome och, keyin Word och") == null, "fast: comma -> AI");
        Check(Tool("3-sinf uchun test yarat") == null && Tool("Ona tili haqida taqdimot och") == null, "fast: not a plain open -> AI");
        Check(Tool("och") == null && Tool("hello") == null && Tool("") == null, "fast: nothing to open -> AI");
        Check(Tool("tarixnomani och") == null, "fast: unknown name -> AI"); // stage 33: "fayllarni och" is now a known place (file manager)
        Check(Tool("Chrome'ni och yop") == null, "fast: both verbs -> AI");
        Check(Tool(new string('x', 80)) == null, "fast: long text -> AI");
        // Part 3: real tasks.jsonl AI-path additions + strict negative cases
        Check(Tool("yetibni och.") == "open_item" && Arg0("yetibni och.") == "https://www.youtube.com", "fast p3: yetibni och -> YouTube");
        Check(Tool("yutibni och") == "open_item" && Arg0("yutibni och") == "https://www.youtube.com", "fast p3: yutibni och -> YouTube");
        Check(Tool("youtube tebini yop.") == "close_tab" && Arg0("youtube tebini yop.") == "YouTube" && !FastPath.TryMatch("youtube tebini yop.")!.EarlySafe, "fast p3: youtube tebini yop -> close_tab YouTube (not early-safe)");
        Check(Tool("telegram web tabini yop") == "close_tab" && Arg0("telegram web tabini yop") == "Telegram", "fast p3: telegram web tabini yop -> close_tab Telegram");
        Check(Tool("chrome tabini yop") == null, "fast p3 negative: chrome tabini yop must NOT close_app Chrome");
        Check(Tool("ovozning 100% qil.") == "set_volume" && FastPath.TryMatch("ovozning 100% qil.")!.Main.ArgsJson == """{"level":100}""", "fast p3: ovozning 100% qil -> set_volume 100");
        Check(Tool("yorug‘ligingni pasaytir.") == "set_brightness" && FastPath.TryMatch("yorug‘ligingni pasaytir.")!.Main.ArgsJson == """{"delta":-20}""", "fast p3: yorug‘ligingni pasaytir -> set_brightness -20");
        Check(Tool("yorug‘lik 5%.") == "set_brightness" && FastPath.TryMatch("yorug‘lik 5%.")!.Main.ArgsJson == """{"level":5}""", "fast p3: yorug‘lik 5% -> set_brightness 5");
        Check(FastPath.TryMatch("katta qil.")?.Main.Tool == "system_control" && Arg0("katta qil.") == "maximize_window", "fast p3: katta qil -> maximize_window");
        Check(FastPath.TryMatch("oynani maydaroq qilgin-da.")?.Main.Tool == "system_control" && Arg0("oynani maydaroq qilgin-da.") == "smaller_window", "fast p3: oynani maydaroq qilgin-da -> smaller_window");
        string? KeysOf(string s) { var p = FastPath.TryMatch(s); return p?.Main.Tool == "press_keys" ? JsonNode.Parse(p.Main.ArgsJson)!["keys"]!.GetValue<string>() : null; }
        Check(KeysOf("ijro et.") == "playpause" && !FastPath.TryMatch("ijro et.")!.EarlySafe, "fast p3: ijro et -> playpause (not early-safe)");
        Check(KeysOf("qayta bajar") == "ctrl+y" && !FastPath.TryMatch("qayta bajar")!.EarlySafe, "fast p3: qayta bajar -> ctrl+y (not early-safe)");
        Check(KeysOf("yopilgan tabni och") == "ctrl+shift+t" && !FastPath.TryMatch("yopilgan tabni och")!.EarlySafe, "fast p3: yopilgan tabni och -> ctrl+shift+t (not early-safe)");
        Check(FastPath.TryFollowUp("70% qilib.", "set_brightness")?.Main.ArgsJson == """{"level":70}""", "fast p3: follow-up 70% qilib -> set_brightness 70");
        Check(Tool("xabarni yubor") == null && Tool("sinov faylini o‘chir") == null && Tool("ronaldu deb yoz.") == null, "fast p3 negative: send/delete/write never hit FastPath");
        Check(Tool("shriftni katta qil") == null && Tool("ovozning balandligi qanday?") == null && Tool("yetib yoz") == null && Tool("qayta") == null && Tool("videoni qayta") == null, "fast p3 negative: similar phrases go to AI");
        Check(FastPath.TryMatchAll("xabarni yubor va chrome'ni och") == null && FastPath.TryMatchAll("faylni och va o‘chir") == null, "fast p3 negative: mixed multi-step with send/delete goes to AI");

        // ---- wake word
        (bool heard, string cmd) W(string t) { var r = WakeWord.Detect(t); return (r.Heard, r.Command); }
        Check(W("Eychi, Chrome'ni och") == (true, "Chrome'ni och"), "wake: Eychi, command");
        Check(W("Eychi") == (true, ""), "wake: only the name");
        foreach (var v in new[] { "Eichi chrome och", "Aychi chrome och", "Ейчи chrome och", "Эйчи chrome och", "эйчи, chrome och", "Ey chi chrome och", "Ay chi, chrome och", "hey Eychi chrome och", "Hey, Eychi chrome och", "Eychy chrome och", "Eychii chrome och", "Eyçi chrome och", "Hey, Eyçi chrome och", "Ey çi chrome och" })
            Check(W(v).heard && W(v).cmd == "chrome och", "wake: variant «" + v + "»");
        Check(!W("Bu Eychi juda yaxshi dastur").heard, "wake: talking ABOUT Eychi does not trigger");
        Check(!W("uyning ichi juda katta").heard && !W("ichi").heard, "wake: Uzbek 'ichi' (inside) does not trigger");
        Check(!W("Chrome'ni och").heard && !W("salom hammaga").heard && !W("").heard, "wake: ordinary speech does not trigger");
        Check(!W("eychilar keldi").heard, "wake: other words that only start alike do not trigger");
        Check(WakeWord.IsStop("stop") && WakeWord.IsStop("To‘xta") && WakeWord.IsStop("Eychi, stop") && WakeWord.IsStop("bekor qil") && WakeWord.IsStop("Стоп."), "stop words");
        Check(!WakeWord.IsStop("stop motion animatsiya yarat") && !WakeWord.IsStop("Chrome och"), "stop: only when it is the whole phrase");

        // ---- voice segmenter
        var seg = new VoiceSegmenter();
        var onlyNoise = Run(seg, Quiet(4));
        Check(onlyNoise.Count == 0 && seg.Level < 0.05, "segmenter: room noise alone gives no phrase");
        seg = new VoiceSegmenter();
        var one = Run(seg, Cat(Quiet(1.0), Tone(1.2, 6000), Quiet(1.5)));
        Check(one.Count == 1, $"segmenter: one phrase found ({one.Count})");
        if (one.Count == 1) { double sec = one[0].Length / 16000.0; Check(sec is > 1.2 and < 2.4, $"segmenter: phrase length plausible ({sec:F2}s)"); }
        seg = new VoiceSegmenter();
        var two = Run(seg, Cat(Quiet(0.8), Tone(1.0, 5000), Quiet(1.2), Tone(0.9, 7000, 420), Quiet(1.2)));
        Check(two.Count == 2, $"segmenter: two phrases split by a pause ({two.Count})");
        seg = new VoiceSegmenter();
        Check(Run(seg, Cat(Quiet(1), Tone(0.06, 9000), Quiet(1.5))).Count == 0, "segmenter: a 60 ms click is ignored");
        seg = new VoiceSegmenter();
        var shortPause = Run(seg, Cat(Quiet(0.8), Tone(0.8, 5000), Quiet(0.3), Tone(0.8, 5000), Quiet(1.2)));
        Check(shortPause.Count == 1, $"segmenter: a short pause inside a sentence does not split it ({shortPause.Count})");
        seg = new VoiceSegmenter();
        var longSpeech = Run(seg, Cat(Quiet(0.5), Tone(30, 5000), Quiet(1.2)));
        Check(longSpeech.Count >= 2 && longSpeech.All(p => p.Length / 16000.0 <= 20.6), $"segmenter: endless speech is cut into pieces ({longSpeech.Count})");
        seg = new VoiceSegmenter();
        Run(seg, Cat(Quiet(1), Tone(0.5, 8000)));
        Check(seg.Level > 0.3 && seg.InSpeech, $"segmenter: level rises while speaking ({seg.Level:F2})");
        seg = new VoiceSegmenter();
        Run(seg, Cat(Quiet(3), Tone(0.3, 600)));
        Check(seg.NoiseFloor < 200, "segmenter: noise floor stays low in a quiet room");
        seg = new VoiceSegmenter();
        var loudRoom = Run(seg, Cat(Tone(60, 1500, 90, 5), Quiet(2)));
        Check(loudRoom.Count <= 4, $"segmenter: a room that is loud for a minute does not flood recognition ({loudRoom.Count} phrases)");
        var afterHum = Run(seg, Cat(Quiet(8), Tone(1.2, 9000), Quiet(1.5)));
        Check(afterHum.Count == 1, $"segmenter: still hears real speech after the hum stopped ({afterHum.Count})");
        var wav = VoiceSegmenter.ToWav(new short[16000]);
        Check(Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && Encoding.ASCII.GetString(wav, 8, 4) == "WAVE" && BitConverter.ToInt32(wav, 24) == 16000 && wav.Length == 44 + 32000 && BitConverter.ToInt32(wav, 40) == 32000, "wav: valid 16 kHz mono header");

        // ---- pointer speed
        PointerMotion.Speed = 1; int normal = PointerMotion.DurationMs(800);
        PointerMotion.Speed = 2.5; int fast = PointerMotion.DurationMs(800);
        PointerMotion.Speed = 1;
        Check(fast < normal / 2 && fast > 40, $"pointer: fast mode is much quicker ({normal} ms -> {fast} ms)");
        Check(PointerMotion.DurationMs(800) == normal && PointerMotion.DurationMs(1) == 0, "pointer: normal speed unchanged");

        // ---- engine: the fast path never calls the AI
        var launched = new List<string>();
        var reg = new ToolRegistry();
        reg.Add(new ToolDef("launch_app", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "l", (a, ctx) => { launched.Add(a.Str("name")); return Task.FromResult("OK. Launched."); }));
        reg.Add(new ToolDef("wait_for_window", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "w", (a, ctx) => Task.FromResult("OK. Window ready.")));
        var ai = new NoAi();
        var eng = new AgentEngine(reg, new Gate(), true, ai);
        var list = new List<TaskProgress>(); await foreach (var p in eng.RunAsync("Chrome'ni och", default)) list.Add(p);
        Check(ai.Calls == 0 && launched.SequenceEqual(["Chrome"]) && list.Last().Kind == ProgressKind.Done && list.Last().Detail.Contains("ochildi"), "engine: 'Chrome'ni och' done without any AI request");

        var reg2 = new ToolRegistry();
        reg2.Add(new ToolDef("launch_app", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "l", (a, ctx) => Task.FromResult("OK. Launched.")));
        reg2.Add(new ToolDef("wait_for_window", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "w", (a, ctx) => throw new ToolException("no window")));
        var eng2 = new AgentEngine(reg2, new Gate(), true, new NoAi());
        var l2 = new List<TaskProgress>(); await foreach (var p in eng2.RunAsync("Word och", default)) l2.Add(p);
        Check(l2.Last().Kind == ProgressKind.Done && l2.Last().Detail.Contains("tekshira olmadim"), "engine: window never seen -> honest wording, not a false 'opened'");

        var reg3 = new ToolRegistry();
        reg3.Add(new ToolDef("launch_app", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "l", (a, ctx) => throw new ToolException("No installed app matches")));
        var ai3 = new NoAi(); var eng3 = new AgentEngine(reg3, new Gate(), true, ai3);
        var l3 = new List<TaskProgress>(); await foreach (var p in eng3.RunAsync("Word och", default)) l3.Add(p);
        Check(ai3.Calls == 1 && l3.Last().Detail == "AI javobi", "engine: fast path fails -> the AI takes over");

        var ai4 = new NoAi(); var eng4 = new AgentEngine(reg, new Gate(), true, ai4);
        var l4 = new List<TaskProgress>(); await foreach (var p in eng4.RunAsync("Chrome och va keyin Word och", default)) l4.Add(p);
        Check(ai4.Calls == 1, "engine: a two-part request is not taken by the fast path");
    }
}
