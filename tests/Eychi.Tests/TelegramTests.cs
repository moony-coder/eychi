using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi.Models;
using Eychi.Services;

public static class TelegramTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };

    /// <summary>A pretend Telegram: ctrl+0 opens Saved Messages (unless broken), the Send button exists only with text in the box.</summary>
    static (ToolRegistry Tools, List<string> Calls) Telegram(bool shortcutWorks = true)
    {
        var tools = new ToolRegistry(); var calls = new List<string>(); var chat = "Mirfayz"; var box = "";
        void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
            tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                (a, _) => { calls.Add(name + " " + a.GetRawText()); return Task.FromResult(run(a)); }));
        Add("switch_window", _ => "OK. In front now: \u200E" + chat + ".");
        Add("launch_app", _ => "OK.");
        Add("press_keys", _ => { if (shortcutWorks) chat = "Saved Messages"; return "OK."; });
        Add("paste_text", a => { box += a.GetProperty("text").GetString(); return "OK."; });
        Add("screen_snapshot", _ => "e1 [edit] Write a message... (bottom)\n" + (box.Length > 0 ? "e35 [button] Send" : "e36 [button] Record voice message"));
        Add("act", _ => { box = ""; return "OK."; });
        return (tools, calls);
    }

    /// <summary>A Telegram with a search: ctrl+f, type a name, Enter opens the first chat that contains it.</summary>
    static (ToolRegistry Tools, List<string> Calls, Func<string> Chat) WithContacts(params string[] contacts)
    {
        var tools = new ToolRegistry(); var calls = new List<string>(); var chat = "Ali"; var box = ""; var search = ""; var searching = false;
        void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
            tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                (a, _) => { calls.Add(name + " " + a.GetRawText()); return Task.FromResult(run(a)); }));
        Add("switch_window", _ => "OK. In front now: \u200E" + chat + ".");
        Add("launch_app", _ => "OK.");
        Add("press_keys", a =>
        {
            var k = a.GetProperty("keys").GetString();
            if (k == "ctrl+0") { chat = "Saved Messages"; searching = false; }
            else if (k == "esc") { chat = "Telegram"; searching = false; }
            else if (k == "ctrl+a backspace") box = "";
            else if (k is "ctrl+pagedown" or "ctrl+pageup") chat = contacts[(Array.IndexOf(contacts, chat) + 1) % contacts.Length];
            else if (k == "ctrl+f") { searching = true; search = ""; }
            else if (k == "enter" && searching && contacts.FirstOrDefault(c => c.Contains(search, StringComparison.OrdinalIgnoreCase)) is { } hit) { chat = hit; searching = false; }
            return "OK.";
        });
        Add("paste_text", a => { var t = a.GetProperty("text").GetString()!; if (searching) search = t; else box += t; return "OK."; });
        Add("screen_snapshot", _ => box.Length > 0 ? "e35 [button] Send" : "e36 [button] Record voice message");
        Add("act", _ => { box = ""; return "OK."; });
        return (tools, calls, () => chat);
    }

    public static async Task Run()
    {
        var reg = SkillRegistry.Standard();
        string Ids(string say) => reg.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";
        async Task<string?> Say(SkillRegistry r, ToolRegistry tools, string say) =>
            r.Match(say) is { } plan ? await SkillExecutor.Run(plan, tools, Ctx(), (_, _) => Task.CompletedTask) : "NO MATCH";

        Check(Ids("Save it messagesga salom deb yoz.") == "telegram.saved_write:salom", "telegram: text for Saved Messages");
        Check(Ids("Saved messagesga salom deb yoz va yubor") == "telegram.saved_write:salom+telegram.send:", "telegram: write and send");
        Check(Ids("Save it messagesga xabar yoz.") == "telegram.saved_open:", "telegram: no text yet");
        Check(Ids("oynani kichraytir") == "window.smaller:" && Ids("Oynani maydaroq qilgin-da.") == "window.smaller:", "windows: smaller is not minimized");
        Check(Ids("oynani yig‘") == "window.minimize:" && Ids("Katta qil.") == "window.maximize:", "windows: minimize and maximize");

        Check(Ids("Saqlangan xabarlarga salom yoz.") == "telegram.saved_write:salom", "telegram: write without deb");
        var (tools, calls) = Telegram();
        var r = SkillRegistry.Standard();
        Check(await Say(r, tools, "salom deb yoz") == null && calls.Count == 0, "telegram: a bare 'write' touches nothing when nothing was asked");
        Check(await Say(r, tools, "yubor") == null && calls.Count == 0, "telegram: a bare 'send' touches nothing when nothing was written");
        Check((await Say(r, tools, "saved messagesga xabar yoz"))!.Contains("Nima deb"), "telegram: asks for the text");
        Check((await Say(r, tools, "salom deb yoz"))!.Contains("yuborilmadi") && !calls.Any(c => c.StartsWith("act")), "telegram: writes without sending");
        Check(await Say(r, tools, "yubor") == "Yuborildi." && calls.Count(c => c.StartsWith("act")) == 1, "telegram: send is proven");

        Check(Ids("telegramda Mirfayzga salom deb yoz va yubor") == "telegram.chat_write:Mirfayz,salom+telegram.send:", "contacts: name and text");
        Check(Ids("telegramda Oybekka salom yoz") == "telegram.chat_write:Oybek,salom" && Ids("telegramda saqlangan xabarlarga salom yoz") == "telegram.saved_write:salom", "contacts: -ka ending; Saved Messages is not a person");
        var (pc, log, open) = WithContacts("MIRFAYZ", "Alisher");
        var reg2 = SkillRegistry.Standard();
        Check((await Say(reg2, pc, "telegramda Mirfayzga salom deb yoz"))!.Contains("MIRFAYZ") && open() == "MIRFAYZ" && !log.Any(c => c.StartsWith("act")), "contacts: written to the named chat, not sent");
        Check(await Say(reg2, pc, "yubor") == "Yuborildi.", "contacts: send");
        (pc, log, open) = WithContacts("Alisher");
        Check((await Say(SkillRegistry.Standard(), pc, "telegramda Alига salom yoz".Replace("Alига", "Aliga")))!.Contains("topmadim")
              && !log.Any(c => c.StartsWith("paste_text") && c.Contains("salom")), "contacts: a similar name gets nothing");
        (pc, log, open) = WithContacts("MIRFAYZ", "Alisher");
        var reg3 = SkillRegistry.Standard();
        await Say(reg3, pc, "telegramda Mirfayzga salom yoz");
        await Say(reg3, pc, "telegramda Alisherni och");
        Check((await Say(reg3, pc, "yubor"))!.Contains("Yubormadim") && !log.Any(c => c.StartsWith("act")), "contacts: never sends in another chat");
        Check(ActionChecks.IsChatSearchWindow("\u200ESaved Messages") && ActionChecks.IsChatSearchWindow("Telegram (3)") && !ActionChecks.IsChatSearchWindow("MIRFAYZ"), "contacts: search Enter only where it cannot reach a person");

        Check(Ids("telegramda Mirfayzga salom yozib yubor") == "telegram.send_now:Mirfayz,salom" && Ids("telegramda Mirfayzga salom deb yoz va yubor") == "telegram.chat_write:Mirfayz,salom+telegram.send:", "more: send at once, or write then send");
        Check(Ids("shu chatga salom deb yoz") == "telegram.write_here:salom" && Ids("keyingi chat") == "telegram.next_chat:" && Ids("chatni yop") == "telegram.close_chat:", "more: this chat, next chat, close chat");
        Check(Ids("yozganni o‘chir") == "telegram.clear:" && Ids("telegramni yop") == "window.close:telegram", "more: erase the draft is not closing Telegram");

        (pc, log, open) = WithContacts("MIRFAYZ", "Alisher");
        var reg4 = SkillRegistry.Standard();
        Check(await Say(reg4, pc, "Mirfayzga salom yoz") == null && log.Count == 0, "more: an unknown name without 'telegramda' touches nothing");
        Check((await Say(reg4, pc, "telegramda Mirfayzga salom yozib yubor"))!.Contains("yuborildi") && log.Count(c => c.StartsWith("act")) == 1, "more: write and send in one");
        Check((await Say(reg4, pc, "Mirfayzga rahmat yoz"))!.Contains("MIRFAYZ"), "more: a known name needs no 'telegramda'");
        Check((await Say(reg4, pc, "yozganni o‘chir"))!.Contains("o‘chirildi"), "more: the draft is erased");
        Check((await Say(reg4, pc, "keyingi chat"))!.Contains("Alisher"), "more: next chat is named");
        Check((await Say(reg4, pc, "qaysi chat ochiq"))!.Contains("Alisher"), "more: which chat");
        Check((await Say(reg4, pc, "chatni yop"))!.Contains("yopildi") && (await Say(reg4, pc, "shu chatga salom yoz"))!.Contains("ochiq chat yo‘q"), "more: nothing is written with no chat open");
        Check(TelegramSkills.IsChat("Мирфайз", "Mirfayz"), "more: Cyrillic chat name, Latin voice");

        Check(Ids("youtubeni yop") == "youtube.close:" && Ids("videoni qaytib qo‘y") == "youtube.play:" && Ids("videoga layk bos") == "youtube.like:", "log: close tab, play again, like");
        Check(YouTubeSkills.VideoCandidates(BrowserSkills.ParseSnapshot("e1 [link] UR · Cristiano Verified @cristiano\ne2 [link] CR7 Airlines goals")).Count == 1, "log: a channel is not a video");
        Check(DoneCheck.Check("Video qaytadan ijro etilmoqda.", []) == DoneCheck.Doubt.NothingDone && DoneCheck.Check("Yorug‘lik 0% qilindi.", []) == DoneCheck.Doubt.NothingDone, "log: 'done' with no action is caught");
        Check(FastPath.TryFollowUp("0% qilish.", "set_brightness") != null, "log: '0% qilish' is understood");

        (tools, calls) = Telegram(shortcutWorks: false);
        Check((await Say(SkillRegistry.Standard(), tools, "saved messagesga salom deb yoz"))!.Contains("ocha olmadim") && !calls.Any(c => c.StartsWith("paste_text")), "telegram: never types into the wrong chat");

        // Part 13: per-app notes loaded only for the active front app
        Check(AppNotes.For("telegram|Ali Valiyev") == AppNotes.Telegram && AppNotes.Telegram.Length <= 300, "p13: Telegram chat title loads short Telegram note");
        Check(AppNotes.For("chrome|YouTube - Google Chrome") == AppNotes.Browser && AppNotes.For("msedge|Docs") == AppNotes.Browser, "p13: Chrome/Edge load browser note");
        Check(AppNotes.For("winword|telegram_notes.docx - Word") == AppNotes.Word, "p13: process name wins over misleading filename");
        Check(AppNotes.For("excel|grades.xlsx - Excel") == AppNotes.Excel && AppNotes.For("explorer|Downloads") == AppNotes.Explorer, "p13: Excel and Explorer load their own notes");
        Check(AppNotes.For("notepad|excel_telegram.txt - Notepad") == null && AppNotes.For(null) == null && AppNotes.For("") == null, "p13 negative: unrelated app or null loads no note");
        Check(AppNotes.For("Saved Messages - Telegram Desktop") == AppNotes.Telegram, "p13: title fallback works when process is omitted");

        var oldFront = AgentEngine.FrontApp;
        try
        {
            AgentEngine.FrontApp = () => "telegram|Saved Messages";
            var ai13 = new AppNoteAi();
            var eng13 = new AgentEngine(new ToolRegistry(), new Gate(), true, ai13);
            await foreach (var _ in eng13.RunAsync("salom", default)) { }
            Check(ai13.LastBody.Contains("APP NOTE (Telegram)") && !ai13.LastBody.Contains("APP NOTE (Excel)") && !ai13.LastBody.Contains("APP NOTE (Word)"), "p13 engine: injects only Telegram note when Telegram is in front");
            AgentEngine.FrontApp = () => "notepad|Untitled";
            await foreach (var _ in eng13.RunAsync("yana", default)) { }
            Check(!ai13.LastBody.Contains("APP NOTE ("), "p13 engine: injects zero app notes for unknown app");
        }
        finally { AgentEngine.FrontApp = oldFront; }
    }

    sealed class AppNoteAi : HttpMessageHandler
    {
        public string LastBody = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            LastBody = await req.Content!.ReadAsStringAsync(ct);
            var body = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = "ok" } }) }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
