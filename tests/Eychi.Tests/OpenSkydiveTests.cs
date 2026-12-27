using System.Text.Json;
using Eychi.Services;

/// <summary>The safety rules ported from openSkydive. Cases follow its test_hands_off.py and test_redact.py;
/// openskydive-risk-cases.tsv holds what its original gate.py answers for the strings in its own tests.</summary>
static class OpenSkydiveTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    private sealed class Deny : IUserGate
    {
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(false);
    }

    public static async Task Run()
    {
        int total = 0, wrong = 0;
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "openskydive-risk-cases.tsv")))
        {
            var p = line.Split('\t');
            if (p.Length != 4) continue;
            total++;
            bool got = p[0] == "E" ? RiskWords.Element(p[1], p[3]) : RiskWords.Text(p[3]);
            if (got != (p[2] == "1") && ++wrong <= 15) Console.WriteLine($"     differs: {p[0]} {p[1]} «{p[3]}» python={p[2]}");
        }
        Check(total > 2000 && wrong == 0, $"risk words answer like openSkydive's gate.py ({total - wrong}/{total})");

        double now = 100, lastInput = 0;
        var hands = new HandsOff(() => now - lastInput, () => now);
        lastInput = 100.3; now = 100.4; Check(!hands.UserActive(), "hands: the press that started the task does not count");
        now = 104; lastInput = 103.5; Check(hands.UserActive(), "hands: a later press is the person's");
        now = 110; hands.Acting(); lastInput = 110.2; now = 110.3; Check(!hands.UserActive(), "hands: Eychi's own input during a step does not count");
        hands.Acted(); now = 111; Check(!hands.UserActive(), "hands: nor just after the step");
        now = 112; lastInput = 111.8; Check(hands.UserActive(), "hands: input after the step counts");
        now = 120; Check(!hands.UserActive(), "hands: quiet for 3 s is free again");
        hands.Started(); lastInput = 120.1; now = 120.2; Check(!hands.UserActive(), "hands: answering a question does not count");
        now = 130; lastInput = 129.9;
        using var stop = new CancellationTokenSource(300);
        var busy = new HandsOff(() => 0.1, () => now);
        now += 10;
        bool cancelled = false;
        try { await busy.WaitUntilFree(stop.Token); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "hands: Esc ends the wait");

        bool ran = false;
        var tool = new ToolDef("press_keys", "", Arg.Schema("{\"type\":\"object\"}"), _ => "keys", (_, _) => { ran = true; return Task.FromResult("OK"); });
        double t = 50;
        var ctx = new ToolContext { Gate = new Deny(), OutputFolder = Path.GetTempPath(), Ct = new CancellationTokenSource(400).Token,
            Hands = new HandsOff(() => 0.0, () => t) };
        t = 60; // past the start grace, and the desk is in use
        try { await ToolRunner.Run(tool, JsonDocument.Parse("{}").RootElement, ctx); } catch (OperationCanceledException) { }
        Check(!ran, "hands: an input tool does not run while the person is using the desk");

        Check(TerminalGuard.RunsCommands("CASCADIA_HOSTING_WINDOW_CLASS", "WindowsTerminal") && TerminalGuard.RunsCommands("ConsoleWindowClass", "x")
            && TerminalGuard.RunsCommands("#32770", "explorer") && TerminalGuard.RunsCommands("any", "powershell_ise"), "terminal: consoles, Run box and ISE");
        Check(!TerminalGuard.RunsCommands("#32770", "notepad") && !TerminalGuard.RunsCommands("Notepad", "notepad") && !TerminalGuard.RunsCommands("CabinetWClass", "explorer"), "terminal: ordinary windows are left alone");
        Check(new[] { "enter", "ctrl+enter", "ctrl+v", "ctrl+shift+v", "shift+insert" }.All(TerminalGuard.RunsOrPastes)
            && !new[] { "tab", "ctrl+c", "v", "up" }.Any(TerminalGuard.RunsOrPastes), "terminal: which keys run or paste");

        var secret = "sk-0123456789abcdef0123456789abcdef";
        Check(!Redact.Scrub($"401 for {secret}").Contains(secret), "redact: a model key");
        Check(Redact.Scrub("Authorization: Bearer abcdef1234567890abcdef") == "Authorization: Bearer [redacted]", "redact: a bearer token");
        Check(Redact.Scrub("http://me:hunter22@proxy:8080") == "http://me:[redacted]@proxy:8080", "redact: a proxy password");
        Check(Redact.Scrub("press ctrl+shift+n, keyboard shortcut") == "press ctrl+shift+n, keyboard shortcut", "redact: ordinary words stay");
    }
}
