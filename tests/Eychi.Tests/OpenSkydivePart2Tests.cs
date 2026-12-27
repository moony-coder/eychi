using System.Text.Json;
using Eychi.Models;
using Eychi.Services;

/// <summary>Dry run, the screen edge colour and the waiting signal.</summary>
static class OpenSkydivePart2Tests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    private sealed class Deny : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(false); }

    public static async Task Run()
    {
        Check(DryRun.TryStrip("sinov rejimi: chrome'ni och", out var a) && a == "chrome'ni och", "dry: Uzbek prefix");
        Check(DryRun.TryStrip("Dry run, open Word", out var b) && b == "open Word", "dry: English prefix");
        Check(!DryRun.TryStrip("sinov ishi tuz", out var c) && c == "sinov ishi tuz", "dry: a test paper is not a dry run");
        Check(!DryRun.TryStrip("sinov rejimi", out _), "dry: the words alone are an ordinary request");
        Check(FastPath.TryMatch("sinov rejimi chrome'ni och") == null && FastPath.TryMatch("dry run open chrome") == null, "dry: no early or instant action on a dry request");

        var changing = new[] { "act", "type_text", "press_keys", "paste_text", "mouse_click", "launch_app", "run_powershell", "file_operation",
            "office_write", "create_document", "remember", "clipboard_set", "web_page_click", "web_page_type", "set_volume", "a_tool_added_later" };
        Check(!changing.Any(DryRun.MayRun), "dry: nothing that changes the computer may run");

        int ran = 0;
        ToolDef Tool(string name) => new(name, "", Arg.Schema("{\"type\":\"object\"}"), _ => name + " label", (_, _) => { ran++; return Task.FromResult("OK"); });
        var args = JsonDocument.Parse("{}").RootElement;
        var ctx = new ToolContext { Gate = new Deny(), OutputFolder = Path.GetTempPath(), Ct = default, Dry = true };
        var held = await ToolRunner.Run(Tool("run_powershell"), args, ctx);
        Check(ran == 0 && held.StartsWith("DRY RUN") && ctx.Held.SequenceEqual(["run_powershell label"]), "dry: an action is held back and listed");
        await ToolRunner.Run(Tool("read_file"), args, ctx);
        Check(ran == 1, "dry: reading still works");

        Check(ScreenEdge.For(EychiState.Working, false, false) == EdgeColor.Working && ScreenEdge.For(EychiState.Thinking, false, true) == EdgeColor.Dry, "edge: working and dry");
        Check(ScreenEdge.For(EychiState.Approval, false, false) == EdgeColor.Waiting && ScreenEdge.For(EychiState.Working, true, false) == EdgeColor.Waiting, "edge: amber when it is your move");
        Check(ScreenEdge.For(EychiState.Done, false, false) == EdgeColor.None && ScreenEdge.For(EychiState.Idle, false, true) == EdgeColor.None, "edge: none when idle");

        var seen = new List<bool>();
        void Note(bool w) => seen.Add(w);
        HandsOff.Waiting += Note;
        double now = 10, idle = 0;
        var hands = new HandsOff(() => idle, () => now);
        now = 20;
        var waiting = hands.WaitUntilFree(default);
        await Task.Delay(50);
        idle = 5;
        await waiting;
        HandsOff.Waiting -= Note;
        Check(seen.SequenceEqual([true, false]), "hands: the app is told when a step starts and stops waiting");
    }
}
