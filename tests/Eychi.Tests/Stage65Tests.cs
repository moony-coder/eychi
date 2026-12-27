using System.Text.Json;
using Eychi.Services;

static class Stage65Tests
{
    private sealed class Counter : IUserGate
    {
        public int Asked;
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) { Asked++; return Task.FromResult(false); }
    }

    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var old = Autonomy.Level; Autonomy.Level = Autonomy.Auto;
        try
        {
            int ran = 0;
            ToolDef Tool(string n) => new(n, "", Arg.Schema("{}"), _ => n, (a, c) => { ran++; return Task.FromResult("OK"); });
            var gate = new Counter();
            var ctx = new ToolContext { Gate = gate, OutputFolder = Path.GetTempPath(), Ct = default };
            using var empty = JsonDocument.Parse("{}");
            await ToolRunner.Run(Tool("remember"), empty.RootElement, ctx);
            Check("no outside text: remember runs without asking", gate.Asked == 0 && ran == 1);
            await ToolRunner.Run(Tool("fetch_url"), empty.RootElement, ctx);
            var result = await ToolRunner.Run(Tool("remember"), empty.RootElement, ctx);
            Check("after a web read: remember asks, and a refusal stops it", gate.Asked == 1 && ran == 2 && result.StartsWith("DENIED"));
        }
        finally { Autonomy.Level = old; }
    }
}
