using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// "Any app" (docs/ANY-APP.md): click, choose from a menu, search and fill fields by name in apps nobody prepared, with no AI request.
/// Every step goes through the normal tools (screen_snapshot, act, press_keys), so permissions, hands-off and passwords work as always.
/// Rules: never guess between look-alikes; never press a plain button twice; if nothing was touched, the AI agent takes over (NotStarted).
/// Where the two groups are registered decides who wins: see <see cref="Typed"/> and <see cref="All"/>.
/// </summary>
public static class AnyAppSkills
{
    private sealed class Memory { public string Target = ""; public List<string> Names = new(); public DateTime At; }

    // a name may not contain a second command
    private const string N = @"(?:(?!\b(?:va|keyin|then|and|потом|и)\b)[^,])+?";
    private const string Press = @"(?:bos|bosing|bosgin|bosib ber|bosib yubor)";

    private static readonly string[] Keywords = ["tugma", "tugmasi", "tugmasini", "button", "menyu", "menyusidan", "qidiruv maydoni", "search box", "кнопк", "в меню"];
    private static readonly Dictionary<string, string> On = new() { ["state"] = "on" }, Off = new() { ["state"] = "off" };
    private static readonly string[] ClickRoles = ["button", "menu", "tab", "link", "checkbox", "radio", "dropdown", "item", "text"];
    private static readonly HashSet<string> KeyNames = new(StringComparer.Ordinal)
    { "enter", "esc", "escape", "tab", "space", "probel", "backspace", "shift", "ctrl", "control", "alt", "home", "end", "up", "down", "left", "right", "sichqoncha", "mouse" };

    private static readonly Dictionary<string, int> Ordinals = new(StringComparer.Ordinal)
    {
        ["birinchi"] = 1, ["ikkinchi"] = 2, ["uchinchi"] = 3, ["tortinchi"] = 4, ["beshinchi"] = 5, ["oxirgi"] = -1,
        ["first"] = 1, ["second"] = 2, ["third"] = 3, ["fourth"] = 4, ["fifth"] = 5, ["last"] = -1,
        ["perviy"] = 1, ["vtoroy"] = 2, ["tretiy"] = 3, ["chetvertiy"] = 4, ["posledniy"] = -1,
    };

    /// <summary>Commands that name a search box or a field. Registered BEFORE the chat skills, whose "X ga Y yoz" wording would swallow them.</summary>
    public static IEnumerable<Skill> Typed()
    {
        yield return new Skill("ui.toggle", "turn a checkbox or switch of the app in front on or off", ["target", "state"], Keywords,
            [
                new("uz", $@"(?<target>{N}) (?:katagini|belgisini|tumblerini) (?:belgila|belgilab qo‘y|yoq|yoqib qo‘y)", On),
                new("uz", $@"(?<target>{N}) (?:katagini|belgisini|tumblerini) (?:o‘chir|o‘chirib qo‘y|olib tashla)", Off),
                new("en", $@"(?:turn on|switch on|enable) (?:the )?(?<target>{N}) (?:switch|toggle|checkbox)", On),
                new("en", $@"check (?:the )?(?<target>{N}) (?:box|checkbox)", On),
                new("en", $@"(?:turn off|switch off|disable) (?:the )?(?<target>{N}) (?:switch|toggle|checkbox)", Off),
                new("en", $@"uncheck (?:the )?(?<target>{N}) (?:box|checkbox)", Off),
                new("ru", $@"(?:включи переключатель|поставь галочку) (?<target>{N})", On),
                new("ru", $@"(?:выключи переключатель|сними галочку) (?<target>{N})", Off),
            ],
            run => Toggle(run));

        yield return new Skill("ui.where", "show where a button or menu is, without pressing it", ["target"], Keywords,
            [
                new("uz", $@"(?<target>{N}) (?:tugmasi|tugma|menyusi) qayerda(?: joylashgan)?"),
                new("en", $@"where is (?:the )?(?<target>{N}) (?:button|menu|tab)"),
                new("ru", $@"где (?:кнопка|меню|вкладка) (?<target>{N})"),
            ],
            run => Where(run));

        yield return new Skill("ui.search", "type into the search box of the app in front and search", ["query"], Keywords,
            [
                new("uz", @"(?:shu yerda|bu yerda|shu dasturda|shu ilovada|dastur ichida) (?<query>.+?)(?:ni)? (?:qidir|qidirib ber|izla|izlab ber|top)"),
                new("uz", @"qidiruv(?:ga| maydoniga| qutisiga| qatoriga) (?<query>.+?)(?: deb)? (?:yoz|yozing|kirit)"),
                new("en", @"(?:search here for|search this app for|find here) (?<query>.+)"),
                new("en", @"(?:type|write|enter) (?<query>.+?) (?:in|into) (?:the )?search(?: box| field| bar)?"),
                new("ru", @"(?:найди|поищи) (?:здесь|тут) (?<query>.+)"),
                new("ru", @"(?:введи|напиши) (?<query>.+?) в поиск"),
            ],
            run => Search(run));

        yield return new Skill("ui.type", "type text into a named field of the app in front (does not press Enter)", ["field", "text"], Keywords,
            [
                new("uz", $@"(?<field>{N}) (?:maydoniga|qatoriga|katakchasiga) (?<text>.+?)(?: deb)? (?:yoz|yozing|kirit)"),
                new("en", $@"(?:type|write|enter) (?<text>.+?) (?:in|into) (?:the )?(?<field>{N}) (?:field|box)"),
                new("ru", $@"(?:введи|напиши) (?<text>.+?) в поле (?<field>{N})"),
            ],
            run => Fill(run));
    }

