using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

public static class DeepSeekTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Fake(Func<int, (int, string)> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new(); public readonly List<string> Urls = new(); public string Auth = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Bodies.Add(await req.Content!.ReadAsStringAsync(ct)); Urls.Add(req.RequestUri!.ToString()); Auth = req.Headers.Authorization?.ToString() ?? "";
            var (code, body) = script(Bodies.Count);
            return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
    static string Ok(string text, JsonObject? usage = null) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = text } }), ["usage"] = usage }.ToJsonString();
    static string Call(string tool) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c" + Guid.NewGuid().ToString("N"), ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = "{}" } }) } }) }.ToJsonString();
    static async Task<List<TaskProgress>> Run(AgentEngine e, string text) { var l = new List<TaskProgress>(); await foreach (var p in e.RunAsync(text, default)) l.Add(p); return l; }

    public static async Task Run()
    {
        var reg = ToolRegistry.Standard();
        var f = new Fake(_ => (200, Ok("Tayyor")));
        await Run(new AgentEngine(reg, new Gate(), true, f), "salom");
        var body = JsonNode.Parse(f.Bodies[0])!;
        Check(f.Urls[0] == DeepSeek.Url && f.Auth == "Bearer test-key", "direct: the app calls DeepSeek itself, with the key");
        Check(body["model"]!.GetValue<string>() == "deepseek-flash", "direct: deepseek-flash");
        Check(body["thinking"]!["type"]!.GetValue<string>() == "disabled", "cost: thinking is switched off");
        var system = body["messages"]![0]!["content"]!.GetValue<string>();
        Check(system.Length < 3200, $"cost: instructions are short ({system.Length} chars, were about 12300)");
        Check(body["tools"]!.AsArray().All(t => t!["function"]!["description"]!.GetValue<string>().Length <= Prompt.ToolTextMax + 1), "cost: tool descriptions are capped");
        foreach (var g in new[] { "", "screen", "web", "office" })
        {
            var set = g.Length == 0 ? new HashSet<string>() : new HashSet<string> { g };
            Console.WriteLine($"     size [{g}] tools {Prompt.Compact(reg.Schema(set)).ToJsonString().Length} chars");
        }

        // the start of each request is identical to the previous one: DeepSeek bills that part at the cache price
        var think = new ToolRegistry().Add(new ToolDef("step", "s", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "s", (a, c) => Task.FromResult("OK " + new string('z', 500))));
        var fp = new Fake(n => (200, n < 6 ? Call("step") : Ok("Tayyor")));
        await Run(new AgentEngine(think, new Gate(), true, fp), "ish qil");
        bool prefix = true;
        for (int i = 1; i < fp.Bodies.Count; i++)
        {
            var a = JsonNode.Parse(fp.Bodies[i - 1])!["messages"]!.AsArray(); var b = JsonNode.Parse(fp.Bodies[i])!["messages"]!.AsArray();
            prefix &= b.Count > a.Count && a.Select((m, k) => m!.ToJsonString() == b[k]!.ToJsonString()).All(x => x);
        }
        Check(prefix, "cost: each request only appends to the previous one (cache hit)");

        // errors
        var f401 = new Fake(_ => (401, "{}"));
        var r = await Run(new AgentEngine(new ToolRegistry(), new Gate(), true, f401), "x");
        Check(f401.Bodies.Count == 1 && r.Last().Detail.Contains("kaliti"), "errors: wrong key is reported at once");
        var f503 = new Fake(n => n < 3 ? (503, "busy") : (200, Ok("Bo‘ldi")));
        r = await Run(new AgentEngine(new ToolRegistry(), new Gate(), true, f503), "x");
        Check(f503.Bodies.Count == 3 && r.Last().Detail == "Bo‘ldi" && f503.Bodies.All(b => b.Contains("deepseek-flash")), "errors: busy server is retried on the same model, no backup");

        // money
        var sunday = new DateTime(2026, 12, 20, 7, 0, 0, DateTimeKind.Utc); var monday = sunday.AddDays(1);
        Check(!CostMeter.IsPeak(sunday) && CostMeter.IsPeak(monday) && !CostMeter.IsPeak(monday.AddHours(4)), "cost: peak hours are weekday 01-04 and 06-10 UTC");
        Check(Math.Abs(CostMeter.Price(1_000_000, 1_000_000, 1_000_000, sunday) - 0.753) < 1e-9 && Math.Abs(CostMeter.Price(0, 0, 1_000_000, monday) - 1.2) < 1e-9, "cost: prices");
        var before = CostMeter.Load().Total;
        await Run(new AgentEngine(new ToolRegistry(), new Gate(), true, new Fake(_ => (200, Ok("ok", new JsonObject { ["prompt_cache_hit_tokens"] = 1000, ["prompt_cache_miss_tokens"] = 2000, ["completion_tokens"] = 100 })))), "x");
        Check(CostMeter.Load().Total > before, "cost: real usage is added to the meter");
        CostMeter.Add(1.0);
        Environment.SetEnvironmentVariable("EYCHI_DAILY_USD", "0.5");
        var fl = new Fake(_ => (200, Ok("x")));
        r = await Run(new AgentEngine(new ToolRegistry(), new Gate(), true, fl), "x");
        Check(fl.Bodies.Count == 0 && r.Last().Detail == Strings.BudgetReached, "cost: over the daily limit nothing is sent");
        Environment.SetEnvironmentVariable("EYCHI_DAILY_USD", "0");

        // wake word
        Check(WakeWord.Detect("echi chrome och") is { Heard: true, Command: "chrome och" } && WakeWord.Detect("hey chi chrome och").Heard, "wake: more spellings");
        Check(!WakeWord.Detect("qaychi olib kel").Heard, "wake: 'qaychi' (scissors) no longer wakes Eychi");
        Check(!WakeWord.Detect("eshchi chrome och").Heard || WakeWord.NearMiss("eshchi chrome och") == null, "wake: near miss only for phrases that did not wake");
        WakeWord.SetExtra(["ejji"]);
        Check(WakeWord.Detect("ejji chrome och").Heard, "wake: personal spelling from wake.txt");
        WakeWord.SetExtra([]);

        var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        var brain = new VoiceBrain { Now = () => now, EarlyAct = false }; var got = new List<string>(); brain.Command += (c, _) => got.Add(c);
        brain.OnFinal(brain.BeginPhrase(), "eychi");
        now = now.AddSeconds(5); int seq = brain.BeginPhrase(); now = now.AddSeconds(6); // a long command, still being spoken when the wait ends
        brain.OnFinal(seq, "ona tili uchun test tuzib ber");
        Check(got.Count == 1, "wake: a long command after 'Eychi' is no longer lost");

        // a short, quiet "Eychi" is heard by the segmenter
        short[] Sound(double sec, int amp) => Enumerable.Range(0, (int)(sec * 16000)).Select(i => (short)(amp * Math.Sin(i * 2 * Math.PI * 300 / 16000))).ToArray();
        var seg = new VoiceSegmenter();
        var phrases = seg.Feed(Sound(1, 40).Concat(Sound(0.25, 600)).Concat(Sound(1.2, 40)).ToArray());
        Check(phrases.Count == 1, "wake: a 250 ms quiet word is no longer thrown away");

        var pcm = new[] { 0.05f, -0.1f }; AudioGain.Normalize(pcm);
        Check(Math.Abs(pcm[1] + 0.6f) < 1e-5, "audio: a quiet phrase is brought up to a normal level");
        var silence = new[] { 0.001f }; AudioGain.Normalize(silence);
        Check(silence[0] == 0.001f, "audio: silence is not amplified");
    }
}

