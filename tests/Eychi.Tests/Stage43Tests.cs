using System.Text.Json;
using Eychi.Services;

static class Stage43Tests
{
    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var W = Recovery.Way.Toggle;
        Check("retry: a plain button is never pressed twice", Recovery.For("click", "button") == Recovery.Way.None && Recovery.For("click", "menu") == Recovery.Way.None);
        Check("retry: double and right click are left alone", Recovery.For("double_click", "checkbox") == Recovery.Way.None);
        Check("retry: unchanged native checkbox", Recovery.Retry(W, "Win32", "Off", "Off"));
        Check("retry: not when it changed, on the web, or unknown", !Recovery.Retry(W, "Win32", "Off", "On") && !Recovery.Retry(W, "Chrome", "Off", "Off") && !Recovery.Retry(W, "WPF", null, null));
        Check("retry: a selected tab or open list is fine", !Recovery.Retry(Recovery.Way.Select, "WPF", "selected", "selected") && !Recovery.Retry(Recovery.Way.Expand, "WPF", "open", "open")
            && Recovery.Retry(Recovery.Way.Expand, "WPF", "collapsed", "collapsed"));

        TaskLog.Clear();
        var engine = new AgentEngine(new ToolRegistry(), new Gate(), true, new Refuses());
        await foreach (var _ in engine.RunAsync("key sk-abcdefgh12345678 card 8600 1234 5678 9012", default)) { }
        var lines = File.ReadAllLines(TaskLog.FilePath);
        var e = JsonDocument.Parse(lines[^1]).RootElement;
        Check("log: one line per task, with the outcome", lines.Length == 1 && e.GetProperty("Outcome").GetString() == "error" && e.GetProperty("AiCalls").GetInt32() == 1);
        Check("log: keys and card numbers are hidden", !lines[0].Contains("abcdefgh12345678") && !lines[0].Contains("8600 1234"));
        ActivityLog.Clear();
        Check("log: clearing history clears it too", !File.Exists(TaskLog.FilePath));
    }

    private sealed class Refuses : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StringContent("{}") });
    }

    private sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
}
