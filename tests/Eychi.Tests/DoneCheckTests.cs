using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi.Models;
using Eychi.Services;

static class DoneCheckTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class FakeAi(Func<int, string> script) : HttpMessageHandler
    {
        public readonly List<string> Bodies = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Bodies.Add(await req.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(script(Bodies.Count), Encoding.UTF8, "application/json") };
        }
    }
    static string Say(string t) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = t } }) }.ToJsonString();
    static string Call(string tool, string args) => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c" + Guid.NewGuid().ToString("N")[..6], ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = args } }) } }) }.ToJsonString();

    public static void Run()
    {
        DoneCheck.Doubt Of(string answer, params (string, string)[] steps) => DoneCheck.Check(answer, steps.Select(s => (s.Item1, "{}", s.Item2)).ToList());
        Check(Of("Skrinshot olindi.") == DoneCheck.Doubt.NothingDone, "done: a claim with no tool at all is doubted");
        Check(Of("Fayl saqlandi.", ("screen_snapshot", "SNAPSHOT")) == DoneCheck.Doubt.NothingDone, "done: looking is not doing");
        Check(Of("Xabar yuborildi.", ("act", "OK."), ("press_keys", "ERROR: no window")) == DoneCheck.Doubt.LastFailed, "done: the last action failed");
        Check(Of("Done.", ("act", "OK. [no-change]")) == DoneCheck.Doubt.LastFailed, "done: nothing changed");
        Check(Of("O'chirildi.", ("file_operation", "DENIED: no")) == DoneCheck.Doubt.LastFailed, "done: a refused action, any apostrophe");
        Check(Of("Fayl saqlandi.", ("create_document", "OK. VERIFIED"), ("list_folder", "x")) == DoneCheck.Doubt.None, "done: a real action is accepted");
        Check(Of("Tayyor.", ("press_keys", "ERROR: x")) == DoneCheck.Doubt.LastFailed && Of("Tayyor, javob shu.") == DoneCheck.Doubt.None, "done: general words are doubted only after a failure");
        Check(Of("Fayl saqlanmadi.") == DoneCheck.Doubt.None && Of("Toshkent O‘zbekiston poytaxti.") == DoneCheck.Doubt.None, "done: honest failures and plain answers are left alone");

        // Part 7: goal checking & FileVerifier text checks across .txt/.docx/.xlsx/.pptx
        var dir = Path.Combine(AppContext.BaseDirectory, "p7-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var txt = Path.Combine(dir, "note.txt"); File.WriteAllText(txt, "O'quvchilar ro'yxati tayyor.");
            Check(DoneCheck.CheckGoal(new("file_exists", txt), [], dir) == null, "p7: file_exists passes on non-empty file");
            Check(DoneCheck.CheckGoal(new("file_exists", Path.Combine(dir, "missing.txt")), [], dir) != null, "p7: file_exists fails on missing file");
            Check(DoneCheck.CheckGoal(new("file_contains", "note.txt", "O‘quvchilar ro‘yxati"), [], dir) == null, "p7: file_contains handles relative output path and Uzbek apostrophes");
            Check(DoneCheck.CheckGoal(new("file_contains", txt, "YOQ MATN"), [], dir) != null, "p7: file_contains fails when text missing");
            File.WriteAllText(Path.Combine(dir, "empty.txt"), "");
            Check(DoneCheck.CheckGoal(new("file_exists", Path.Combine(dir, "empty.txt")), [], dir) != null, "p7: file_exists fails on empty file");
            Check(DoneCheck.CheckGoal(new("file_exists", Path.Combine(Paths.DataFolder, "deepseek.key")), [], dir)?.Contains("secret") == true, "p7 security: refuses secret path goals");

            var reg = new ToolRegistry(); OfficeTools.Register(reg);
            var ctx = new ToolContext { Gate = new Gate(), OutputFolder = dir, Ct = default };
            string CallOffice(string name, string json) { using var d = JsonDocument.Parse(json); return ToolRunner.Run(reg.Find(name)!, d.RootElement.Clone(), ctx).GetAwaiter().GetResult(); }
            CallOffice("create_spreadsheet", """{"title":"Marks","sheets":[{"name":"5A","columns":["Ism","Baho"],"rows":[["O'lmas",5]]}]}""");
            var xlsx = ctx.Created.Last().Path;
            Check(FileVerifier.ContainsText(FileVerifier.Inspect(xlsx), "O‘lmas"), "p7: FileVerifier extracts xlsx text with apostrophe normalization");
            Check(!FileVerifier.ContainsText(FileVerifier.Inspect(xlsx), "Boshqa"), "p7: FileVerifier rejects absent xlsx text");
            CallOffice("create_presentation", """{"title":"Water","slides":[{"title":"Suv aylanishi","bullets":["Bug'lanish"]}]}""");
            var pptx = ctx.Created.Last().Path;
            Check(FileVerifier.ContainsText(FileVerifier.Inspect(pptx), "Bug‘lanish"), "p7: FileVerifier extracts pptx slide text");

            var trace = new List<(string, string, string)>
            {
                ("plan", "{}", "OK. SECRET_PLAN"),
                ("office_read", "{}", "OK. Dars tugadi."),
                ("act", """{"name":"Save"}""", "OK. [no-change]")
            };
            Check(DoneCheck.CheckGoal(new("tool_succeeded", "office_read"), trace) == null, "p7: tool_succeeded passes when tool OK");
            Check(DoneCheck.CheckGoal(new("tool_succeeded", "act"), trace) != null, "p7: tool_succeeded fails on [no-change]");
            Check(DoneCheck.CheckGoal(new("tool_succeeded", "plan"), trace) != null, "p7 security: plan cannot satisfy tool_succeeded");
            Check(DoneCheck.CheckGoal(new("text_in_trace", "office_read", "dars tugadi"), trace) == null, "p7: text_in_trace finds verified result text");
            Check(DoneCheck.CheckGoal(new("text_in_trace", "", "SECRET_PLAN"), trace) != null, "p7 security: plan output cannot spoof text_in_trace");
            Check(DoneCheck.CheckGoal(new("text_in_trace", "", "yoq gap"), trace) != null, "p7: text_in_trace fails when absent");

            // End-to-end engine: deliberately failed task with a stated goal is nudged back and then flagged, never cleanly "done"
            var engTools = new ToolRegistry(); PlanTools.Register(engTools);
            engTools.Add(new ToolDef("write_doc", "w", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "w", (_, _) => Task.FromResult("ERROR: document locked")));
            var missingTarget = Path.Combine(dir, "never-created.docx");
            var planArgs = JsonSerializer.Serialize(new { steps = new[] { "create file", "verify file" }, goals = new[] { new { kind = "file_contains", target = missingTarget, contains = "Salom" } } });
            var ai = new FakeAi(n => n switch
            {
                1 => Call("plan", planArgs),
                2 => Call("write_doc", "{}"),
                3 => Call("plan_done", """{"step":1}"""),
                4 => Call("plan_done", """{"step":2}"""),
                _ => Say("Tayyor, hammasi bajarildi.")
            });
            var eng = new AgentEngine(engTools, new Gate(), false, ai);
            var events = new List<TaskProgress>();
            var enumerator = eng.RunAsync("fayl yarat va tekshir", default).GetAsyncEnumerator();
            while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult()) events.Add(enumerator.Current);
            Check(ai.Bodies.Count >= 6 && ai.Bodies[5].Contains("NOT verified"), "p7 engine: refuses premature done and tells AI which goal failed");
            Check(events.Last().Kind == ProgressKind.Done && events.Last().Detail.Contains("⚠ Maqsad tekshiruvidan o‘tmadi"), "p7 engine: deliberately failed task is flagged, never silently reported as done");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
