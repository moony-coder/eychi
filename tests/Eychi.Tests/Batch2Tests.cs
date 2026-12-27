using Eychi.Models;
using Eychi.Services;

public static class Batch2Tests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Screen : IBrightness
    {
        public int Lag, Now = 100, Step = 1; private int _next = 100;
        public int Level { get { if (Lag > 0) Lag--; else Now = _next; return Now; } set { _next = value / Step * Step; Lag = 3; } }
    }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };

    public static async Task Run()
    {
        var reg = SkillRegistry.Standard();
        string Ids(string say) => reg.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";
        Check(Ids("dark mode") == "theme.set:dark" && Ids("включи светлую тему") == "theme.set:light", "batch2: theme");
        Check(Ids("zaryad qancha") == "battery.status:" && Ids("screenshot") == "screenshot.take:", "batch2: battery, screenshot");
        Check(Ids("telegramni yop") == "window.close:telegram" && Ids("switch to chrome") == "window.switch:chrome", "batch2: windows");
        Check(Ids("close tab").StartsWith("browser.") && !Ids("close the deal with Ali").StartsWith("window."), "batch2: close does not swallow other things");

        var tools = new ToolRegistry(); var answer = "";
        foreach (var name in new[] { "close_app", "system_control" })
            tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name, (_, _) => Task.FromResult(answer)));
        async Task<string?> Say(string say, string toolAnswer) { answer = toolAnswer; return await SkillExecutor.Run(reg.Match(say)!, tools, Ctx(), (_, _) => Task.CompletedTask); }
        Check(await Say("close telegram", "OK. Closed 1 window(s).") == "Telegram is closed.", "batch2: close verified");
        Check((await Say("close telegram", "Asked 1 window(s) to close; 1 still open."))!.Contains("still open"), "batch2: close not proven");
        Check(await Say("how much battery", "OK. Battery is at 63% (on battery).") == "Battery is at 63%.", "batch2: battery number");

        // brightness that arrives late is not a failure; a screen with coarse steps reports what it reached
        var screen = new Screen();
        var b = new ToolRegistry(); BrightnessTool.Register(b, screen);
        async Task<string> Set(string json) => await ToolRunner.Run(b.Find("set_brightness")!, System.Text.Json.JsonDocument.Parse(json).RootElement.Clone(), Ctx());
        Check((await Set("""{"level":80}""")).Contains("to 80%"), "brightness: waits for the screen");
        screen.Step = 30;
        Check((await Set("""{"level":45}""")).Contains("to 30%"), "brightness: nearest level is reported truthfully");

        Check(ActionChecks.OnlyWrite("Men ayayman deb yoz.") && ActionChecks.OnlyWrite("напиши привет"), "send: write only");
        Check(!ActionChecks.OnlyWrite("salom deb yozib yubor") && !ActionChecks.OnlyWrite("Mirfayzga tashla") && !ActionChecks.OnlyWrite("davom et"), "send: send words pass");

        var mouse = new RealMouse { Watching = true };
        mouse.Moved(500, 0, injected: true);
        Check(!mouse.Took(150), "mouse: program movement is not the person");
        mouse.Moved(200, 0, injected: false);
        Check(mouse.Took(150), "mouse: a real hand is seen");
        mouse.Mark();
        Check(!mouse.Took(150) && new RealMouse().Took(150), "mouse: mark resets; without the hook the old rule stays");
    }
}
