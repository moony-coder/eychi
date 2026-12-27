using Eychi.Services;

static class Stage68Tests
{
    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var old = Autonomy.Level; Autonomy.Level = Autonomy.Full;
        ToolContext.Countdown = (_, _) => Task.FromResult(false);
        try
        {
            var ctx = new ToolContext { Gate = null!, OutputFolder = Path.GetTempPath(), Ct = default };
            bool denied = false;
            try { await ctx.Ask(new ApprovalRequest("t", "d", null, true)); } catch (DeniedException) { denied = true; }
            Check("full mode: cancelling the countdown stops a risky action", denied);
            await ctx.Ask(new ApprovalRequest("t", "d"));
            Check("full mode: an ordinary action has no countdown", true);
        }
        finally { ToolContext.Countdown = null; Autonomy.Level = old; }
    }
}
