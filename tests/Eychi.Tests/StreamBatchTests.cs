using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

/// <summary>Stage 28: streaming replies (SSE accumulator, router, wire format, engine) and the batch tool.</summary>
public static class StreamBatchTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }

    // ───────────── helpers: a response body that arrives in pieces (optionally slowly, optionally breaking) ─────────────
    sealed class ChunkStream(IAsyncEnumerable<string> chunks) : Stream
    {
        readonly IAsyncEnumerator<string> _e = chunks.GetAsyncEnumerator();
        byte[] _buf = []; int _pos;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        public override int Read(byte[] b, int o, int c) => ReadAsync(b.AsMemory(o, c)).AsTask().GetAwaiter().GetResult();
        public override async ValueTask<int> ReadAsync(Memory<byte> dest, CancellationToken ct = default)
        {
            while (_pos >= _buf.Length) { if (!await _e.MoveNextAsync()) return 0; _buf = Encoding.UTF8.GetBytes(_e.Current); _pos = 0; }
            int n = Math.Min(dest.Length, _buf.Length - _pos); _buf.AsMemory(_pos, n).CopyTo(dest); _pos += n; return n;
        }
    }
    static async IAsyncEnumerable<string> Pieces(string[] parts, int delayMs = 0, bool breakAfter = false, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var p in parts) { if (delayMs > 0) await Task.Delay(delayMs, ct); yield return p; }
        if (breakAfter) throw new IOException("connection reset");
    }
    static HttpResponseMessage Sse(string[] parts, int delayMs = 0, bool breakAfter = false)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ChunkStream(Pieces(parts, delayMs, breakAfter))) };
        r.Content.Headers.ContentType = new("text/event-stream");
        return r;
    }
    static HttpResponseMessage Ndjson(string[] lines, int delayMs = 0)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ChunkStream(Pieces(lines.Select(l => l + "\n").ToArray(), delayMs))) };
        r.Content.Headers.ContentType = new("application/x-ndjson");
        return r;
    }
    static HttpResponseMessage Json(int code, string body) => new((HttpStatusCode)code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // OpenAI-style chunks
    static string Chunk(string? content = null, string? finish = null, JsonArray? toolCalls = null, JsonObject? usage = null)
    {
        var delta = new JsonObject(); if (content != null) delta["content"] = content; if (toolCalls != null) delta["tool_calls"] = toolCalls;
        var o = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = finish }) };
        if (usage != null) o["usage"] = usage;
        return "data: " + o.ToJsonString() + "\n\n";
    }
    static JsonObject TC(string? id, string? name, string? args, int? index = null)
    {
        var fn = new JsonObject(); if (name != null) fn["name"] = name; if (args != null) fn["arguments"] = args;
        var o = new JsonObject(); if (index != null) o["index"] = index; if (id != null) o["id"] = id; o["type"] = "function"; o["function"] = fn; return o;
    }
    const string DoneLine = "data: [DONE]\n\n";

    static JsonNode Parse(string s) => JsonNode.Parse(s)!;
    static JsonObject Msg(SseAccumulator a) => (JsonObject)Parse(a.ToResponseJson())["choices"]![0]!["message"]!;

    // ───────────── the router with a fake streaming AI ─────────────
    sealed class FakeAi(Func<int, string, HttpResponseMessage> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = await req.Content!.ReadAsStringAsync(ct); Bodies.Add(body);
            return script(Bodies.Count, JsonNode.Parse(body)!["model"]!.GetValue<string>());
        }
    }
    // ───────────── the agent engine with a fake backend ─────────────
    sealed class FakeBackend(Func<int, HttpResponseMessage> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) { Bodies.Add(await req.Content!.ReadAsStringAsync(ct)); return script(Bodies.Count); }
    }
    static async Task<List<TaskProgress>> RunEngine(AgentEngine e, string text) { var l = new List<TaskProgress>(); await foreach (var p in e.RunAsync(text, default)) l.Add(p); return l; }
    static string ReplyJson(string? content, params (string id, string tool, string args)[] calls)
    {
        var m = new JsonObject { ["content"] = content };
        if (calls.Length > 0) m["tool_calls"] = new JsonArray(calls.Select(x => (JsonNode)new JsonObject { ["id"] = x.id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = x.tool, ["arguments"] = x.args } }).ToArray());
        return new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = m }) }.ToJsonString();
    }

    public static async Task Run()
    {
        Accumulator();
        await EngineStreaming();
        await Batch();
    }

    // ═════════════════════════ SseAccumulator ═════════════════════════
    static void Accumulator()
    {
        // plain text in pieces
        var a = new SseAccumulator(); var got = new List<string>();
        foreach (var line in (Chunk("Sal") + Chunk("om, ") + ": keep-alive\n\n" + Chunk("dunyo", "stop") + DoneLine).Split('\n')) { var p = a.Feed(line); if (p != null) got.Add(p); }
        Check(string.Join("|", got) == "Sal|om, |dunyo", "sse: text pieces come out in order, comments and blank lines ignored");
        Check(a.Done && a.Text == "Salom, dunyo" && (string?)Msg(a)["content"] == "Salom, dunyo" && (string?)Parse(a.ToResponseJson())["choices"]![0]!["finish_reason"] == "stop", "sse: assembled message, finish_reason, [DONE]");

        // an OpenAI tool call whose arguments arrive in pieces
        a = new SseAccumulator();
        a.Feed(Chunk(toolCalls: new JsonArray(TC("call_1", "act", "", 0))).Trim());
        a.Feed(Chunk(toolCalls: new JsonArray(TC(null, null, "{\"ref\":", 0))).Trim());
        a.Feed(Chunk(toolCalls: new JsonArray(TC(null, null, "\"e12\"}", 0)), finish: "tool_calls").Trim());
        var m = Msg(a); var tcs = (JsonArray)m["tool_calls"]!;
        Check(tcs.Count == 1 && (string?)tcs[0]!["id"] == "call_1" && (string?)tcs[0]!["function"]!["name"] == "act" && (string?)tcs[0]!["function"]!["arguments"] == "{\"ref\":\"e12\"}" && m["content"] == null, "sse: one tool call, arguments joined from three pieces");

        // Gemini compatibility quirk: no index, whole calls, empty ids
        a = new SseAccumulator();
        a.Feed(Chunk(toolCalls: new JsonArray(TC("", "press_keys", "{\"keys\":\"ctrl+c\"}"), TC("", "wait", "{\"seconds\":1}"))).Trim());
        tcs = (JsonArray)Msg(a)["tool_calls"]!;
        Check(tcs.Count == 2 && (string?)tcs[0]!["function"]!["name"] == "press_keys" && (string?)tcs[1]!["function"]!["name"] == "wait", "sse: Gemini-style calls without index -> two calls");

        // another quirk: the SAME index for two different calls
        a = new SseAccumulator();
        a.Feed(Chunk(toolCalls: new JsonArray(TC("a", "list_windows", "{}", 0))).Trim());
        a.Feed(Chunk(toolCalls: new JsonArray(TC("b", "look_screen", "{}", 0))).Trim());
        tcs = (JsonArray)Msg(a)["tool_calls"]!;
        Check(tcs.Count == 2 && (string?)tcs[1]!["function"]!["name"] == "look_screen", "sse: a second name on a used index starts a new call");

        // no index, no name: the continuation of the last call
        a = new SseAccumulator();
        a.Feed(Chunk(toolCalls: new JsonArray(TC("x", "paste_text", "{\"text\":\"ab"))).Trim());
        a.Feed(Chunk(toolCalls: new JsonArray(TC(null, null, "cd\"}"))).Trim());
        tcs = (JsonArray)Msg(a)["tool_calls"]!;
        Check(tcs.Count == 1 && (string?)tcs[0]!["function"]!["arguments"] == "{\"text\":\"abcd\"}", "sse: unnamed piece without index continues the last call");

        // a call with no arguments at all becomes {}
        a = new SseAccumulator(); a.Feed(Chunk(toolCalls: new JsonArray(TC("x", "list_windows", null, 0))).Trim());
        Check((string?)((JsonArray)Msg(a)["tool_calls"]!)[0]!["function"]!["arguments"] == "{}", "sse: missing arguments -> {}");

        // usage in a last chunk without choices
        a = new SseAccumulator(); a.Feed(Chunk("x").Trim());
        a.Feed("data: {\"choices\":[],\"usage\":{\"total_tokens\":321}}");
        Check((int?)Parse(a.ToResponseJson())["usage"]!["total_tokens"] == 321, "sse: usage from a final chunk with no choices");

        // errors inside the stream
        a = new SseAccumulator(); a.Feed("data: {\"error\":{\"code\":\"tool_use_failed\",\"failed_generation\":\"x\"}}");
        Check(a.Error != null, "sse: an error inside the stream is kept");
        a = new SseAccumulator(); a.Feed("data: {\"error\":{\"message\":\"Rate limit reached, try again in 3s\",\"type\":\"rate_limit_exceeded\"}}");
        Check(a.Error != null, "sse: a rate limit error inside the stream is kept");
        a = new SseAccumulator(); a.Feed("data: {\"error\":{\"message\":\"could not generate; temperature too high\"}}");
        Check(a.Error != null, "sse: any error text is kept");
        a = new SseAccumulator(); Check(a.Feed("data: {not json") == null && a.Error == null, "sse: a damaged line is skipped, not fatal");

        // Part 8: reasoning_content collected separately from visible text and emitted in ToResponseJson
        a = new SseAccumulator();
        var emitted = new List<string>();
        foreach (var line in new[]
        {
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"reasoning_content\":\"Step 1: \"},\"finish_reason\":null}]}",
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"reasoning_content\":\"check button\"},\"finish_reason\":null}]}",
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"OK\"},\"finish_reason\":\"stop\"}]}",
            "data: [DONE]"
        }) { if (a.Feed(line) is { } p) emitted.Add(p); }
        Check(string.Join("", emitted) == "OK" && a.Reasoning == "Step 1: check button", "p8 sse: reasoning_content is hidden from visible text deltas");
        Check((string?)Msg(a)["reasoning_content"] == "Step 1: check button" && (string?)Msg(a)["content"] == "OK", "p8 sse: reasoning_content saved in assembled message");
    }

    static string ChunkReason(string reason, JsonArray? toolCalls = null, string? finish = null)
    {
        var delta = new JsonObject { ["reasoning_content"] = reason };
        if (toolCalls != null) delta["tool_calls"] = toolCalls;
        return "data: " + new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = finish }) }.ToJsonString() + "\n\n";
    }

    // ═════════════════════════ router with streaming ═════════════════════════
    static async Task EngineStreaming()
    {
        var tools = new ToolRegistry();
        string[] pieces = ["Hammasi ", "tayyor, ", "fayl ", "Hujjatlarda."];
        const string Full = "Hammasi tayyor, fayl Hujjatlarda.";

        var fb = new FakeBackend(n => Sse([.. pieces.Select(x => Chunk(x)), Chunk(finish: "stop"), DoneLine], delayMs: 130));
        var res = await RunEngine(new AgentEngine(tools, new Gate(), false, fb), "salom");
        var partials = res.Where(p => p.Kind == ProgressKind.Partial).ToList();
        Check(JsonNode.Parse(fb.Bodies[0])!["stream"]?.GetValue<bool>() == true, "engine: asks DeepSeek for a stream");
        Check(partials.Count >= 2 && partials.All(p => Full.StartsWith(p.Detail)), "engine: partial updates grow (" + partials.Count + ")");
        Check(res.Last().Kind == ProgressKind.Done && res.Last().Detail == Full, "engine: Done carries the full text");

        // cut off in the middle, then fine: the half answer is dropped and the same model is asked again
        fb = new FakeBackend(n => n == 1 ? Sse([Chunk("Birinchi urin")]) : Sse([Chunk("Ikkinchi urinish."), Chunk(finish: "stop"), DoneLine]));
        res = await RunEngine(new AgentEngine(tools, new Gate(), false, fb), "salom");
        Check(fb.Bodies.Count == 2 && res.Last().Detail == "Ikkinchi urinish.", "engine: cut-off stream is retried, the half answer is not kept");

        // always cut off: an honest error after three tries, never a half answer shown as final
        fb = new FakeBackend(n => Sse([Chunk("yarim")]));
        res = await RunEngine(new AgentEngine(tools, new Gate(), false, fb), "salom");
        Check(fb.Bodies.Count == 3 && res.Last().Kind == ProgressKind.Error && !res.Any(p => p.Kind == ProgressKind.Done), "engine: stream never completes -> error after 3 tries");

        // tool calls through the stream
        int ran = 0;
        tools.Add(new ToolDef("wait", "w", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "kutish", (a, c) => { ran++; return Task.FromResult("OK"); }));
        fb = new FakeBackend(n => n == 1 ? Sse([Chunk(toolCalls: new JsonArray(TC("c1", "wait", "{}", 0))), Chunk(finish: "tool_calls"), DoneLine]) : Sse([Chunk("Kutdim."), DoneLine]));
        res = await RunEngine(new AgentEngine(tools, new Gate(), false, fb), "kut");
        Check(ran == 1 && res.Last().Detail == "Kutdim." && fb.Bodies.Count == 2, "engine: streamed tool call runs, then the streamed answer");

        // Part 8: thinking mode toggles on dead click / error, off on progress; reasoning_content survives streaming, non-streaming, and compaction
        await ThinkingModeTests();
    }

    static async Task ThinkingModeTests()
    {
        var tools = new ToolRegistry();
        int step = 0;
        tools.Add(new ToolDef("act", "a", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "act", (a, c) =>
        {
            step++;
            if (step == 1) return Task.FromResult("OK. [no-change] Nothing moved.");
            if (step == 2) return Task.FromResult("ERROR: target disappeared");
            return Task.FromResult("OK. Changed! " + new string('x', 800));
        }));

        // A: Streaming + dead click -> thinking ON -> error -> keeps ON + sends reasoning_content -> progress -> OFF + still sends reasoning_content
        var fb = new FakeBackend(n => n switch
        {
            1 => Sse([Chunk(toolCalls: new JsonArray(TC("t1", "act", "{}", 0))), Chunk(finish: "tool_calls"), DoneLine]),
            2 => Sse([ChunkReason("THINK-STREAM-2", new JsonArray(TC("t2", "act", "{}", 0)), "tool_calls"), DoneLine]),
            3 => Sse([ChunkReason("THINK-STREAM-3", new JsonArray(TC("t3", "act", "{}", 0)), "tool_calls"), DoneLine]),
            _ => Sse([Chunk("Tayyor."), Chunk(finish: "stop"), DoneLine])
        });
        var eng = new AgentEngine(tools, new Gate(), true, fb);
        await RunEngine(eng, "sinov");
        var b1 = Parse(fb.Bodies[0])!; var b2 = Parse(fb.Bodies[1])!; var b3 = Parse(fb.Bodies[2])!; var b4 = Parse(fb.Bodies[3])!;
        Check(b1["thinking"]!["type"]!.GetValue<string>() == "disabled" && b1["temperature"] != null, "p8 stream: step 1 starts with thinking disabled + temperature");
        Check(b2["thinking"]!["type"]!.GetValue<string>() == "disabled" && b2["temperature"] != null, "p8 stream: dead click keeps thinking disabled mid-turn (avoids live HTTP 400)");
        Check(b2["messages"]!.AsArray().Any(m => m!["role"]!.GetValue<string>() == "assistant" && m["tool_calls"] != null && !m.AsObject().ContainsKey("reasoning_content")), "p8 stream: prior non-thinking tool-call msg is NOT retroactively rewritten (keeps prompt cache prefix)");
        Check(b3["thinking"]!["type"]!.GetValue<string>() == "disabled" && fb.Bodies[2].Contains("THINK-STREAM-2"), "p8 stream: error keeps thinking disabled and still resends any reasoning_content");
        Check(b4["thinking"]!["type"]!.GetValue<string>() == "disabled" && fb.Bodies[3].Contains("THINK-STREAM-2") && fb.Bodies[3].Contains("THINK-STREAM-3"), "p8 stream: progress keeps thinking OFF while keeping prior reasoning_content");
        var explicitThink = DeepSeek.Payload("sys", [], new JsonArray(), null, true, thinking: true);
        Check(explicitThink["thinking"]!["type"]!.GetValue<string>() == "enabled" && explicitThink["temperature"] == null && explicitThink["max_tokens"]!.GetValue<int>() == DeepSeek.MaxTokens, "p8 payload: explicit thinking=true omits temperature and raises max_tokens");

        // B: Non-streaming + history compaction (CompactAboveChars = 0)
        var oldEnv = Environment.GetEnvironmentVariable("EYCHI_STREAM");
        try
        {
            Environment.SetEnvironmentVariable("EYCHI_STREAM", "0");
            step = 0;
            var tools2 = new ToolRegistry();
            int n2 = 0;
            tools2.Add(new ToolDef("poke", "p", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "poke", (a, c) =>
            {
                n2++;
                return Task.FromResult(n2 <= 4 ? "OK. [no-change] " + new string('y', 600) : "OK. Changed! " + new string('z', 600));
            }));
            string ReasonReply(string rc, string id) => new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject
                    {
                        ["role"] = "assistant", ["content"] = null, ["reasoning_content"] = rc,
                        ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = "poke", ["arguments"] = "{}" } })
                    }
                })
            }.ToJsonString();
            var fb2 = new FakeBackend(n => n <= 5 ? Json(200, ReasonReply($"RC-COMPACT-{n}", "k" + n)) : Json(200, ReplyJson("Tugadi")));
            var eng2 = new AgentEngine(tools2, new Gate(), true, fb2) { CompactAboveChars = 0 };
            await RunEngine(eng2, "uzun sinov");
            var lastReq = Parse(fb2.Bodies[^1])!;
            var keptMsgs = lastReq["messages"]!.AsArray().OfType<JsonObject>().Where(m => m["role"]?.GetValue<string>() == "assistant" && m["tool_calls"] != null).ToList();
            Check(keptMsgs.Count > 0 && keptMsgs.All(m => m["reasoning_content"] is JsonValue v && v.GetValue<string>().StartsWith("RC-COMPACT-")), "p8 compact+nonstream: all retained assistant tool-call msgs keep reasoning_content");
            var sysTail = lastReq["messages"]!.AsArray().Last()!["content"]!.GetValue<string>();
            Check(sysTail.Contains("PROGRESS SO FAR") && !sysTail.Contains("RC-COMPACT-"), "p8 compact+nonstream: dropped reasoning_content never leaks into PROGRESS SO FAR");
            Check(!fb2.Bodies[^1].Contains("RC-COMPACT-1") && fb2.Bodies[^1].Contains("RC-COMPACT-5"), "p8 compact+nonstream: dropped steps removed cleanly, newest reasoning_content preserved");
        }
        finally { Environment.SetEnvironmentVariable("EYCHI_STREAM", oldEnv); }
    }

    // ═════════════════════════ batch ═════════════════════════
    sealed class Rec { public readonly List<string> Ran = new(); public readonly List<JsonElement> Args = new(); }
    static ToolDef Fake(string name, Rec rec, Func<JsonElement, ToolContext, string>? run = null) =>
        new(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name, (a, c) => { rec.Ran.Add(name); rec.Args.Add(a.Clone()); return Task.FromResult(run?.Invoke(a, c) ?? $"OK. {name} done."); });
    static ToolContext Ctx(CancellationToken ct = default) => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = ct };
    static async Task<string> RunBatch(ToolRegistry reg, string json, ToolContext? ctx = null)
    {
        using var d = JsonDocument.Parse(json);
        return await ToolRunner.Run(reg.Find("batch")!, d.RootElement.Clone(), ctx ?? Ctx());
    }
    static ToolRegistry Reg(Rec rec, Dictionary<string, Func<JsonElement, ToolContext, string>>? custom = null)
    {
        var r = new ToolRegistry();
        foreach (var n in new[] { "act", "paste_text", "press_keys", "wait_for_window", "switch_window", "click_control", "wait", "run_powershell", "file_operation" })
            r.Add(Fake(n, rec, custom != null && custom.TryGetValue(n, out var f) ? f : null));
        BatchTools.Register(r);
        return r;
    }

    static async Task Batch()
    {
        // all steps run, in order, each with its own arguments (and without the "tool" key)
        var rec = new Rec(); var reg = Reg(rec);
        var res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e12"},{"tool":"paste_text","text":"Salom dunyo","replace":true},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.StartsWith("OK. Batch finished: all 3 steps done.") && rec.Ran.SequenceEqual(["act", "paste_text", "press_keys"]), "batch: 3 steps run in order, one answer");
        Check(rec.Args[0].GetProperty("ref").GetString() == "e12" && !rec.Args[0].TryGetProperty("tool", out _) && rec.Args[1].GetProperty("replace").GetBoolean() && rec.Args[2].GetProperty("keys").GetString() == "enter", "batch: arguments passed through, 'tool' key removed");
        Check(res.Contains("1. act e12 ->") && res.Contains("2. paste_text (11 chars) ->") && !res.Contains("Salom dunyo"), "batch: answer names targets, never repeats typed text");

        // an ERROR stops it; later steps never run; the answer says so in the words the AI already knows
        rec = new Rec(); reg = Reg(rec, new() { ["paste_text"] = (a, c) => throw new ToolException("no focus") });
        res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e1"},{"tool":"paste_text","text":"x"},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.StartsWith("ERROR: batch stopped.") && res.Contains("step 2") && res.Contains("NOT run: 3") && rec.Ran.SequenceEqual(["act", "paste_text"]), "batch: error at step 2 stops before step 3");

        // DENIED: the user said no; nothing after it runs, and the text keeps the 'do not retry' wording
        rec = new Rec(); reg = Reg(rec, new() { ["act"] = (a, c) => throw new DeniedException() });
        res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e9"},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.Contains("DENIED at step 1") && res.Contains("Do not retry") && rec.Ran.Count == 1, "batch: DENIED stops the batch (the enter key is never pressed)");

        // [no-change] stops it and keeps the marker the engine's stall counter looks for
        rec = new Rec(); reg = Reg(rec, new() { ["act"] = (a, c) => "OK. Clicked e3. [no-change] Nothing visible changed in the window." });
        res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e3"},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.StartsWith("BATCH STOPPED.") && res.Contains("[no-change]") && rec.Ran.Count == 1, "batch: [no-change] stops it and the marker survives for the stall counter");

        // nothing is run if any step is invalid
        rec = new Rec(); reg = Reg(rec);
        res = await RunBatch(reg, """{"actions":[{"tool":"press_keys","keys":"ctrl+a"},{"tool":"run_powershell","command":"del *"}]}""");
        Check(res.StartsWith("ERROR") && res.Contains("run_powershell") && rec.Ran.Count == 0, "batch: shell is refused and step 1 did NOT run either");
        res = await RunBatch(reg, """{"actions":[{"tool":"file_operation"},{"tool":"press_keys","keys":"x"}]}""");
        Check(res.StartsWith("ERROR") && rec.Ran.Count == 0, "batch: file operations are refused");
        res = await RunBatch(reg, """{"actions":[{"tool":"batch","actions":[]},{"tool":"press_keys","keys":"x"}]}""");
        Check(res.StartsWith("ERROR") && res.Contains("'batch'") && rec.Ran.Count == 0, "batch: no nested batch");
        res = await RunBatch(reg, """{"actions":[{"keys":"enter"}]}""");
        Check(res.StartsWith("ERROR") && res.Contains("no 'tool'"), "batch: a step without 'tool' is explained");
        res = await RunBatch(reg, """{"actions":["press_keys enter"]}""");
        Check(res.StartsWith("ERROR") && res.Contains("must be an object"), "batch: a step that is not an object is explained");
        res = await RunBatch(reg, """{"actions":[]}""");
        Check(res.StartsWith("ERROR") && rec.Ran.Count == 0, "batch: empty list refused");
        var nine = "{\"actions\":[" + string.Join(",", Enumerable.Repeat("{\"tool\":\"wait\",\"seconds\":1}", 13)) + "]}";
        res = await RunBatch(reg, nine);
        Check(res.StartsWith("ERROR") && res.Contains("max 12") && rec.Ran.Count == 0, "batch: 13 steps refused (max 12)");
        var eight = "{\"actions\":[" + string.Join(",", Enumerable.Repeat("{\"tool\":\"wait\",\"seconds\":1}", 12)) + "]}";
        res = await RunBatch(reg, eight);
        Check(res.StartsWith("OK. Batch finished: all 12 steps done.") && rec.Ran.Count == 12, "batch: exactly 12 steps allowed");

        // the window changed and the next step picks a control: pause; a keyboard step may go on
        rec = new Rec(); reg = Reg(rec, new() { ["act"] = (a, c) => "OK. Clicked e5. Window title now: «Yangi oyna»." });
        res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e5"},{"tool":"act","ref":"e6"},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.StartsWith("BATCH STOPPED.") && res.Contains("Window changed after step 1") && rec.Ran.Count == 1, "batch: window changed before a control step -> paused");
        rec = new Rec(); reg = Reg(rec, new() { ["act"] = (a, c) => "OK. Clicked e5. Window title now: «Yangi oyna»." });
        res = await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e5"},{"tool":"press_keys","keys":"enter"}]}""");
        Check(res.StartsWith("OK. Batch finished") && rec.Ran.Count == 2, "batch: window changed but the next step is a key press -> goes on");

        // screenshots only after the LAST step
        rec = new Rec(); reg = Reg(rec);
        await RunBatch(reg, """{"actions":[{"tool":"switch_window","title":"Chrome"},{"tool":"wait_for_window","title":"Chrome"},{"tool":"switch_window","title":"Word"}]}""");
        Check(rec.Args[0].TryGetProperty("look", out var l0) && !l0.GetBoolean() && rec.Args[1].TryGetProperty("look", out var l1) && !l1.GetBoolean() && !rec.Args[2].TryGetProperty("look", out _), "batch: look:false for early steps, default for the last");

        // Esc / Stop: the cancellation goes through, the rest is not run
        rec = new Rec(); using var cts = new CancellationTokenSource();
        reg = Reg(rec, new() { ["act"] = (a, c) => { cts.Cancel(); return "OK"; } });
        bool cancelled = false;
        try { await RunBatch(reg, """{"actions":[{"tool":"act","ref":"e1"},{"tool":"press_keys","keys":"enter"}]}""", Ctx(cts.Token)); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && rec.Ran.Count == 1, "batch: cancelling ends it at once, later steps do not run");

        // the schema must be acceptable to Gemini: every object has properties; the tool joins the screen group only
        var schema = reg.Find("batch")!.Schema;
        bool objectsOk = true;
        void Walk(JsonNode? n) { if (n is JsonObject o) { if (o["type"]?.GetValue<string>() == "object" && !(o["properties"] is JsonObject { Count: > 0 })) objectsOk = false; foreach (var kv in o) Walk(kv.Value); } else if (n is JsonArray a) foreach (var x in a) Walk(x); }
        Walk(schema);
        var enumNames = schema["properties"]!["actions"]!["items"]!["properties"]!["tool"]!["enum"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        Check(objectsOk && BatchTools.Allowed.SequenceEqual(enumNames) && enumNames.Contains("act") && !enumNames.Contains("run_powershell") && !enumNames.Contains("batch"), "batch: schema has no empty objects (Gemini), lists safe tools only");
        Check(ToolGroups.Of("batch") == "screen" && reg.Schema(new HashSet<string> { "screen" }).Any(t => t!["function"]!["name"]!.GetValue<string>() == "batch") && !reg.Schema(new HashSet<string>()).Any(t => t!["function"]!["name"]!.GetValue<string>() == "batch"), "batch: only sent with the screen tool group");

        // the engine: the batch is one tool call, one label, and its answer goes back to the AI
        rec = new Rec(); reg = Reg(rec);
        var script = new FakeBackend(n => n == 1
            ? Json(200, ReplyJson(null, ("b1", "batch", """{"actions":[{"tool":"act","ref":"e1"},{"tool":"paste_text","text":"Salom"},{"tool":"press_keys","keys":"enter"}]}""")))
            : Json(200, ReplyJson("Yubordim.")));
        var results = await RunEngine(new AgentEngine(reg, new Gate(), true, script), "xabar yubor");
        Check(rec.Ran.SequenceEqual(["act", "paste_text", "press_keys"]) && script.Bodies.Count == 2 && results.Last().Detail == "Yubordim.", "engine: three actions cost ONE AI request");
        Check(results.Any(p => p.Kind == ProgressKind.Working && p.Detail == "3 ta amal ketma-ket") && script.Bodies[1].Contains("Batch finished"), "engine: one progress label, the batch answer is sent back to the AI");
    }
}