public static class SteerTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Fake(Func<int, string> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Bodies.Add(await req.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(script(Bodies.Count), Encoding.UTF8, "application/json") };
        }
    }
    static string Ok(string text) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = text } }) }.ToJsonString();

    public static async Task Run()
    {
        AgentEngine? engine = null;
        var f = new Fake(n => { if (n == 1) engine!.Steer("sarlavhani qalin qil"); return Ok(n == 1 ? "Tayyor" : "Qalin qildim"); });
        engine = new AgentEngine(new ToolRegistry(), new Gate(), true, f);
        var last = "";
        await foreach (var p in engine.RunAsync("hujjat yoz", default)) last = p.Detail;
        Check(f.Bodies.Count == 2 && f.Bodies[1].Contains("sarlavhani qalin qil") && last == "Qalin qildim", "steer: words added during a task reach the AI before it finishes");

        bool busy = true;
        var brain = new VoiceBrain { IsBusy = () => busy }; var added = new List<string>(); int stops = 0;
        brain.Steer += added.Add; brain.StopRequested += () => stops++;
        brain.TaskChanged(true);
        brain.OnFinal(brain.BeginPhrase(), "bolalar jim o‘tiringlar");
        Check(added.Count == 0, "steer: talk in the room does not change a running task");
        brain.OnFinal(brain.BeginPhrase(), "Eychi, shriftni kattalashtir");
        brain.OnFinal(brain.BeginPhrase(), "Eychi");
        brain.TaskChanged(true); // the pill reports the next step of the same task
        brain.OnFinal(brain.BeginPhrase(), "va saqla");
        brain.OnFinal(brain.BeginPhrase(), "Eychi stop");
        Check(string.Join("|", added) == "shriftni kattalashtir|va saqla" && stops == 1, "steer: with the name (or right after it); stop still stops");

        foreach (var (said, needle) in new[] { ("ovozni ko‘tar", "\"delta\":15"), ("ovozni pasaytir", "\"delta\":-15"), ("pauza", "playpause"), ("oynani almashtir", "alt+tab"), ("pastroq", "pagedown") })
            Check(FastPath.TryMatch(said) is { } p && (p.Main.ArgsJson.Contains(needle.Replace("+", "\\u002B")) || p.Main.ArgsJson.Contains(needle)), $"instant: «{said}» -> {needle}, no AI cost");
    }
}
