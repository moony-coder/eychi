using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi.Models;
using Eychi.Services;

/// <summary>Tests for Teach by Showing (Parts 21–22).</summary>
static class TeachReplayTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    sealed class Gate(bool yes = true) : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(yes); }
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
    static string Call(string tool, string args = "{}") => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c" + Guid.NewGuid().ToString("N")[..6], ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = args } }) } }) }.ToJsonString();

    public static async Task Run()
    {
        // Part 21: voice + screen chronological timeline, deictic triggers, pointer circle, password masking, multi-image retention
        Check(TeachRecording.ShouldCaptureOnSpeech("Bu tugmani bos") && TeachRecording.ShouldCaptureOnSpeech("Click this one") && TeachRecording.ShouldCaptureOnSpeech("shu joyga yoz"), "p21: captures on bu/shu/this");
        Check(!TeachRecording.ShouldCaptureOnSpeech("Salom dunyo") && !TeachRecording.ShouldCaptureOnSpeech("Chrome och"), "p21 negative: ordinary speech does not trigger deictic capture");

        var rec = new TeachRecording();
        rec.AddFrame(3000, "screen_change", "data:image/jpeg;base64,FRAME3", "Dashboard");
        rec.AddSpeech(1000, "Avval bu tugmani bosing");
        rec.AddFrame(1100, "click", "data:image/jpeg;base64,FRAME1", "Export", pointerX: 400, pointerY: 200);
        rec.AddFrame(2000, "click", "data:image/jpeg;base64,SECRET_PW", "Enter password", isPassword: true);
        rec.AddFrame(2500, "deictic", "data:image/jpeg;base64,FRAME2", "Save button", pointerX: 600, pointerY: 300);

        var content = rec.BuildMultimodalContent();
        var serialized = content.ToJsonString();
        Check(serialized.IndexOf("FRAME1") < serialized.IndexOf("FRAME2") && serialized.IndexOf("FRAME2") < serialized.IndexOf("FRAME3"), "p21: frames sent in strict chronological order");
        Check(!serialized.Contains("SECRET_PW") && serialized.Contains("[password field hidden]"), "p21 security: password-field screenshot is never sent");
        Check(TeachRecording.PointerCircle(500, 250, 100, 50, 1000, 500, 500, 250) is { Cx: 200, Cy: 100 }, "p21: PointerCircle scales coordinates accurately");
        Check(TeachRecording.PointerCircle(10, 10, 100, 50, 1000, 500, 500, 250) == null, "p21 negative: out-of-view pointer returns null");

        // Cap frames at 8 while prioritizing clicks/deictic
        var many = new TeachRecording();
        for (int i = 1; i <= 12; i++) many.AddFrame(i * 100, i == 2 ? "click" : "screen_change", $"data:image/jpeg;base64,IMG{i:00}", $"S{i}");
        var capped = many.BuildMultimodalContent(maxFrames: 4);
        var imgCount = capped.Count(n => n?["type"]?.GetValue<string>() == "image_url");
        Check(imgCount == 4 && capped.ToJsonString().Contains("IMG02"), "p21: maxFrames cap preserves click frame and caps image count");

        // AgentEngine keeps multi-image recording alive even when a tool returns a normal screenshot!
        var tools = new ToolRegistry().Add(new ToolDef("look_screen", "l", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "l", (_, ctx) =>
        {
            ctx.PendingImage = "data:image/jpeg;base64,NEWSINGLE";
            return Task.FromResult("OK. Shot.");
        }));
        var ai = new FakeAi(n => n == 1 ? Call("look_screen") : Say("Tushundim."));
        var eng = new AgentEngine(tools, new Gate(), true, ai);
        eng.QueueRecording(rec);
        await foreach (var _ in eng.RunAsync("buni o‘rgan", default)) { }
        Check(ai.Bodies.Count == 2 && ai.Bodies[1].Contains("FRAME1") && ai.Bodies[1].Contains("FRAME2") && ai.Bodies[1].Contains("NEWSINGLE"), "p21 engine: multi-frame recording survives normal screenshot eviction during task");
        Check(!ai.Bodies[1].Contains("SECRET_PW"), "p21 engine security: password frame never appears in any request");

        // Part 22: save named recording skill with approval, reject unsafe/temp selectors, stop and ask if screen differs on replay
        var skill = new SavedRecordingSkill("Export report", [
            new("act", """{"name":"Export"}""", "Gradebook", "Export"),
            new("act", """{"name":"Save"}""", "Export Dialog", "Save")
        ], "2026-12-26");

        var denyCtx = new ToolContext { Gate = new Gate(false), OutputFolder = AppContext.BaseDirectory, Ct = default };
        bool refusedSave = false;
        try { await RecordedSkills.SaveAsync(skill, denyCtx); } catch (DeniedException) { refusedSave = true; }
        Check(refusedSave && RecordedSkills.Find("Export report") == null, "p22 safety: unapproved skill is not saved");

        var badShell = new SavedRecordingSkill("Evil", [new("run_powershell", "{}", "Terminal")], "2026-12-26");
        bool shellBlocked = false;
        try { await RecordedSkills.SaveAsync(badShell, new ToolContext { Gate = new Gate(true), OutputFolder = AppContext.BaseDirectory, Ct = default }); } catch (ToolException) { shellBlocked = true; }
        Check(shellBlocked, "p22 security: blocks run_powershell inside recorded skills");

        var badRef = new SavedRecordingSkill("Stale", [new("act", """{"ref":"e1"}""", "Word")], "2026-12-26");
        bool refBlocked = false;
        try { await RecordedSkills.SaveAsync(badRef, new ToolContext { Gate = new Gate(true), OutputFolder = AppContext.BaseDirectory, Ct = default }); } catch (ToolException) { refBlocked = true; }
        Check(refBlocked, "p22: rejects temporary ref selectors");

        var okCtx = new ToolContext { Gate = new Gate(true), OutputFolder = AppContext.BaseDirectory, Ct = default };
        await RecordedSkills.SaveAsync(skill, okCtx);
        var loaded = RecordedSkills.Find("Export report");
        Check(loaded != null && loaded.Steps.Count == 2, "p22: approved recording skill saved and reloaded");

        var ran = new List<string>();
        var replayTools = new ToolRegistry().Add(new ToolDef("act", "a", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "a", (a, _) => { ran.Add(a.Str("name")); return Task.FromResult("OK."); }));

        // Screen differs on step 2 -> MUST stop before step 2 runs and ask!
        int stepCheck = 0;
        var diffRes = await RecordedSkills.ReplayAsync(loaded!, replayTools, okCtx, _ =>
            Task.FromResult(++stepCheck == 1 ? ("Gradebook - Excel", "e1 [button] Export") : ("Different Window", "e2 [button] Delete")));
        Check(!diffRes.Completed && diffRes.StoppedAtStep == 2 && diffRes.Message.Contains("Screen differs") && ran.SequenceEqual(["Export"]), "p22 safety: replay stops immediately when window differs on step 2");

        // Control missing on step 1 -> stops before running anything!
        ran.Clear();
        var missingCtrl = await RecordedSkills.ReplayAsync(loaded!, replayTools, okCtx, _ => Task.FromResult(("Gradebook - Excel", "e1 [button] Cancel")));
        Check(!missingCtrl.Completed && missingCtrl.StoppedAtStep == 1 && ran.Count == 0, "p22 safety: replay stops when expected control is missing");

        // Matching screen -> completes all steps cleanly!
        stepCheck = 0;
        var fullOk = await RecordedSkills.ReplayAsync(loaded!, replayTools, okCtx, _ =>
            Task.FromResult(++stepCheck == 1 ? ("Gradebook - Excel", "Export") : ("Export Dialog", "Save")));
        Check(fullOk.Completed && fullOk.StepsRun == 2 && ran.SequenceEqual(["Export", "Save"]), "p22: matching screen completes all recorded steps");
    }
}
