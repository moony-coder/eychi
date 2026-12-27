using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// Telegram Desktop: Saved Messages (ctrl+0) and chats by name (ctrl+f from there). Writing never sends.
/// Proof: the window title is the open chat, and the "Send" button appears only when the box has text.
/// </summary>
public static class TelegramSkills
{
    private const string Saved = "(?:save(?:d| it)? messages?|saqlangan xabarlar)";
    private static readonly Regex SavedTitle = new("Saved Messages|Избранное|Saqlangan xabarlar", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SendButton = new(@"^(?:send(?: message)?|отправить(?: сообщение)?|yuborish)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Keys = ["saved message", "save it message", "saqlangan xabar"];

    /// <summary>What the last command left open, so a bare "yubor" or "salom deb yoz" means this chat and nothing else.</summary>
    private sealed class Memory
    {
        public DateTime Asked, Written;
        public string AskedName = "", Chat = ""; // who to write to after the question; the chat that holds the unsent text
        public bool Clean; // the box was empty before Eychi wrote, so clearing it destroys nothing of the user's
        public readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase); // names opened before: no "telegramda" needed
        public static bool Fresh(DateTime at, int seconds) => (DateTime.UtcNow - at).TotalSeconds < seconds;
    }

    public static IEnumerable<Skill> All()
    {
        var memory = new Memory();

        yield return new Skill("telegram.saved_write", "write (not send) text into Telegram Saved Messages", ["text"], Keys,
            [
                new("uz", "(?:telegramda )?" + Saved + "(?:ga)? (?!xabar yoz$)(?<text>.+?) (?:deb )?yoz"),
                new("en", "(?:write|type) (?<text>.+) (?:in|to) " + Saved),
                new("en", "(?:in|to) " + Saved + " (?:write|type) (?<text>.+)"),
                new("ru", "(?:напиши )?в избранное (?:напиши )?(?<text>.+)"),
            ],
            async run =>
            {
                if (await OpenSaved(run) is { } problem) return problem;
                return await Write(run, memory, SavedName);
            });

        yield return new Skill("telegram.saved_open", "open Telegram Saved Messages to write something there", [], Keys,
            [
                new("uz", Saved + "(?:ga)? (?:xabar )?yoz"),
                new("uz", Saved + "(?:ni)? och"),
                new("en", "open " + Saved),
                new("ru", "открой избранное"),
            ],
            async run =>
            {
                if (await OpenSaved(run) is { } problem) return problem;
                memory.Asked = DateTime.UtcNow;
                memory.AskedName = "";
                return run.Verified(new("Saved Messages is open. What should I write?", "Saved Messages ochiq. Nima deb yozay?", "Избранное открыто. Что написать?"));
            });

        yield return new Skill("telegram.chat_write", "write (not send) text to a person or group in Telegram", ["name", "text"], ChatKeys,
            [
                new("uz", "telegramda (?<name>.+?)(?:ga|ka|qa) (?!xabar yoz$)(?<text>.+?) (?:deb )?yoz"),
                new("en", "(?:in|on) telegram,? (?:write|type) to (?<name>[^:,]+)[:,] (?<text>.+)"),
                new("en", "(?:write|type) (?<text>.+) to (?<name>.+?) (?:in|on) telegram"),
                new("ru", "в телеграм(?:е)? напиши в чат (?<name>[^:,]+)[:,] (?<text>.+)"),
            ],
            async run =>
            {
                var (chat, problem) = await OpenChat(run, run.Arg("name"));
                if (problem != null) return problem;
                memory.Known.Add(run.Arg("name"));
                return await Write(run, memory, chat);
            });

        yield return new Skill("telegram.chat_open", "open a person's or group's chat in Telegram", ["name"], ChatKeys,
            [
                new("uz", "telegramda (?<name>.+?)(?: chatini|ni) och"),
                new("en", "open (?:the )?chat with (?<name>.+?) (?:in|on) telegram"),
                new("ru", "в телеграм(?:е)? открой чат (?<name>.+)"),
            ],
            async run =>
            {
                var (chat, problem) = await OpenChat(run, run.Arg("name"));
                if (problem != null) return problem;
                memory.Asked = DateTime.UtcNow;
                memory.AskedName = run.Arg("name");
                memory.Known.Add(run.Arg("name"));
                return run.Verified(new($"The chat “{chat}” is open. What should I write?", $"“{chat}” chati ochiq. Nima deb yozay?", $"Чат «{chat}» открыт. Что написать?"));
            });

        yield return new Skill("telegram.send", "send the text Eychi has just written in Telegram", [], Keys,
            [
                new("uz", "(?:uni |xabarni )?yubor(?:gin|ing)?"),
                new("en", "send(?: it| the message)?"),
                new("ru", "отправь(?: это| сообщение)?"),
            ],
            run => Send(run, memory));

        yield return new Skill("telegram.send_now", "write to a person (or \"saved\") and send at once; the user must have said to send", ["name", "text"], ChatKeys,
            [
                new("uz", "(?:telegramda )?" + Saved + "(?:ga)? (?<text>.+?) (?:(?:deb )?yozib yubor|deb yubor)", new Dictionary<string, string> { ["name"] = "saved" }),
                new("uz", "telegramda (?<name>.+?)(?:ga|ka|qa) (?<text>.+?) (?:(?:deb )?yozib yubor|deb yubor)"),
                new("en", "send (?<text>.+) to (?<name>.+?) (?:in|on) telegram"),
                new("ru", "в телеграм(?:е)? отправь в чат (?<name>[^:,]+)[:,] (?<text>.+)"),
            ],
            async run =>
            {
                SkillResult written;
                if (run.Arg("name") == "saved")
                    written = await OpenSaved(run) is { } problem ? problem : await Write(run, memory, SavedName);
                else
                {
                    var (chat, problem) = await OpenChat(run, run.Arg("name"));
                    if (problem != null) return problem;
                    memory.Known.Add(run.Arg("name"));
                    written = await Write(run, memory, chat);
                }
                if (written.Status != SkillStatus.Verified) return written; // never send what could not be checked
                var sent = await Send(run, memory);
                return sent.Status == SkillStatus.Verified
                    ? run.Verified(new($"Sent to “{memory.Chat}”.", $"“{memory.Chat}” chatiga yuborildi.", $"Отправлено в «{memory.Chat}»."))
                    : sent;
            });

        yield return new Skill("telegram.write_here", "write (not send) text into the Telegram chat that is open now", ["text"], HereKeys,
            [
                new("uz", "(?:shu|bu) chatga (?<text>.+?) (?:deb )?yoz"),
                new("uz", "telegramda (?<text>.+?) deb yoz"),
                new("en", "(?:write|type) (?<text>.+) (?:in|to) this chat"),
                new("ru", "в этот чат напиши (?<text>.+)"),
            ],
            async run =>
            {
                var chat = await Front(run);
                if (!IsOpenChat(chat)) return Stop(run, NoChat);
                return await Write(run, memory, SavedTitle.IsMatch(chat) ? SavedName : chat);
            });

        yield return new Skill("telegram.clear", "erase the unsent text Eychi has just written", [], HereKeys,
            [new("uz", "yozgan(?:ing)?ni o‘chir(?:ib tashla)?"), new("uz", "chatdagi matnni o‘chir"), new("en", "(?:clear|erase) (?:the )?(?:draft|unsent message)"), new("ru", "сотри черновик")],
            async run =>
            {
                if (!Memory.Fresh(memory.Written, 180)) return run.Fail(NotMine);
                if (!SameChat(await Front(run), memory.Chat)) return Stop(run, new("I erased nothing: another chat is open.", "Hech narsa o‘chirmadim: boshqa chat ochiq.", "Ничего не стёр: открыт другой чат."));
                if (!memory.Clean) return Stop(run, new("That chat had your own draft, so I will not erase it.", "U chatda o‘zingizning qoralamangiz bor edi, o‘chirmadim.", "Там был ваш черновик, я не стираю."));
                if (!(await run.Call("press_keys", new { keys = "ctrl+a backspace" })).Ok) return Stop(run, NotErased);
                if (!await run.Until(async () => await Button(run) == null)) return Stop(run, NotErased);
                memory.Written = default;
                return run.Verified(new("The unsent text is erased.", "Yuborilmagan matn o‘chirildi.", "Неотправленный текст стёрт."));
            });

        yield return Step("telegram.next_chat", "ctrl+pagedown", "keyingi chat(?:ga o‘t)?", "next chat", "следующий чат");
        yield return Step("telegram.previous_chat", "ctrl+pageup", "oldingi chat(?:ga o‘t)?", "previous chat", "предыдущий чат");

        yield return new Skill("telegram.close_chat", "leave the open Telegram chat (back to the chat list)", [], HereKeys,
            [new("uz", "chatdan chiq"), new("uz", "chatni yop"), new("en", "close (?:the |this )?chat"), new("ru", "закрой чат")],
            async run =>
            {
                if (!IsOpenChat(await Front(run))) return run.Fail(NoChat);
                if (!(await run.Call("press_keys", new { keys = "esc" })).Ok) return Stop(run, NoChat);
                return await run.Until(async () => !IsOpenChat(await Front(run)), 2000, 250)
                    ? run.Verified(new("The chat is closed.", "Chat yopildi.", "Чат закрыт."))
                    : run.Unverified(new("I pressed Esc, but the chat still looks open.", "Esc bosdim, lekin chat hali ochiqdek.", "Нажал Esc, но чат, похоже, открыт."));
            });

        yield return new Skill("telegram.which_chat", "say which Telegram chat is open", [], HereKeys,
            [new("uz", "qaysi chat ochiq(?:turibdi)?"), new("en", "(?:which|what) chat is (?:open|this)"), new("ru", "какой чат открыт")],
            async run =>
            {
                var chat = await Front(run);
                return IsOpenChat(chat)
                    ? run.Verified(new($"The open chat is “{chat}”.", $"Ochiq chat: “{chat}”.", $"Открыт чат «{chat}»."))
                    : run.Fail(NoChat);
            });

        yield return new Skill("telegram.find_in_chat", "search for words inside the open Telegram chat", ["text"], HereKeys,
            [new("uz", "chat(?:da|dan) (?<text>.+?)(?:ni)? (?:qidir|top|izla)"), new("en", "(?:search|find) (?<text>.+) in (?:this |the )?chat"), new("ru", "найди в чате (?<text>.+)")],
            async run =>
            {
                if (!IsOpenChat(await Front(run))) return Stop(run, NoChat);
                var cannot = new Say("I could not search the chat.", "Chatda qidira olmadim.", "Не удалось поискать в чате.");
                bool hadButton = await Button(run) != null;
                if (!(await run.Call("press_keys", new { keys = "ctrl+f" })).Ok) return Stop(run, cannot);
                if (!(await run.Call("paste_text", new { text = run.Arg("text"), replace = false })).Ok) return Stop(run, cannot);
                await run.Delay(500, run.Context.Ct);
                if (!hadButton && await Button(run) != null) // the words landed in the message box, not in a search field
                {
                    await run.Call("press_keys", new { keys = "ctrl+z" });
                    return Stop(run, cannot);
                }
                return run.Unverified(new($"I searched the chat for “{run.Arg("text")}”; look at the results.", $"Chatdan “{run.Arg("text")}” ni qidirdim, natijani ko‘ring.", $"Искал «{run.Arg("text")}» в чате, посмотрите результат."));
            });

        yield return Screen("telegram.archive", "ctrl+9", "telegramda arxivni och", "open (?:the )?telegram archive", "открой архив телеграм(?:а)?",
            new("I opened the archive.", "Arxivni ochdim.", "Открыл архив."));
        yield return Screen("telegram.contacts", "ctrl+j", "telegramda kontaktlarni och", "open (?:the )?telegram contacts", "открой контакты телеграм(?:а)?",
            new("I opened the contacts.", "Kontaktlarni ochdim.", "Открыл контакты."));

        // names used before need no "telegramda"; anything else is left for the normal agent, untouched
        yield return new Skill("telegram.known_write", "write to a chat used earlier today", ["full", "name", "text"], [],
            [new("uz", "(?<full>(?<name>.+?)(?:ga|ka|qa) (?<text>.+?)) (?:deb )?yoz")],
            async run =>
            {
                bool known = memory.Known.Contains(run.Arg("name"));
                if (!known && !Memory.Fresh(memory.Asked, 90)) return run.Fail(NotMine);
                var name = known ? run.Arg("name") : memory.AskedName; // unknown name after "what should I write?": it is all text
                memory.Asked = default;
                var text = new Dictionary<string, string> { ["text"] = known ? run.Arg("text") : run.Arg("full") };
                var inner = run.With(text);
                if (name.Length == 0) return await OpenSaved(inner) is { } saved ? saved : await Write(inner, memory, SavedName);
                var (chat, problem) = await OpenChat(inner, name);
                return problem ?? await Write(inner, memory, chat);
            });

        // only right after the question above; at any other time nothing is touched and the normal agent takes it
        yield return new Skill("telegram.answer", "the text the user was just asked for", ["text"], Keys,
            [new("uz", "(?<text>.+?) deb yoz")],
            async run =>
            {
                if (!Memory.Fresh(memory.Asked, 90))
                {
                    // nothing was asked: "Ronaldo deb yoz" with YouTube in front is a YouTube search
                    var front = (await run.Windows()).FirstOrDefault() ?? "";
                    return YouTubeSkills.IsYouTubeTitle(front)
                        ? await YouTubeSkills.Search(run.With(new Dictionary<string, string> { ["query"] = run.Arg("text") }))
                        : run.Fail(NotMine);
                }
                memory.Asked = default;
                if (memory.AskedName.Length == 0)
                    return await OpenSaved(run) is { } saved ? saved : await Write(run, memory, SavedName);
                var (chat, problem) = await OpenChat(run, memory.AskedName);
                return problem ?? await Write(run, memory, chat);
            });

        // writes the button names to the log, so the next features can be built on this computer's real Telegram
        yield return new Skill("telegram.buttons", "save Telegram's button names to the log", [], HereKeys,
            [new("uz", "telegram tugmalarini yoz"), new("en", "log telegram buttons"), new("ru", "запиши кнопки телеграм(?:а)?")],
            async run =>
            {
                var r = await run.Call("switch_window", new { title = "Telegram", look = false });
                var snap = r.Ok ? await run.Call("screen_snapshot", new { limit = 200 }) : r;
                if (!snap.Ok) return run.Fail(new("I could not read Telegram.", "Telegramni o‘qiy olmadim.", "Не удалось прочитать Telegram."));
                var names = BrowserSkills.ParseSnapshot(snap.Text).Where(i => i.Role is "button" or "menu" or "edit" && i.Name.Length is > 0 and <= 30)
                    .Select(i => $"[{i.Role}] {i.Name}").Distinct().ToList();
                run.Context.Log?.Write("tg-buttons", string.Join("; ", names));
                return run.Verified(new($"Saved {names.Count} button names to the log.", $"{names.Count} ta tugma nomi logga yozildi.", $"Записал {names.Count} названий кнопок в лог."));
            });
    }

    private static readonly string[] HereKeys = ["chatga", "chatni", "chatda", "chatdan", "this chat", "in chat", "в чат", "telegramda", "telegram"];
    private static readonly Say NoChat = new("No Telegram chat is open.", "Telegramda ochiq chat yo‘q.", "В Telegram нет открытого чата.");
    private static readonly Say NotErased = new("I could not erase it.", "O‘chira olmadim.", "Не удалось стереть.");

    /// <summary>The name of what Telegram shows now; empty when Telegram is not there.</summary>
    private static async Task<string> Front(SkillRun run)
    {
        var r = await run.Call("switch_window", new { title = "Telegram", look = false });
        return r.Ok ? Title(r.Text) : "";
    }

    private static bool IsOpenChat(string title) => title.Length > 0 && !title.Equals("Telegram", StringComparison.OrdinalIgnoreCase);
    private static bool SameChat(string title, string chat) => chat == SavedName ? SavedTitle.IsMatch(title) : title == chat;

    private static async Task<SkillResult> Send(SkillRun run, Memory memory)
    {
        if (!Memory.Fresh(memory.Written, 180)) return run.Fail(NotMine);
        // from here on the answer is final: the AI must not send something somewhere else instead
        if (!SameChat(await Front(run), memory.Chat))
            return Stop(run, new($"I did not send: the open chat is not “{memory.Chat}”.", $"Yubormadim: ochiq chat “{memory.Chat}” emas.", $"Не отправил: открыт не чат «{memory.Chat}»."));
        var cannot = new Say("I could not press Send.", "Yuborish tugmasini bosa olmadim.", "Не удалось нажать «Отправить».");
        var button = await Button(run);
        if (button == null) return Stop(run, cannot);
        if (!(await run.Call("act", new { @ref = button.Ref, action = "click" })).Ok) return Stop(run, cannot);
        memory.Written = default;
        return await run.Until(async () => await Button(run) == null)
            ? run.Verified(new("Sent.", "Yuborildi.", "Отправлено."))
            : run.Unverified(new("I pressed Send, but cannot confirm it went.", "Yuborishni bosdim, lekin ketganini tasdiqlay olmayman.", "Нажал «Отправить», но не могу подтвердить."));
    }

    private static Skill Step(string id, string keys, string uz, string en, string ru) =>
        new(id, id.Replace('.', ' ').Replace('_', ' '), [], HereKeys, [new("uz", uz), new("en", en), new("ru", ru)],
            async run =>
            {
                var before = await Front(run);
                var cannot = new Say("I could not change the chat.", "Chatni almashtira olmadim.", "Не удалось переключить чат.");
                if (before.Length == 0) return run.Fail(cannot);
                if (!(await run.Call("press_keys", new { keys })).Ok) return Stop(run, cannot);
                var now = before;
                return await run.Until(async () => (now = await Front(run)) != before && IsOpenChat(now), 2000, 250)
                    ? run.Verified(new($"Now in “{now}”.", $"Endi “{now}” chati.", $"Теперь чат «{now}»."))
                    : Stop(run, cannot);
            });

    private static Skill Screen(string id, string keys, string uz, string en, string ru, Say done) =>
        new(id, id.Replace('.', ' '), [], HereKeys, [new("uz", uz), new("en", en), new("ru", ru)],
            async run =>
            {
                var r = await run.Call("switch_window", new { title = "Telegram", look = false });
                return r.Ok && (await run.Call("press_keys", new { keys })).Ok
                    ? run.Unverified(done)
                    : run.Fail(new("I could not do that in Telegram.", "Telegramda buni qila olmadim.", "Не удалось сделать это в Telegram."));
            });

    private const string SavedName = "Saved Messages";
    private static readonly string[] ChatKeys = ["telegramda", "in telegram", "on telegram", "в телеграм"];

    /// <summary>Stops here; never hands a half-done chat action to the AI.</summary>
    private static SkillResult Stop(SkillRun run, Say s) => run.Denied ? run.Fail(s) : new(SkillStatus.Failed, s);

    /// <summary>The chat's name from "OK. In front now: NAME.", without direction marks and the unread count.</summary>
    private static string Title(string answer)
    {
        var m = Regex.Match(answer, @"In front now: (.*)\.\s*$", RegexOptions.Singleline);
        return m.Success ? Regex.Replace(m.Groups[1].Value.Replace("\u200E", ""), @"\s*[–-]?\s*\(\d+\)\s*$", "").Trim() : "";
    }

    /// <summary>Whole words from the start: "Oybek" is "Oybek Eshmuradov", "Ali" is not "Alisher".</summary>
    public static bool IsChat(string title, string name)
    {
        static string[] Words(string s) => Regex.Split(FastPath.Translit(s.ToLowerInvariant()), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToArray();
        var t = Words(title); var n = Words(name);
        return n.Length > 0 && n.Length <= t.Length && t.Take(n.Length).SequenceEqual(n);
    }

    /// <summary>
    /// Searches from Saved Messages, so a stray key or text can only land there. The chat counts as open only when the
    /// window title is that name; otherwise nothing is written and the answer is final (the AI must not pick a similar person).
    /// </summary>
    private static async Task<(string Chat, SkillResult? Problem)> OpenChat(SkillRun run, string name)
    {
        var none = new Say($"I did not find the chat “{name}”, so I wrote nothing. Say the name as Telegram shows it.",
            $"“{name}” chatini topmadim, hech narsa yozmadim. Ismni Telegramdagidek ayting.", $"Не нашёл чат «{name}», ничего не написал. Назовите имя как в Telegram.");
        if (await OpenSaved(run) is { } problem) return ("", problem);
        foreach (var key in new[] { "esc", "ctrl+f" })
            if (!(await run.Call("press_keys", new { keys = key })).Ok) return ("", Stop(run, none));
        if (!(await run.Call("paste_text", new { text = name, replace = false })).Ok) return ("", Stop(run, none));
        await run.Delay(700, run.Context.Ct); // the results need a moment
        foreach (var down in new[] { false, true })
        {
            if (down && !(await run.Call("press_keys", new { keys = "down" })).Ok) break;
            run.Context.SearchEnter = true;
            var pressed = await run.Call("press_keys", new { keys = "enter" });
            run.Context.SearchEnter = false;
            if (!pressed.Ok) break;
            var chat = "";
            if (await run.Until(async () =>
            {
                var front = await run.Call("switch_window", new { title = "Telegram", look = false });
                chat = front.Ok ? Title(front.Text) : "";
                return IsChat(chat, name);
            }, 1500, 250)) return (chat, null);
            if (run.Denied) break;
        }
        await run.Call("press_keys", new { keys = "esc" });
        return ("", Stop(run, none));
    }

    private static readonly Say NotMine = new("I have nothing waiting in Telegram.", "Telegramda kutayotgan matn yo‘q.", "В Telegram ничего не ждёт.");

    private static async Task<BrowserSkills.SnapItem?> Button(SkillRun run)
    {
        var s = await run.Call("screen_snapshot", new { limit = 200 });
        return s.Ok ? BrowserSkills.ParseSnapshot(s.Text).FirstOrDefault(i => i.Role == "button" && SendButton.IsMatch(i.Name.Trim())) : null;
    }

    /// <summary>Null when Saved Messages is in front; otherwise what to answer.</summary>
    private static async Task<SkillResult?> OpenSaved(SkillRun run)
    {
        var cannot = new Say("I could not open Saved Messages.", "Saved Messages’ni ocha olmadim.", "Не удалось открыть Избранное.");
        var front = await run.Call("switch_window", new { title = "Telegram", look = false });
        if (!front.Ok)
        {
            if (!(await run.Call("launch_app", new { name = "Telegram" })).Ok) return run.Fail(cannot);
            if (!await run.Until(async () => (front = await run.Call("switch_window", new { title = "Telegram", look = false })).Ok, 10_000, 500))
                return run.Fail(cannot);
        }
        if (!(await run.Call("press_keys", new { keys = "ctrl+0" })).Ok) return run.Fail(cannot);
        // never type anywhere unless the title says it is the right chat
        if (!await run.Until(async () => (front = await run.Call("switch_window", new { title = "Telegram", look = false })).Ok && SavedTitle.IsMatch(front.Text), 3000, 250))
            return run.Fail(cannot);
        return null;
    }

    private static async Task<SkillResult> Write(SkillRun run, Memory memory, string chat)
    {
        var text = run.Arg("text");
        bool hadButton = await Button(run) != null; // an old draft: then the button proves nothing
        // replace:false, so a draft the user left there is never destroyed
        if (!(await run.Call("paste_text", new { text, replace = false })).Ok)
            return Stop(run, new("I could not type the text.", "Matnni yoza olmadim.", "Не удалось ввести текст."));
        memory.Written = DateTime.UtcNow;
        memory.Chat = chat;
        memory.Clean = !hadButton;
        return !hadButton && await run.Until(async () => await Button(run) != null)
            ? run.Verified(new($"Written to “{chat}”, not sent: “{text}”. Say “send”.", $"“{chat}” chatiga yozildi, yuborilmadi: “{text}”. Yuborish uchun “yubor” deng.", $"Написано в «{chat}», не отправлено: «{text}». Скажите «отправь»."))
            : run.Unverified(new($"I pasted the text into “{chat}” but cannot check it. Look before saying “send”.", $"Matnni “{chat}” chatiga qo‘ydim, lekin tekshira olmadim. “Yubor” deyishdan oldin qarab oling.", $"Вставил текст в «{chat}», но не могу проверить. Посмотрите перед отправкой."));
    }
}
