using System.Text.Json;
using Eychi.Services;

static class FlowTests
{
    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var reg = new ToolRegistry();
        int looks = 0;
        ToolDef Fake(string n, Func<string> run) => new(n, n, new(), _ => n, (_, _) => Task.FromResult(run()));
        reg.Add(Fake("press_keys", () => "OK. Window title now: «New»"));
        reg.Add(Fake("act", () => ++looks < 3 ? throw new ToolException("No control named 'Send'.") : "OK. Clicked."));
        BatchTools.Register(reg);
        var ctx = new ToolContext { Gate = null!, OutputFolder = "", Ct = default };
        using var d = JsonDocument.Parse("""{"actions":[{"tool":"press_keys","keys":"enter"},{"tool":"act","name":"Send"}]}""");
        var result = await ToolRunner.Run(reg.Find("batch")!, d.RootElement, ctx);
        Check("flow waits for a control on the next screen", result.StartsWith("OK.") && looks == 3);
        Check("waiting leaves no failure in the trace", ctx.Trace.All(t => t.Result.StartsWith("OK")));
    }
}
