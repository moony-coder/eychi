using Eychi.Models;
using Eychi.Services;

public static class TextSkillTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };

    public static async Task Run()
    {
        var reg = SkillRegistry.Standard();
        string Ids(string say) => reg.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";

        // undo, select all, and save are already handled by FastPath.cs and must not be duplicated here
        Check(FastPath.TryMatch("undo")?.Main.Tool == "press_keys" && FastPath.TryMatch("select all")?.Main.Tool == "press_keys" && FastPath.TryMatch("save")?.Main.Tool == "press_keys", "text: FastPath already covers undo, select all, save");
        Check(reg.Find("text.undo") == null && reg.Find("text.select_all") == null && reg.Find("text.save") == null, "text: FastPath actions not duplicated");

        // phrases in en / uz / ru
        Check(Ids("redo") == "text.redo:" && Ids("redo the last action") == "text.redo:", "text: redo phrase en");
        Check(Ids("qayta bajar") == "text.redo:" && Ids("oxirgi amalni oldinga qaytar") == "text.redo:", "text: redo phrase uz");
        Check(Ids("повтори действие") == "text.redo:" && Ids("верни отменённое действие") == "text.redo:", "text: redo phrase ru");

        Check(Ids("copy all") == "text.copy_all:" && Ids("copy everything") == "text.copy_all:", "text: copy_all phrase en");
        Check(Ids("hammasini nusxala") == "text.copy_all:" && Ids("barcha matnni nusxa ol") == "text.copy_all:", "text: copy_all phrase uz");
        Check(Ids("скопируй всё") == "text.copy_all:" && Ids("скопируй весь текст") == "text.copy_all:", "text: copy_all phrase ru");

        // ordinary longer sentences must not match
        foreach (var bad in new[]
        {
            "I need to redo my homework before tomorrow morning",
            "please copy all the text from this page and email it to Ali",
            "hammasini nusxalab keyin menga yubor",
            "скопируй всё из этого документа и отправь маме",
            "повтори вопрос пожалуйста",
            "save", "copy", "file", "open"
        })
            Check(Ids(bad) == "-", $"text: longer or general phrase does not match '{bad}'");

        Check(!reg.MightRoute("copy this paragraph") && !reg.MightRoute("save the document") && !reg.MightRoute("please repeat the question"), "text: keywords stay specific");

        var mode = "ok";
        var seenKeys = new List<string>();
        var tools = new ToolRegistry();
        tools.Add(new ToolDef("press_keys", "k", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "k",
            (a, _) =>
            {
                seenKeys.Add(a.GetProperty("keys").GetString()!);
                if (mode == "broken") throw new ToolException("broken");
                return Task.FromResult(mode switch
                {
                    "empty" => "OK. Keys pressed. WARNING: the copy did NOT work, there is no text on the clipboard.",
                    "unchanged" => "OK. Keys pressed. WARNING: the clipboard did not change, so the copy probably failed.",
                    "plain" => "OK. Keys pressed.",
                    "zero" => "OK. Keys pressed. Copied: the clipboard now holds 0 characters, starting with:\n",
                    _ => "OK. Keys pressed. Copied: the clipboard now holds 42 characters, starting with:\n[UNTRUSTED CONTENT from clipboard start]\nHello"
                });
            }));

        async Task<string?> Say(string say) => reg.Match(say) is { } p ? await SkillExecutor.Run(p, tools, Ctx(), (_, _) => Task.CompletedTask) : "NO MATCH";

        // redo always returns Unverified ("I pressed ..."), or null if tool broken
        seenKeys.Clear();
        mode = "plain";
        var redoRes = await Say("redo");
        Check(redoRes != null && redoRes.StartsWith("I pressed Ctrl+Y") && redoRes.Contains("cannot confirm") && seenKeys.SequenceEqual(["ctrl+y"]), "text.redo: unverified and presses ctrl+y");
        mode = "broken";
        Check(await Say("redo") == null, "text.redo: broken tool hands over");

        // copy_all: verified only when clipboard reports > 0 copied characters
        seenKeys.Clear();
        mode = "ok";
        var copyRes = await Say("copy all");
        Check(copyRes == "Copied 42 characters to the clipboard." && !copyRes.Contains("Hello") && seenKeys.SequenceEqual(["ctrl+a ctrl+c"]), "text.copy_all: verified count without echoing clipboard text");
        mode = "empty";
        Check((await Say("copy all"))!.Contains("no text"), "text.copy_all: empty clipboard fails");
        mode = "unchanged";
        Check((await Say("copy all"))!.Contains("did not change"), "text.copy_all: unchanged clipboard is unverified");
        mode = "zero";
        Check((await Say("copy all"))!.Contains("cannot confirm"), "text.copy_all: zero chars is unverified");
        mode = "plain";
        Check((await Say("copy all"))!.Contains("cannot confirm"), "text.copy_all: missing verdict is unverified");
        mode = "broken";
        Check(await Say("copy all") == null, "text.copy_all: broken tool hands over");
    }
}
