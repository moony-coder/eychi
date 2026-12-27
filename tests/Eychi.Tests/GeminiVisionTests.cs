using System.Net;
using System.Text;
using System.Text.Json;
using Eychi.Services;

static class GeminiVisionTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) { Console.WriteLine("FAIL: " + name); Environment.ExitCode = 1; }
    }

    private sealed class MockHandler(Func<int, HttpRequestMessage, (HttpStatusCode Status, string Body)> respond) : HttpMessageHandler
    {
        public readonly List<string> Urls = new();
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri?.ToString() ?? "");
            Calls++;
            var (status, body) = respond(Calls, request);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    public static async Task Run()
    {
        // 1. TeacherAsk routes real Uzbek visual questions and leaves action commands alone
        Check(TeacherAsk.Classify("Ana bu ne?") == TeacherAsk.Kind.What, "classify: Ana bu ne -> What");
        Check(TeacherAsk.Classify("Bu nima?") == TeacherAsk.Kind.What, "classify: Bu nima -> What");
        Check(TeacherAsk.Classify("Downloadni bosaymi yoki qaysini bosayman?") == TeacherAsk.Kind.Press, "classify: bosaymi -> Press");
        Check(TeacherAsk.Classify("Premiere Pro'da morph transition qanday qilaman?") == TeacherAsk.Kind.Guide, "classify: qanday qilaman -> Guide");
        Check(TeacherAsk.Classify("How do I do a morph transition?") == TeacherAsk.Kind.Guide, "classify: how do I -> Guide");
        Check(TeacherAsk.Classify("Matnni qizil qil") == TeacherAsk.Kind.None, "classify: imperative action stays on DeepSeek");
        Check(TeacherAsk.Classify("Chrome'ni och") == TeacherAsk.Kind.None, "classify: open app stays on FastPath");

        // 2. Request body includes overview + crop + JSON instruction + no claiming actions
        var body = GeminiVision.BuildRequestBody("Bu nima?", [1, 2, 3], [4, 5, 6], "window=\"Word\"", TeacherAsk.Kind.What);
        using (var doc = JsonDocument.Parse(body))
        {
            var root = doc.RootElement;
            Check(root.GetProperty("generationConfig").GetProperty("responseMimeType").GetString() == "application/json", "request: JSON responseMimeType");
            var parts = root.GetProperty("contents")[0].GetProperty("parts");
            Check(parts.GetArrayLength() == 3, "request: overview + crop + text prompt");
            Check(parts[0].GetProperty("inline_data").GetProperty("mime_type").GetString() == "image/jpeg", "request: image 1 JPEG");
            Check(parts[1].GetProperty("inline_data").GetProperty("mime_type").GetString() == "image/jpeg", "request: image 2 crop JPEG");
            Check(parts[2].GetProperty("text").GetString()!.Contains("Bu nima?", StringComparison.Ordinal), "request: question included");
            var sys = root.GetProperty("system_instruction").GetProperty("parts")[0].GetProperty("text").GetString()!;
            Check(sys.Contains("NEVER claim you clicked", StringComparison.Ordinal), "request: forbids claiming actions");
        }

        // 3. ParseResponse parses valid JSON, clamps highlight bounds, and strips markdown fences
        var okJson = """{"candidates":[{"content":{"parts":[{"text":"{\"answer\":\"Bu Add-ins tugmasi.\",\"highlight\":{\"x\":920,\"y\":50,\"width\":120,\"height\":40,\"round\":true}}"}]}}]}""";
        var parsed = GeminiVision.ParseResponse(okJson);
        Check(parsed.Error == null && parsed.Answer == "Bu Add-ins tugmasi.", "parse: valid answer");
        Check(parsed.Highlight == new VisionHighlight(920, 50, 80, 40, true), "parse: highlight clamped to 1000 right edge");

        var fencedJson = """{"candidates":[{"content":{"parts":[{"text":"```json\n{\"answer\":\"Yaxshi\",\"highlight\":null}\n```"}]}}]}""";
        var fenced = GeminiVision.ParseResponse(fencedJson);
        Check(fenced.Answer == "Yaxshi" && fenced.Highlight == null, "parse: handles markdown fences");

        var plainText = """{"candidates":[{"content":{"parts":[{"text":"Bu oddiy matn javobi."}]}}]}""";
        var plain = GeminiVision.ParseResponse(plainText);
        Check(plain.Answer == "Bu oddiy matn javobi." && plain.Highlight == null, "parse: plain text fallback");

        // 4. CursorCropRect clamps multi-monitor bounds
        Check(GeminiVision.CursorCropRect(10, 10, 0, 0, 1920, 1080, 512) == (0, 0, 512, 512), "crop: top-left clamp");
        Check(GeminiVision.CursorCropRect(-100, 50, -1920, 0, 3840, 1080, 512) == (-356, 0, 512, 512), "crop: negative origin");

        // 5. Fallback from 503 on primary model to secondary model
        var mock = new MockHandler((call, _) => call == 1
            ? (HttpStatusCode.ServiceUnavailable, "{\"error\":{\"code\":503}}")
            : (HttpStatusCode.OK, okJson));
        var client = new GeminiVision(new HttpClient(mock));
        var ans = await client.AskAsync("Bu nima?", [1, 2, 3], null, null, TeacherAsk.Kind.What, "gemini-3.5-flash-lite", "test-key");
        Check(mock.Calls == 2 && ans.Error == null && ans.Answer == "Bu Add-ins tugmasi.", "fallback: retries secondary model on 503");
        Check(mock.Urls[0].Contains("gemini-3.5-flash-lite", StringComparison.Ordinal) && mock.Urls[1].Contains("gemini-3.8-flash", StringComparison.Ordinal), "fallback: URLs order");

        // 6. Prompt.cs forbids screenshot-to-inspect / read_file(.png) loop and Settings-for-brightness
        var prompt = Prompt.System(new System.Text.Json.Nodes.JsonObject { ["autonomy"] = "auto" });
        Check(prompt.Contains("Never use screenshot/read_file(.png)", StringComparison.Ordinal) && prompt.Contains("never open Settings for brightness", StringComparison.Ordinal) && prompt.Contains("Discard recording", StringComparison.Ordinal), "prompt: blocks screenshot loop, Settings brightness, and Discard recording");

        // 7. FastPath covers real Uzbek phrases from 2026-12-24 screen recording
        Check(FastPath.TryMatch("Ovozini 100% qil.")?.Main.Tool == "set_volume" && FastPath.TryMatch("Ovozini 100% qil.")!.Main.ArgsJson == """{"level":100}""", "fast: Ovozini 100% qil -> set_volume 100");
        Check(FastPath.TryMatch("Yorug‘likni pasaytir.")?.Main.Tool == "set_brightness" && FastPath.TryMatch("Yorug‘likni pasaytir.")!.Main.ArgsJson == """{"delta":-20}""", "fast: Yorug'likni pasaytir -> set_brightness -20");
        Check(FastPath.TryMatch("Yorug‘likni 40% qil")?.Main.Tool == "set_brightness" && FastPath.TryMatch("Yorug‘likni 40% qil")!.Main.ArgsJson == """{"level":40}""", "fast: Yorug'likni 40% qil -> set_brightness 40");
        Check(FastPath.TryMatch("Qorong‘i rejim")?.Main.Tool == "system_control", "fast: dark mode -> system_control");
        Check(FastPath.TryMatch("Batareya necha foiz?")?.Main.Tool == "system_control", "fast: battery -> system_control");

        // 8. DoneCheck catches lying about likes/volume with 0 tools
        Check(DoneCheck.Check("Layk olib tashlandi — yurak yana bo‘sh.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches lying about unlike");
        Check(DoneCheck.Check("Ovoz 100% ga qo‘yildi.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches lying about volume 100%");
        Check(DoneCheck.Check("Layk bosildi.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches lying about like");
        Check(DoneCheck.Check("Ovoz 100% ga qo‘yildi.", [("set_volume", "{}", "OK. Changed")]) == DoneCheck.Doubt.None, "doneCheck: accepts real tool OK");

        // 9. TreeModel drops overlapping text label over clickable button and tags bottom edit boxes
        var book = new RefBook();
        var shaped = TreeModel.Shape([
            new RawControl("button", "like this video", 1300, 440, 32, 32, true, false, null),
            new RawControl("text", "475 likes", 1302, 444, 28, 20, true, false, null),
            new RawControl("edit", "Write a message", 900, 900, 400, 40, true, false, null),
            new RawControl("edit", "Search", 200, 60, 260, 34, true, false, null)
        ], book, null, 20);
        Check(!shaped.Any(s => s.Name == "475 likes"), "tree: drops duplicate text over button");
        Check(shaped.First(s => s.Name == "Write a message").Line().Contains("(bottom)"), "tree: marks bottom chat box");
        Check(shaped.First(s => s.Name == "Search").Line().Contains("(top)"), "tree: marks top search box");

        // 10. System tools execute cleanly against fakes
        int br = 80;
        var brReg = new ToolRegistry();
        BrightnessTool.Register(brReg, new FakeBrightness(() => br, v => br = v));
        var brRes = await brReg.Find("set_brightness")!.Run(JsonDocument.Parse("""{"delta":-20}""").RootElement, new ToolContext { Gate = new FakeGate(), OutputFolder = ".", Ct = default });
        Check(br == 60 && brRes.Contains("60%"), "brightness: relative delta works and verifies");

        // 11. Regressions from 2026-12-24 11:17 screen recording
        Check(FastPath.TryMatch("Ovozni balandlattir.")?.Main.Tool == "set_volume" && FastPath.TryMatch("Ovozni balandlattir.")!.Main.ArgsJson == """{"delta":15}""", "fast: Ovozni balandlattir -> set_volume +15");
        Check(FastPath.TryMatch("Videoni to‘xtat.")?.Main.Tool == "press_keys" && FastPath.TryMatch("Videoni to‘xtat.")!.Main.ArgsJson == """{"keys":"playpause"}""", "fast: Videoni to‘xtat -> playpause");
        Check(FastPath.TryMatch("Musiqa. Videoni to‘xtat.")?.Main.Tool == "press_keys", "fast: Musiqa. Videoni to‘xtat -> playpause");
        Check(FastPath.TryFollowUp("100% qil.", "set_volume")?.Main.Tool == "set_volume" && FastPath.TryFollowUp("100% qil.", "set_volume")!.Main.ArgsJson == """{"level":100}""", "followup: 100% qil -> set_volume 100");
        Check(FastPath.TryFollowUp("0% qil.", "set_brightness")?.Main.Tool == "set_brightness" && FastPath.TryFollowUp("0% qil.", "set_brightness")!.Main.ArgsJson == """{"level":0}""", "followup: 0% qil -> set_brightness 0");
        Check(FastPath.TryFollowUp("100% qilin.", "set_brightness")?.Main.Tool == "set_brightness" && FastPath.TryFollowUp("100% qilin.", "set_brightness")!.Main.ArgsJson == """{"level":100}""", "followup: 100% qilin -> set_brightness 100");
        Check(FastPath.TryFollowUp("100% qil.", null) == null, "followup: ignored without prior hw tool");
        Check(DoneCheck.Check("Video to‘xtatildi.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches Video to‘xtatildi with 0 tools");
        Check(DoneCheck.Check("Videoni to‘xtatdim.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches Videoni to‘xtatdim with 0 tools");
        Check(DoneCheck.Check("Ovozni balandlatdim.", []) == DoneCheck.Doubt.NothingDone, "doneCheck: catches Ovozni balandlatdim with 0 tools");
        var ytBook = new RefBook();
        var ytShaped = TreeModel.Shape([
            new RawControl("button", "Search", 1275, 143, 97, 60, true, false, null),
            new RawControl("dropdown", "Search", 496, 155, 738, 36, true, false, null)
        ], ytBook, null, 10);
        Check(ytShaped[0].Role == "dropdown" && ytShaped[1].Role == "button", "tree: YouTube Search ComboBox sorts before taller magnifying-glass Button");
        Check(prompt.Contains("YouTube open: press '/'", StringComparison.Ordinal), "prompt: includes YouTube '/' search shortcut");

        Console.WriteLine("PASS GeminiVisionTests");
    }

    private sealed class FakeBrightness(Func<int> get, Action<int> set) : IBrightness
    {
        public int Level { get => get(); set => set(value); }
    }

    private sealed class FakeGate : IUserGate
    {
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true);
    }
}