    /// <summary>The general words (menu, click, "the second one"). Registered LAST.</summary>
    public static IEnumerable<Skill> All()
    {
        var memory = new Memory(); // one per registry: one person, one conversation

        yield return new Skill("ui.menu", "choose an item from a named menu of the app in front", ["menu", "target"], Keywords,
            [
                new("uz", $@"(?<menu>{N}) menyusi(?:dan|da) (?<target>{N})(?:ni)? (?:tanla|tanlang|{Press})"),
                new("en", $@"(?:choose|select|click|pick) (?<target>{N}) (?:from|in) (?:the )?(?<menu>{N}) menu"),
                new("ru", $@"(?:в )?меню (?<menu>{N}) (?:выбери|нажми) (?<target>{N})"),
            ],
            run => Menu(run));

        // only meaningful right after "there are 3 of those"
        yield return new Skill("ui.pick", "which of the listed look-alike controls", ["which"], [],
            [
                new("uz", @"(?<which>birinchi|ikkinchi|uchinchi|to‘rtinchi|beshinchi|oxirgi)(?:si|sini|sini bos| sini bos| bos)?"),
                new("uz", @"(?<which>[1-9])[- ]?(?:chi|chisi|chisini|chisini bos)"),
                new("en", @"(?:click |press )?(?:the )?(?<which>first|second|third|fourth|fifth|last|[1-9])(?: one)?"),
                new("ru", @"(?:нажми )?(?<which>первый|второй|третий|четвертый|последний)"),
            ],
            run => Pick(run, memory));

        yield return new Skill("ui.click", "click a button, tab, menu or link of the app in front by its name", ["target"], Keywords,
            [
                new("uz", $@"(?<target>{N}) (?:tugmasini|tugmani|tugmachasini|tugmasiga|ustiga) {Press}"),
                new("uz", $@"(?<target>{N})ni {Press}"),
                new("en", $@"(?:click|press|tap)(?: on)? (?<target>{N})"),
                new("ru", $@"(?:нажми|нажать|кликни|щ[её]лкни)(?: на)?(?: кнопку)? (?<target>{N})"),
            ],
            run => Click(run, memory));
    }

    // ───────────── click ─────────────

    private static async Task<SkillResult> Click(SkillRun run, Memory memory)
    {
        var (target, nth) = SplitOrdinal(run.Arg("target"));
        var forms = ControlText.Forms(target);
        if (forms.Count == 0 || forms.Any(f => KeyNames.Contains(f) || Regex.IsMatch(f, @"^f\d{1,2}$|^ctrl |^alt |^shift "))) return run.Fail(NotFound(target));
        memory.Names.Clear();

        var found = await Find(run, target, ClickRoles);
        if (found.Kind == MatchKind.None) return nth == 0 && await ByScreenText(run, target) is { } read ? read : run.Fail(NotFound(target));
        if (found.Kind == MatchKind.Several && nth == 0)
        {
            memory.Target = target; memory.At = DateTime.UtcNow;
            memory.Names = found.Items.Select(i => i.Name).ToList();
            var list = string.Join(", ", found.Items.Take(6).Select((i, k) => $"{k + 1}) {Arg.Cut(i.Name, 30)} ({i.Role})"));
            int c = found.Items.Count;
            // answered here on purpose: handing this to the AI would let it guess
            return run.Unverified(new($"There are {c}: {list}. Which one? Say “the second one”.", $"{c} ta bor: {list}. Qaysi biri? Masalan “ikkinchisi” deng.", $"Их {c}: {list}. Какую? Скажите «второй»."));
        }
        return await Press_(run, Nth(found.Items, nth), target);
    }

