using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

/// <summary>Stage 30: "done" is checked by re-opening the file, and the conversation stays short however long the task runs.</summary>
public static class VerifyHistoryTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Fake(Func<int, JsonObject, (int code, string body)> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var text = await req.Content!.ReadAsStringAsync(ct);
            Bodies.Add(text);
            var (code, body) = script(Bodies.Count, JsonNode.Parse(text)!.AsObject());
            return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
    static string Calls(params (string id, string tool, string args)[] c) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(c.Select(x => (JsonNode)new JsonObject { ["id"] = x.id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = x.tool, ["arguments"] = x.args } }).ToArray()) } }) }.ToJsonString();
    static string Text(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static async Task<List<TaskProgress>> Run(AgentEngine e, string text) { var l = new List<TaskProgress>(); await foreach (var p in e.RunAsync(text, default)) l.Add(p); return l; }

    static string Tmp() { var d = Path.Combine(Path.GetTempPath(), "eychi-verify-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(d); return d; }
    static ToolContext Ctx(string folder, string request = "") => new() { Gate = new Gate(), OutputFolder = folder, Ct = CancellationToken.None, Request = request };
    static async Task<string> Call(ToolRegistry r, string tool, string args, ToolContext ctx) { using var d = JsonDocument.Parse(args); return await ToolRunner.Run(r.Find(tool)!, d.RootElement.Clone(), ctx); }

    static string Slides(int n) => new JsonObject { ["title"] = "Quyosh tizimi", ["slides"] = new JsonArray(Enumerable.Range(1, n).Select(i => (JsonNode)new JsonObject { ["title"] = "Slayd " + i, ["bullets"] = new JsonArray("a", "b", "c") }).ToArray()) }.ToJsonString();
    static string Test(int n) => new JsonObject { ["title"] = "Test", ["blocks"] = new JsonArray(
        new JsonObject { ["type"] = "heading", ["level"] = 1, ["text"] = "Savollar" },
        new JsonObject { ["type"] = "numbered", ["items"] = new JsonArray(Enumerable.Range(1, n).Select(i => (JsonNode)JsonValue.Create("Savol " + i + "?")!).ToArray()) },
        new JsonObject { ["type"] = "table", ["columns"] = new JsonArray("Savol", "Javob"), ["rows"] = new JsonArray(new JsonArray("1", "A"), new JsonArray("2", "B")) }) }.ToJsonString();

    public static async Task Run()
    {
        var reg = new ToolRegistry(); OfficeTools.Register(reg);
        var dir = Tmp();

        // ---- request numbers
        Check(RequestCounts.For("3-sinf uchun 10 ta savolli test hujjati yarat", RequestCounts.Question) == 10, "count: '10 ta savolli test' = 10 questions");
        Check(RequestCounts.For("8 slaydli taqdimot", RequestCounts.Slide) == 8, "count: '8 slaydli' = 8 slides");
        Check(RequestCounts.For("25 ta sertifikat yarat", RequestCounts.Certificate) == 25, "count: '25 ta sertifikat' = 25");
        Check(RequestCounts.For("make 12 slides about space", RequestCounts.Slide) == 12 && RequestCounts.For("write 5 questions", RequestCounts.Question) == 5, "count: English words");
        Check(RequestCounts.For("2026 yil uchun hisobot", RequestCounts.Question) == null && RequestCounts.For("taqdimot yarat", RequestCounts.Slide) == null, "count: no number, no demand");

        // ---- every created file is re-opened and the counts come from the file
        var ctx = Ctx(dir, "8 slaydli taqdimot yarat");
        var r1 = await Call(reg, "create_presentation", Slides(8), ctx);
        Check(r1.StartsWith("OK.") && r1.Contains("VERIFIED") && r1.Contains("9 slides"), "presentation: VERIFIED line shows 9 slides (title + 8)");
        Check(ctx.Created.Count == 1 && File.Exists(ctx.Created[0].Path), "presentation: file recorded and present on disk");

        var ctx2 = Ctx(dir, "10 ta savolli test yarat");
        var r2 = await Call(reg, "create_document", Test(10), ctx2);
        Check(r2.StartsWith("OK.") && r2.Contains("10 numbered items") && r2.Contains("table"), "document: VERIFIED shows 10 numbered items and the table");

        var before = Directory.GetFiles(dir).Length;
        var ctx3 = Ctx(dir, "10 ta savolli test yarat");
        var r3 = await Call(reg, "create_document", Test(7), ctx3);
        Check(r3.StartsWith("ERROR") && r3.Contains("CHECK FAILED") && r3.Contains("asked for 10") && r3.Contains("has 7"), "document: 7 questions when 10 were asked -> CHECK FAILED with the numbers");
        Check(Directory.GetFiles(dir).Length == before && ctx3.Created.Count == 0 && ctx3.LastOutput == null, "document: the short file is removed and not reported as made");
        var r3b = await Call(reg, "create_document", Test(7), ctx3);
        Check(r3b.StartsWith("OK."), "document: the same number again is accepted (the user's number may mean something else)");

        var ctx4 = Ctx(dir, "3 ta sertifikat");
        var names = string.Join(",", Enumerable.Range(1, 3).Select(i => $"{{\"name\":\"Ali Valiyev {i}\"}}"));
        var r4 = await Call(reg, "create_certificates", $"{{\"title\":\"Olimpiada\",\"issuer\":\"5-maktab\",\"recipients\":[{names}]}}", ctx4);
        Check(r4.StartsWith("OK.") && r4.Contains("3 pages"), "certificates: VERIFIED shows 3 pages");
        var r4b = await Call(reg, "create_certificates", $"{{\"title\":\"Olimpiada2\",\"recipients\":[{names}]}}", Ctx(dir, "5 ta sertifikat"));
        Check(r4b.Contains("CHECK FAILED") && r4b.Contains("asked for 5") && r4b.Contains("has 3"), "certificates: 3 when 5 were asked -> CHECK FAILED");

        var big = string.Join(",", Enumerable.Range(1, 25).Select(i => $"{{\"name\":\"O‘quvchi {i}\"}}"));
        var r4c = await Call(reg, "create_certificates", $"{{\"title\":\"Katta\",\"recipients\":[{big}]}}", Ctx(dir, "25 ta sertifikat"));
        Check(r4c.StartsWith("OK.") && r4c.Contains("25 pages"), "certificates: 25 asked, 25 pages in the file");

        var r5 = await Call(reg, "create_spreadsheet", """{"title":"Baholar","sheets":[{"name":"5-A","columns":["Ism","Baho"],"rows":[["Ali",5],["Vali",4],["Jami","=SUM(B2:B3)"]]}]}""", Ctx(dir));
        Check(r5.StartsWith("OK.") && r5.Contains("4 rows"), "spreadsheet: VERIFIED shows 4 rows (header + 3)");
        var r6 = await Call(reg, "create_text_file", """{"file_name":"a.csv","content":"x,y\n1,2\n"}""", Ctx(dir));
        Check(r6.StartsWith("OK.") && r6.Contains("VERIFIED"), "text file: VERIFIED");

        // ---- the checker itself: missing, empty, broken, wrong kind
        Check(!FileVerifier.Inspect(Path.Combine(dir, "yoq.docx")).Ok, "inspect: missing file fails");
        var empty = Path.Combine(dir, "empty.docx"); File.WriteAllBytes(empty, []);
        Check(FileVerifier.Inspect(empty) is { Ok: false } e0 && e0.Problem.Contains("empty"), "inspect: 0-byte file fails");
        var junk = Path.Combine(dir, "junk.xlsx"); File.WriteAllText(junk, "this is not a zip");
        Check(!FileVerifier.Inspect(junk).Ok, "inspect: text renamed to .xlsx fails");
        var good = ctx.Created[0].Path;
        var cut = Path.Combine(dir, "cut.pptx"); File.WriteAllBytes(cut, File.ReadAllBytes(good)[..2000]);
        Check(!FileVerifier.Inspect(cut).Ok, "inspect: truncated .pptx fails");
        var wrongKind = Path.Combine(dir, "wrong.docx"); File.Copy(good, wrongKind);
        Check(FileVerifier.Inspect(wrongKind) is { Ok: false } w && w.Problem.Contains("not a Word file"), "inspect: a .pptx named .docx fails");
        var brokenXml = Path.Combine(dir, "broken.docx"); File.Copy(ctx2.Created[0].Path, brokenXml);
        using (var z = ZipFile.Open(brokenXml, ZipArchiveMode.Update)) { z.GetEntry("word/document.xml")!.Delete(); using var s = new StreamWriter(z.CreateEntry("word/document.xml").Open()); s.Write("<w:document><w:body><w:p>"); }
        Check(!FileVerifier.Inspect(brokenXml).Ok, "inspect: half-written XML fails");
        Check(FileVerifier.Inspect(good).Ok, "inspect: the good file passes");

        // ---- engine: a file deleted after it was made is not reported as done
        var mk = new ToolRegistry();
        mk.Add(new ToolDef("make", "m", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "making", (a, c) => { var p = Path.Combine(dir, "late.txt"); File.WriteAllText(p, "salom"); c.Created.Add(new CreatedFile(p, "text")); c.LastOutput = p; return Task.FromResult("OK"); }));
        mk.Add(new ToolDef("remove", "r", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "removing", (a, c) => { File.Delete(Path.Combine(dir, "late.txt")); return Task.FromResult("OK"); }));
        int answers = 0;
        var fe = new Fake((n, body) => n switch { 1 => (200, Calls(("c1", "make", "{}"))), 2 => (200, Calls(("c2", "remove", "{}"))), 3 => (200, Text("Tayyor, fayl yaratildi")), 4 => (200, Calls(("c3", "make", "{}"))), _ => (200, Text(++answers > 0 ? "Fayl qayta yaratildi" : "")) });
        var ee = new AgentEngine(mk, new Gate(), false, fe);
        var re = await Run(ee, "fayl yarat");
        Check(re.Last().Kind == ProgressKind.Done && re.Last().Detail == "Fayl qayta yaratildi" && fe.Bodies.Count == 5, "engine: 'done' with a vanished file sends the AI back; it recreates the file and then finishes");
        Check(fe.Bodies[3].Contains("fails the final check") && fe.Bodies[3].Contains("no longer") == false && fe.Bodies[3].Contains("does not exist"), "engine: the AI is told the file does not exist");

        var mk2 = new ToolRegistry();
        mk2.Add(new ToolDef("make", "m", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "making", (a, c) => { var p = Path.Combine(dir, "gone.txt"); File.WriteAllText(p, "x"); c.Created.Add(new CreatedFile(p, "text")); File.Delete(p); return Task.FromResult("OK"); }));
        var fe2 = new Fake((n, b) => n == 1 ? (200, Calls(("c1", "make", "{}"))) : (200, Text("Tayyor")));
        var re2 = await Run(new AgentEngine(mk2, new Gate(), false, fe2), "fayl yarat");
        Check(re2.Last().Kind == ProgressKind.Done && re2.Last().Detail.Contains("⚠") && re2.Last().Detail.Contains("gone.txt"), "engine: still broken after two nudges -> the answer carries an honest warning");

        // ---- history: long task stays short
        var big9k = new string('x', 8000);
        var hist = new ToolRegistry();
        int shot = 0;
        hist.Add(new ToolDef("read_thing", "r", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "reading", (a, c) => Task.FromResult("RESULT " + big9k)));
        hist.Add(new ToolDef("screen_snapshot", "s", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "snap", (a, c) => Task.FromResult("SNAPSHOT#" + (++shot) + " e1 button OK\n" + new string('y', 3000))));
        hist.Add(new ToolDef("look_screen", "l", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "look", (a, c) => { c.PendingImage = "data:image/jpeg;base64,IMG" + (++shot); return Task.FromResult("OK shot"); }));
        const int Steps = 24;
        var fh = new Fake((n, body) =>
        {
            if (n == 3) return (200, Calls(("s" + n, "screen_snapshot", "{}")));      // a snapshot early on: its numbers must survive the next steps
            if (n <= Steps) return (200, Calls(("c" + n, n % 5 == 0 ? "look_screen" : "read_thing", "{\"note\":\"" + n + new string('a', 400) + "\"}")));
            return (200, Text("Tayyor"));
        });
        var eh = new AgentEngine(hist, new Gate(), true, fh) { CompactAboveChars = 0 };
        var rh = await Run(eh, "uzun vazifa");
        Check(rh.Last().Kind == ProgressKind.Done && fh.Bodies.Count == Steps + 1, "history: a 24-step task completes");
        int Len(int i) => fh.Bodies[i].Length;
        Check(Len(Steps) < Len(6) + 3000, $"history: request 25 ({Len(Steps)} chars) is not bigger than request 7 ({Len(6)} chars) + 3 KB");
        Check(Len(Steps) < 30_000, $"history: request 25 stays under 30 KB (is {Len(Steps)})");
        var last = JsonNode.Parse(fh.Bodies[Steps])!.AsObject();
        var msgs = last["messages"]!.AsArray();
        Check(msgs.Count < 16, $"history: only the newest steps remain as messages ({msgs.Count})");
        var tail = msgs[^1]!["role"]!.GetValue<string>() == "system" ? msgs[^1]!["content"]!.GetValue<string>() : "";
        var prog = tail.Contains("PROGRESS SO FAR") ? tail[(tail.IndexOf('\n') + 1)..] : "";
        Check(prog.Contains("read_thing") && prog.Contains("RESULT") && prog.Length < 2600, $"history: a running summary of dropped steps travels in context ({prog.Length} chars)");
        Check(!prog.Contains("even earlier") || prog.Contains("(" + (24 - 3 - prog.Split('\n').Count(l => l.Length > 0 && char.IsDigit(l[0]))) + " even earlier"), "history: the 'earlier steps not listed' count is right, not inflated per request");
        Check(!prog.Contains("_cut") && !prog.Contains("\\u0022"), "history: summary lines are readable, no JSON stubs");
        Check(!fh.Bodies[0].Contains("PROGRESS SO FAR"), "history: no summary before anything was dropped");
        // every tool message answers a tool call that is still there
        var ids = msgs.Where(m => m!["tool_calls"] != null).SelectMany(m => m!["tool_calls"]!.AsArray().Select(c => c!["id"]!.GetValue<string>())).ToHashSet();
        Check(msgs.Where(m => m!["role"]!.GetValue<string>() == "tool").All(m => ids.Contains(m!["tool_call_id"]!.GetValue<string>())), "history: no orphan tool results after cutting steps");
        Check(msgs.Where(m => m!["tool_calls"] != null).SelectMany(m => m!["tool_calls"]!.AsArray()).All(c => { try { JsonNode.Parse(c!["function"]!["arguments"]!.GetValue<string>()); return true; } catch { return false; } }), "history: shortened tool arguments are still valid JSON");
        Check(msgs.Count(m => m!["content"] is JsonArray) <= 1, "history: at most one screenshot");
        // the snapshot of step 3 was needed by later steps: while it is the newest it must be whole
        var fh3 = JsonNode.Parse(fh.Bodies[10])!["messages"]!.AsArray();
        Check(fh3.Any(m => m!["content"] is JsonValue v && v.TryGetValue<string>(out var t) && t.StartsWith("SNAPSHOT#1") && t.Length > 3000), "history: the newest screen snapshot stays whole even when its step is old");

        // a finished task collapses; the next task in the same chat does not carry its steps
        var fc = new Fake((n, b) => n switch { 1 => (200, Calls(("c1", "read_thing", "{}"))), 2 => (200, Text("Birinchi tayyor")), _ => (200, Text("Ikkinchi tayyor")) });
        var ec = new AgentEngine(hist, new Gate(), true, fc);
        await Run(ec, "birinchi"); await Run(ec, "ikkinchi");
        Check(!fc.Bodies[2].Contains("RESULT xxxx") && fc.Bodies[2].Contains("Birinchi tayyor") && fc.Bodies[2].Contains("birinchi"), "history: follow-up keeps request and answer of task 1, not its tool output");

        try { Directory.Delete(dir, true); } catch { }
    }
}
