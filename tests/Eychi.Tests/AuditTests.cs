using System.Text.Json.Nodes;
using Eychi;
using Eychi.Services;

public static class AuditTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static JsonObject M(string role, string text) => new() { ["role"] = role, ["content"] = text };

    sealed class Refuse : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(false); }
    sealed class Offline : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Calls++; return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized)); }
    }

    public static async Task Run()
    {
        // a "no" during a saved shortcut ends the task instead of sending it to the AI to ask again
        var tools = new ToolRegistry().Add(new ToolDef("launch_app", "x", Arg.Schema("""{"type":"object"}"""), _ => "x",
            (a, ctx) => throw new DeniedException()));
        const string ask = "audit replay refusal zzz qqq";
        Replay.Save(ask, [new("launch_app", "{}")]);
        var net = new Offline();
        var engine = new AgentEngine(tools, new Refuse(), false, net);
        var seen = new List<Eychi.Models.TaskProgress>();
        await foreach (var p in engine.RunAsync(ask, default))
        {
            seen.Add(p);
            engine.Reset(); // pressed while the task runs: must wait, not clear the list in use
        }
        Check(net.Calls == 0 && seen[^1].Detail == "Ruxsat berilmadi.", "replay: a refusal ends the task with no AI call");
        Check(!engine.HasContext, "reset: a reset asked during a task happens when it ends");
        Replay.Save(ask, null);

        // partial and final words of one phrase, on two threads, act once
        using var inside = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        int stops = 0, asks = 0;
        var brain = new VoiceBrain { EarlyAct = true, IsBusy = () => { if (Interlocked.Increment(ref asks) == 1) { inside.Set(); go.Wait(2000); } return true; } };
        brain.StopRequested += () => Interlocked.Increment(ref stops);
        var seq = brain.BeginPhrase();
        var early = Task.Run(() => brain.OnPartial(seq, "to‘xta", 0));
        inside.Wait(2000);
        var final = Task.Run(() => brain.OnFinal(seq, "to‘xta"));
        await Task.Delay(100); go.Set();
        await Task.WhenAll(early, final);
        Check(stops == 1, "voice: one phrase stops the task once");

        var history = new List<JsonObject>();
        for (int i = 0; i < 60; i++) { history.Add(M("user", "old " + i)); history.Add(M("assistant", "ok")); }
        var request = M("user", "current");
        history.Add(request); history.Add(M("assistant", "working"));
        AgentEngine.TrimHistory(history, request, 60_000);
        Check(history.Count <= 100 && history.Contains(request), "trim: keeps the current request within the cap");
        Check(history[0]["role"]!.GetValue<string>() == "user", "trim: history still starts with a user turn");

        var longTask = new List<JsonObject> { request };
        for (int i = 0; i < 130; i++) longTask.Add(M("assistant", "step " + i));
        AgentEngine.TrimHistory(longTask, request, 60_000);
        Check(longTask.Count == 131 && longTask[0] == request, "trim: a long current task is never cut from the front");
    }
}