    private static async Task<SkillResult> Pick(SkillRun run, Memory memory)
    {
        var nothing = new Say("There is nothing to choose from.", "Tanlaydigan narsa yo‘q.", "Выбирать не из чего.");
        if (memory.Names.Count == 0 || (DateTime.UtcNow - memory.At).TotalSeconds > 90) return run.Fail(nothing);
        var which = ControlText.Normalize(run.Arg("which"));
        int nth = int.TryParse(which, out var num) ? num : Ordinals.GetValueOrDefault(which);
        if (nth == 0) return run.Fail(nothing);
        var names = memory.Names; var target = memory.Target;
        memory.Names = new();
        // look again: the old numbers may point somewhere else by now
        var found = await Look(run, target, ClickRoles);
        if (!found.Items.Select(i => i.Name).SequenceEqual(names) || nth > names.Count)
            return run.Unverified(new("The window changed, so I did not click. Say it again.", "Oyna o‘zgardi, shuning uchun bosmadim. Qaytadan ayting.", "Окно изменилось, я не стал нажимать. Повторите."));
        return await Press_(run, Nth(found.Items, nth), target);
    }

    private static async Task<SkillResult> Press_(SkillRun run, UiItem? item, string target)
    {
        if (item == null) return run.Fail(NotFound(target));
        var name = Arg.Cut(item.Name, 40);
        if (!item.Enabled) return run.Unverified(new($"“{name}” is greyed out right now.", $"“{name}” hozir bosib bo‘lmaydi (xira).", $"«{name}» сейчас неактивна."));
        var r = await run.Call("act", new { @ref = item.Ref, action = "click" });
        if (!r.Ok) return run.Fail(new($"I could not press “{name}”.", $"“{name}” ni bosa olmadim.", $"Не удалось нажать «{name}»."));
        // act already tried the safe second way for checkboxes, tabs and lists; a plain button is never pressed twice
        return r.Text.Contains("[no-change]", StringComparison.Ordinal)
            ? run.Unverified(new($"I pressed “{name}”, but saw no change.", $"“{name}” ni bosdim, lekin o‘zgarish ko‘rmadim.", $"Нажал «{name}», но изменений не видно."))
            : run.Verified(new($"Pressed “{name}”.", $"“{name}” bosildi.", $"Нажал «{name}»."));
    }

    // ───────────── switches and "where is it" ─────────────

    private static readonly string[] SwitchRoles = ["checkbox", "button", "radio", "item"];

    private static async Task<SkillResult> Toggle(SkillRun run)
    {
        string target = run.Arg("target"), want = run.Arg("state") == "off" ? "off" : "on";
        var found = await Find(run, target, SwitchRoles);
        // no state to read = it could be flipped the wrong way: not ours
        var switches = found.Items.Where(i => i.Value is "on" or "off" or "mixed").ToList();
        if (switches.Count != 1) return run.Fail(NotFound(target));
        var item = switches[0];
        var name = Arg.Cut(item.Name, 40);
        var done = want == "on"
            ? new Say($"“{name}” is on.", $"“{name}” yoqildi.", $"«{name}» включено.")
            : new Say($"“{name}” is off.", $"“{name}” o‘chirildi.", $"«{name}» выключено.");
        if (item.Value == want)
            return run.Verified(new($"“{name}” was already {want}.", $"“{name}” allaqachon {(want == "on" ? "yoqilgan" : "o‘chirilgan")}.", $"«{name}» уже {(want == "on" ? "включено" : "выключено")}."));
        if (!item.Enabled) return run.Unverified(new($"“{name}” is greyed out right now.", $"“{name}” hozir bosib bo‘lmaydi (xira).", $"«{name}» сейчас неактивна."));
        if (!(await run.Call("act", new { @ref = item.Ref, action = "toggle" })).Ok) return run.Fail(new($"I could not change “{name}”.", $"“{name}” ni o‘zgartira olmadim.", $"Не удалось изменить «{name}»."));
        bool proven = await run.Until(async () => (await Snapshot(run)).Any(i => i.Ref == item.Ref && i.Value == want), 1500, 300);
        return proven ? run.Verified(done) : run.Unverified(new($"I pressed “{name}”, but cannot confirm it is {want}.", $"“{name}” ni bosdim, lekin holatini tasdiqlay olmadim.", $"Нажал «{name}», но не могу подтвердить состояние."));
    }

