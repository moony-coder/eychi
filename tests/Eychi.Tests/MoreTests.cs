using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Services;
using Eychi.Models;

public static class MoreTests
{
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
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static JsonElement J(string s) { using var d = JsonDocument.Parse(s); return d.RootElement.Clone(); }
    static string Call(string tool, string args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray((JsonNode)new JsonObject { ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = args } }) } }) }.ToJsonString();
    static string Text(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();

    public static async Task Run()
    {
        var home = Path.Combine(Path.GetTempPath(), "eychi-test-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("EYCHI_HOME", home);
        try
        {
            // Memory store
            Check(MemoryStore.Load().Count == 0, "memory: starts empty");
            Check(MemoryStore.Add("  7-sinf   matematika o‘qituvchisi "), "memory: add");
            Check(!MemoryStore.Add("7-SINF matematika o‘qituvchisi"), "memory: duplicate ignored (case, spaces)");
            for (int i = 0; i < 10; i++) MemoryStore.Add($"rapid fact {i}");
            Check(MemoryStore.Load().Count == 11, "memory: rapid sequential saves succeed without lock error");
            for (int i = 0; i < 60; i++) MemoryStore.Add("fact " + i);
            var all = MemoryStore.Load();
            Check(all.Count == MemoryStore.MaxFacts && all[^1] == "fact 59" && !all.Contains("fact 0"), "memory: capped, oldest dropped");
            Check(MemoryStore.Add(new string('x', 1000)) && MemoryStore.Load()[^1].Length == MemoryStore.MaxLength, "memory: long fact is cut");
            Check(MemoryStore.Remove("FACT 5") >= 1 && !MemoryStore.Load().Contains("fact 5"), "memory: remove by text");
            File.WriteAllText(Path.Combine(Paths.DataFolder, "memory.json"), "{ broken");
            Check(MemoryStore.Load().Count == 0, "memory: damaged file does not crash");
            MemoryStore.Clear();

            // remember tool: saves, refuses sensitive data, and the fact reaches the next request
            var reg = ToolRegistry.Standard();
            var fake = new Fake(n => n switch { 1 => Call("remember", """{"fact":"Foydalanuvchi 9-sinfda ingliz tilidan dars beradi"}"""), 2 => Text("Eslab qoldim"), 3 => Call("remember", """{"fact":"mening parolim 12345"}"""), _ => Text("ok") });
            var eng = new AgentEngine(reg, new Gate(), true, fake);
            await foreach (var _ in eng.RunAsync("buni eslab qol", default)) { }
            Check(MemoryStore.Load().Count == 1, "remember tool: fact saved");
            await foreach (var _ in eng.RunAsync("yana", default)) { }
            Check(fake.Bodies[0].Contains("\"memory\"") == false, "remember tool: nothing sent when memory was empty");
            Check(fake.Bodies[2].Contains("9-sinfda ingliz"), "remember tool: saved fact is in the next task's context");
            Check(MemoryStore.Load().Count == 1, "remember tool: password-like fact refused");

            // a tool that throws something unexpected must not kill the task
            var boom = new ToolRegistry().Add(new ToolDef("boom", "x", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "x", (a, c) => throw new HttpRequestException("network gone")));
            var f2 = new Fake(n => n == 1 ? Call("boom", "{}") : Text("Xatolik bo‘ldi, lekin davom etdim"));
            var r2 = new List<TaskProgress>();
            await foreach (var p in new AgentEngine(boom, new Gate(), true, f2).RunAsync("x", default)) r2.Add(p);
            Check(r2.Last().Kind == ProgressKind.Done && f2.Bodies[1].Contains("the tool failed"), "engine: unexpected tool exception becomes a tool error, task continues");

            // key masking
            var masked = Diagnostics.Mask("key=AIzaSyA1234567890abcdefghijklmnopqrstu gsk_abcdefgh12345678 sk-abcdefghijkl");
            Check(!masked.Contains("A1234567890") && !masked.Contains("abcdefgh12345678") && !masked.Contains("abcdefghijkl"), "diagnostics: Gemini, Groq and sk- keys masked");

            // arguments helpers
            Check(J("""{"n":"7"}""").Int("n", 1, 0, 10) == 7 && J("""{"n":99}""").Int("n", 1, 0, 10) == 10 && J("{}").Int("n", 3, 0, 10) == 3, "args: Int parses strings, clamps, falls back");
            bool threw = false; try { J("""{"t":"  "}""").Str("t"); } catch (ToolException) { threw = true; }
            Check(threw, "args: blank required text is an error");
        }
        finally { try { Directory.Delete(home, true); } catch (IOException) { } }
    }
}