    private static async Task<SkillResult> Where(SkillRun run)
    {
        var target = run.Arg("target");
        var found = await Find(run, target, ClickRoles);
        if (found.Kind != MatchKind.One) return run.Fail(NotFound(target));
        var name = Arg.Cut(found.Items[0].Name, 40);
        return (await run.Call("highlight_control", new { name = found.Items[0].Name })).Ok
            ? run.Verified(new($"“{name}” is in the red frame.", $"“{name}” qizil ramkada.", $"«{name}» в красной рамке."))
            : run.Fail(NotFound(target));
    }

    // ───────────── deeper looking ─────────────

    /// <summary>How long the search down a list may take before Eychi gives up and lets the AI try another way.</summary>
    public static int ScrollBudgetMs { get; set; } = 4000;

    /// <summary>What is on screen; if it is not there, down the main list page by page (and from the top), then the next list
    /// (a sidebar). Never longer than <see cref="ScrollBudgetMs"/>. Not found = every list is put back.</summary>
    private static async Task<MatchResult> Find(SkillRun run, string target, string[] roles)
    {
        var found = await Look(run, target, roles);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int area = 0, areas = 1; found.Kind == MatchKind.None && area < Math.Min(areas, 3) && clock.ElapsedMilliseconds < ScrollBudgetMs; area++)
            (found, areas) = await SearchList(run, target, roles, area, clock);
        return found;
    }

    private static async Task<(MatchResult Found, int Areas)> SearchList(SkillRun run, string target, string[] roles, int area, System.Diagnostics.Stopwatch clock)
    {
        var none = new MatchResult(MatchKind.None, [], 0);
        double? start = null;
        bool wrapped = false;
        int areas = 1;
        var last = "";
        int same = 0;
        while (!run.Denied && !run.Stopped && clock.ElapsedMilliseconds < ScrollBudgetMs)
        {
            var moved = await Scroll(run, new { direction = "down", area });
            if (moved == null) break;
            var (from, to, count) = moved.Value;
            areas = count;
            start ??= from;
            var items = await Snapshot(run);
            var found = ControlMatcher.Find(items, target, roles);
            if (found.Kind != MatchKind.None) return (found, areas);
            var page = string.Join("|", items.Select(i => i.Name));
            // the end of the list, a list that shows nothing new, or (after wrapping) back where we began
            same = page == last ? same + 1 : 0; // once can be chance (rows of identical buttons)
            bool end = to >= 99.9 || to <= from || same >= 2;
            last = page;
            if (wrapped ? end || to >= start : end)
            {
                if (wrapped || start <= 0.1 || await Scroll(run, new { direction = "top", area }) == null) break;
                wrapped = true;
                last = ""; same = 0;
                found = ControlMatcher.Find(await Snapshot(run), target, roles);
                if (found.Kind != MatchKind.None) return (found, areas);
            }
        }
        if (start is { } back) await Scroll(run, new { percent = back, area });
        return (none, areas);
    }

    private static async Task<(double From, double To, int Areas)?> Scroll(SkillRun run, object how)
    {
        var r = await run.Call("scroll_view", how);
        var m = Regex.Match(r.Ok ? r.Text : "", @"from (-?\d+(?:\.\d+)?) to (-?\d+(?:\.\d+)?)(?:\. Area \d+ of (\d+))?");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return m.Success ? (double.Parse(m.Groups[1].Value, inv), double.Parse(m.Groups[2].Value, inv), m.Groups[3].Success ? int.Parse(m.Groups[3].Value, inv) : 1) : null;
    }

    /// <summary>Apps that draw their own buttons publish (almost) no controls: read the words on screen instead. ONLY then,
    /// and only a line that is the name itself: in a normal window the same word may sit inside a document or a message.</summary>
    private static async Task<SkillResult?> ByScreenText(SkillRun run, string target)
    {
        if ((await Snapshot(run)).Count >= 8) return null;
        var forms = ControlText.Forms(target);
        // the reader of the language that was spoken first, then the other one (an app need not be in the speaker's language)
        string lang = "en";
        List<string> lines = [];
        foreach (var reader in ControlText.IsCyrillic(target) ? new[] { "ru", "en" } : new[] { "en", "ru" })
        {
            var r = await run.Call("screen_text", new { lang = reader });
            if (run.Denied || run.Stopped) return null;
            if (!r.Ok) continue; // that reader is not installed
            lines = Regex.Matches(r.Text, @"^""(.*)"" @\d+,\d+\r?$", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value).Where(l => ControlMatcher.Score(l, forms) >= ControlMatcher.Meaning).ToList();
            lang = reader;
            if (lines.Count > 0) break;
        }
        if (lines.Count != 1) return null;
        var click = await run.Call("screen_text", new { click = lines[0], lang });
        if (!click.Ok) return run.Denied ? run.Fail(NotFound(target)) : null;
        var name = Arg.Cut(lines[0], 40);
        return click.Text.Contains("[no-change]", StringComparison.Ordinal)
            ? run.Unverified(new($"I clicked the words “{name}”, but cannot see a change.", $"“{name}” yozuvini bosdim, lekin o‘zgarishni ko‘rmadim.", $"Нажал на «{name}», но изменений не видно."))
            : run.Verified(new($"Pressed “{name}”.", $"“{name}” bosildi.", $"Нажал «{name}»."));
    }

    // ───────────── menus ─────────────

    private static async Task<SkillResult> Menu(SkillRun run)
    {
        string menu = run.Arg("menu"), target = run.Arg("target");
        var top = await Look(run, menu, ["menu", "button", "tab", "dropdown"]);
        if (top.Kind != MatchKind.One) return run.Fail(NotFound(menu));
        if (!(await run.Call("act", new { @ref = top.Items[0].Ref, action = "click" })).Ok) return run.Fail(NotFound(menu));
        var inside = await Look(run, target, ["menu", "item", "button", "checkbox", "radio", "link"]);
        if (inside.Kind != MatchKind.One)
        {
            await run.Call("press_keys", new { keys = "esc" }); // leave the app as it was
            return run.Fail(new($"I opened “{menu}” but did not find one clear “{target}” in it.", $"“{menu}” ochildi, lekin ichida aniq bitta “{target}” topmadim.", $"Открыл «{menu}», но не нашёл там однозначно «{target}»."));
        }
        return await Press_(run, inside.Items[0], target);
    }

    // ───────────── search and fields ─────────────

    private static bool IsAddressBar(UiItem i) => Regex.IsMatch(ControlText.Normalize(i.Name), @"\b(address|manzil|adres\w*|url)\b");

    private static UiItem? SearchBox(IReadOnlyList<UiItem> items)
    {
        var edits = items.Where(i => i.Role is "edit" or "dropdown" && i.Enabled && !IsAddressBar(i)).ToList();
        var forms = new[] { "search" };
        var named = edits.Select(e => (e, s: ControlMatcher.Score(e.Name, forms))).Where(x => x.s >= ControlMatcher.Words).OrderByDescending(x => x.s).ToList();
        if (named.Count == 0) return null;
        var best = named.Where(x => x.s == named[0].s).Select(x => x.e).ToList();
        return best.Count == 1 ? best[0] : best.FirstOrDefault(b => b.Focused);
    }

    private static async Task<SkillResult> Search(SkillRun run)
    {
        var query = run.Arg("query");
        var cannot = new Say("I did not find a search box here.", "Bu yerda qidiruv maydonini topmadim.", "Здесь не нашлось поле поиска.");
        var items = await Snapshot(run);
        if (items.Count == 0) return run.Fail(cannot);

        // route 1: a box that says it is for searching
        var box = SearchBox(items);
        // route 2: a search button or tab that opens one; route 3: the usual shortcut
        if (box == null)
        {
            var opener = ControlMatcher.Find(items, "search", ["button", "tab", "menu"]);
            if (opener.Kind == MatchKind.One && opener.Score >= ControlMatcher.Meaning && (await run.Call("act", new { @ref = opener.Items[0].Ref, action = "click" })).Ok)
                box = Appeared(items, await Snapshot(run));
            if (box == null && (await run.Call("press_keys", new { keys = "ctrl+f" })).Ok)
                box = Appeared(items, await Snapshot(run));
        }
        if (box == null) return run.Fail(cannot);
        return await TypeInto(run, box, query, submit: true,
            new($"Searched for “{query}”.", $"“{query}” qidirildi.", $"Искал «{query}»."));
    }

    /// <summary>After opening search: a box that is named for it, or one that is new AND has the cursor. An old focused box (a chat's message box) never counts.</summary>
    private static UiItem? Appeared(IReadOnlyList<UiItem> before, IReadOnlyList<UiItem> now) =>
        SearchBox(now) ?? now.FirstOrDefault(i => i.Role == "edit" && i.Focused && i.Enabled && !IsAddressBar(i) && !before.Any(b => b.Ref == i.Ref));

    private static async Task<SkillResult> Fill(SkillRun run)
    {
        string field = run.Arg("field"), text = run.Arg("text");
        var found = await Look(run, field, ["edit", "dropdown"]);
        if (found.Kind != MatchKind.One) return run.Fail(NotFound(field));
        var name = Arg.Cut(found.Items[0].Name, 40);
        return await TypeInto(run, found.Items[0], text, submit: false,
            new($"Filled “{name}”.", $"“{name}” to‘ldirildi.", $"Заполнил «{name}»."));
    }

    private static async Task<SkillResult> TypeInto(SkillRun run, UiItem box, string text, bool submit, Say done)
    {
        var r = await run.Call("act", new { @ref = box.Ref, action = "type", text, replace = true, submit });
        if (!r.Ok) return run.Fail(new("I could not type there.", "U yerga yoza olmadim.", "Не удалось ввести туда текст."));
        if (!r.Text.Contains("[no-change]", StringComparison.Ordinal) && submit) return run.Verified(done);
        // read the field back
        var now = (await Snapshot(run)).FirstOrDefault(i => i.Ref == box.Ref);
        var want = TreeModel.Squash(text, 60);
        return now != null && now.Value == want
            ? run.Verified(done)
            : run.Unverified(new("I typed it, but cannot confirm it arrived. Please look.", "Yozdim, lekin tushganini tasdiqlay olmayman. Bir qarab qo‘ying.", "Я ввёл текст, но не могу подтвердить. Проверьте."));
    }

    // ───────────── looking ─────────────

    private static async Task<IReadOnlyList<UiItem>> Snapshot(SkillRun run, bool text = false)
    {
        var r = await run.Call("screen_snapshot", new { limit = 250, text });
        return r.Ok ? BrowserSkills.ParseSnapshot(r.Text).Select(i => new UiItem(i.Ref, i.Role, i.Name, i.Value, i.Enabled, i.Focused)).ToList() : [];
    }

    /// <summary>Real controls first; then plain text labels too (many apps draw a clickable row as text); then once more after a moment, for a window still loading.</summary>
    private static async Task<MatchResult> Look(SkillRun run, string target, string[] roles)
    {
        var found = ControlMatcher.Find(await Snapshot(run), target, roles);
        if (found.Kind != MatchKind.None) return found;
        if (run.Denied || run.Stopped) return found;
        await run.Delay(350, run.Context.Ct);
        return ControlMatcher.Find(await Snapshot(run, text: true), target, roles);
    }

    private static (string Target, int Nth) SplitOrdinal(string target)
    {
        var parts = target.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && Ordinals.TryGetValue(ControlText.Normalize(parts[0]), out var n)) return (parts[1], n);
        return (target, 0);
    }

    private static UiItem? Nth(IReadOnlyList<UiItem> items, int nth) =>
        nth == 0 ? items[0] : nth == -1 ? items[^1] : nth <= items.Count ? items[nth - 1] : null;

    private static Say NotFound(string what) => new($"I did not find “{what}”.", $"“{what}” ni topmadim.", $"Не нашёл «{what}».");
}
