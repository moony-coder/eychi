using System.Net;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Browser skills (open site, Google search, tabs, navigation, zoom, find on page, save dialog) with proof read back.</summary>
public static class BrowserSkills
{
    internal sealed record SnapItem(string Ref, string Role, string Name, string Value, bool Enabled, bool Focused);

    private static readonly Regex SnapLineRx = new(
        """^(?<ref>e\d+)\s+\[(?<role>[^\]]+)\]\s+(?<name>.*?)(?:\s+\((?:top|bottom)\))?(?:\s+="(?<val>[^"]*)")?(?:\s+\*focused\*)?(?:\s+\(disabled\))?\s*$""",
        RegexOptions.CultureInvariant);

    private static readonly Regex UnreadRx = new(@"^\(\d+\+?\)\s*", RegexOptions.CultureInvariant);
    private static readonly Regex BrowserSuffixRx = new(
        @"\s+[-—–]\s+(?:Google Chrome|Chrome|Microsoft\s*\u200b?\s*Edge|Mozilla Firefox|Brave|Opera|Yandex Browser|Яндекс Браузер)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BrowserWindowRx = new(
        @"(?:Google Chrome|Microsoft\s*\u200b?\s*Edge|Mozilla Firefox|Brave|Opera|Yandex Browser|Яндекс Браузер)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DomainRx = new(
        @"^(?:https?://)?(?<host>[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+)(?:/[^\s]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NewTabRx = new(@"^(?:new tab|yangi varaq|новая вкладка)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BackBtnRx = new(@"^(?:back|click to go back|назад|orqaga)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ForwardBtnRx = new(@"^(?:forward|click to go forward|впер[её]д|oldinga)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReloadBtnRx = new(@"^(?:reload|refresh|reload this page|обновить|обновить эту страницу|yangilash)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex StopLoadRx = new(@"^(?:stop|stop loading(?: this page)?|остановить|to‘xtatish)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MenuBtnRx = new(@"(?:customize and control google chrome|settings and more|open menu|настройка и управление google chrome|параметры и прочее)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ZoomLabelRx = new(@"(?:zoom|масштаб|masshtab)\D{0,10}(?<pct>\d{2,3})\s*%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ZoomInRx = new(@"^(?:zoom in|увеличить|\+|kattalashtirish)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ZoomOutRx = new(@"^(?:zoom out|уменьшить|-|−|kichraytirish)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FindBoxRx = new(@"^(?:find|find in page|найти|поиск на странице|sahifadan topish)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FindCountRx = new(@"\b(?<cur>\d+)\s*(?:of|из|/)\s*(?<tot>\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex StopLoadDiffRx = new(@"\[button\]\s+(?:stop|stop loading(?: this page)?|остановить|to‘xtatish)(?:\s|$|\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SaveDialogRx = new(@"^(?:save as|сохранить как|saqlash)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<int> ZoomStops = [25, 33, 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300, 400, 500];
    private static readonly Regex SaveBtnRx = new(@"^(?:save|сохранить|saqlash)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FileNameFieldRx = new(@"^(?:file name:?|имя файла:?|fayl nomi:?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, (string Url, string[] Titles)> KnownSites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = ("https://www.google.com", ["Google"]),
        ["gugl"] = ("https://www.google.com", ["Google"]),
        ["youtube"] = ("https://www.youtube.com", ["YouTube"]),
        ["yutub"] = ("https://www.youtube.com", ["YouTube"]),
        ["gmail"] = ("https://mail.google.com", ["Gmail", "Mail"]),
        ["chatgpt"] = ("https://chatgpt.com", ["ChatGPT"]),
        ["gemini"] = ("https://gemini.google.com", ["Gemini"]),
        ["claude"] = ("https://claude.ai", ["Claude"]),
        ["deepseek"] = ("https://chat.deepseek.com", ["DeepSeek"]),
        ["wikipedia"] = ("https://www.wikipedia.org", ["Wikipedia", "Википедия", "Vikipediya"]),
        ["vikipediya"] = ("https://www.wikipedia.org", ["Wikipedia", "Википедия", "Vikipediya"]),
        ["википедия"] = ("https://www.wikipedia.org", ["Wikipedia", "Википедия", "Vikipediya"]),
        ["github"] = ("https://github.com", ["GitHub"]),
        ["classroom"] = ("https://classroom.google.com", ["Classroom"]),
        ["klassrum"] = ("https://classroom.google.com", ["Classroom"]),
        ["google drive"] = ("https://drive.google.com", ["Drive"]),
        ["drive"] = ("https://drive.google.com", ["Drive"]),
        ["google docs"] = ("https://docs.google.com/document/", ["Docs"]),
        ["docs"] = ("https://docs.google.com/document/", ["Docs"]),
        ["google sheets"] = ("https://docs.google.com/spreadsheets/", ["Sheets"]),
        ["sheets"] = ("https://docs.google.com/spreadsheets/", ["Sheets"]),
        ["google slides"] = ("https://docs.google.com/presentation/", ["Slides"]),
        ["slides"] = ("https://docs.google.com/presentation/", ["Slides"]),
        ["google meet"] = ("https://meet.google.com", ["Meet"]),
        ["meet"] = ("https://meet.google.com", ["Meet"]),
        ["translate"] = ("https://translate.google.com", ["Translate"]),
        ["tarjimon"] = ("https://translate.google.com", ["Translate"]),
        ["переводчик"] = ("https://translate.google.com", ["Translate"]),
        ["maps"] = ("https://maps.google.com", ["Maps"]),
        ["telegram web"] = ("https://web.telegram.org", ["Telegram"]),
        ["instagram"] = ("https://www.instagram.com", ["Instagram"]),
        ["facebook"] = ("https://www.facebook.com", ["Facebook"]),
        ["yandex"] = ("https://yandex.uz", ["Yandex", "Яндекс"]),
        ["яндекс"] = ("https://yandex.uz", ["Yandex", "Яндекс"]),
        ["olx"] = ("https://www.olx.uz", ["OLX"]),
        ["kundalik"] = ("https://kundalik.com", ["Kundalik"]),
        ["emaktab"] = ("https://e-maktab.uz", ["eMaktab", "e-maktab"]),
        ["lex"] = ("https://lex.uz", ["Lex", "LEX"]),
        ["mygov"] = ("https://my.gov.uz", ["my.gov.uz", "MyGov"]),
    };

    public static IEnumerable<Skill> All()
    {
        const string SiteNames = "(?:https?://)?[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+(?:/[^\\s]*)?|google drive|google docs|google sheets|google slides|google meet|telegram web|google|gugl|youtube|yutub|gmail|chatgpt|gemini|claude|deepseek|wikipedia|vikipediya|википедия|github|classroom|klassrum|drive|docs|sheets|slides|meet|translate|tarjimon|переводчик|maps|instagram|facebook|yandex|яндекс|olx|kundalik|emaktab|lex|mygov";
        const string Goo = "(?:google|gugl|гугл)";
        var next = new Dictionary<string, string> { ["direction"] = "next" };
        var prev = new Dictionary<string, string> { ["direction"] = "prev" };
        var zIn = new Dictionary<string, string> { ["direction"] = "in" };
        var zOut = new Dictionary<string, string> { ["direction"] = "out" };
        var zReset = new Dictionary<string, string> { ["direction"] = "reset" };

        yield return new Skill("browser.open_site", "open website by name or domain", ["site"],
            ["website", "site", "sayt", "сайт", ".com", ".uz", ".org"],
            [
                new("en", $"(?:open|go to|visit) (?:the )?(?:(?:web)?site )?(?<site>{SiteNames})(?: in (?:the )?browser)?"),
                new("uz", $"(?:brauzerda )?(?<site>{SiteNames})(?: saytini|ni)? (?:och|ochib ber)"),
                new("uz", $"(?<site>{SiteNames})(?:‘?ga|ga) kir"),
                new("ru", $"(?:открой|зайди на) (?:сайт )?(?<site>{SiteNames})(?: в браузере)?"),
            ],
            OpenSite);

        yield return new Skill("browser.google", "type a search into Google", ["query"],
            ["google", "gugl", "гугл", "загугли"],
            [
                new("en", $"(?:open )?{Goo},? (?:and )?(?:then )?(?:write|type|search(?: for)?|find) (?<query>.+)"),
                new("en", $"(?:search(?: for)?|find|write|type) (?<query>.+) (?:on|in) {Goo}"),
                new("en", $"search {Goo} for (?<query>.+)"),
                new("uz", $"{Goo}(?:ni)? (?:och|ochib),? (?<query>.+) (?:(?:deb )?yoz|qidir|izla)"),
                new("uz", $"{Goo}‘?da(?:n)? (?<query>.+) (?:qidir|qidirib ber|izla|izlab ber|top|(?:deb )?yoz)"),
                new("ru", $"открой {Goo}(?: и)? (?:напиши|найди|введи) (?<query>.+)"),
                new("ru", $"(?:найди|поищи) (?:в |на )?{Goo}[еа]? (?<query>.+)"),
                new("ru", "загугли (?<query>.+)"),
            ],
            GoogleSearch);

        yield return new Skill("browser.new_tab", "open a new browser tab", [],
            ["new tab", "yangi tab", "yangi varaq", "новую вкладку"],
            [
                new("en", "(?:open |create )?(?:a )?new tab(?: in (?:the )?browser)?"),
                new("uz", "yangi (?:tab|varaq|vkladka)(?: och| ochib ber)?"),
                new("ru", "(?:открой |создай )?новую вкладку(?: в браузере)?"),
            ],
            NewTab);

        yield return new Skill("browser.close_tab", "close current browser tab", [],
            ["close tab", "tab yop", "varaq yop", "закрой вкладку"],
            [
                new("en", "close (?:this |the |current )?tab"),
                new("uz", "(?:shu |bu |joriy )?(?:tab|varaq|vkladka)(?:ni)? yop(?:ib qo‘y|ib qoy)?"),
                new("ru", "закрой (?:эту |текущую )?вкладку"),
            ],
            CloseTab);

        yield return new Skill("browser.reopen_tab", "reopen last closed browser tab", [],
            ["reopen tab", "restore tab", "qayta och", "верни вкладку", "восстанови вкладку"],
            [
                new("en", "(?:reopen|restore) (?:the )?(?:last |closed )?tab"),
                new("en", "undo close tab"),
                new("uz", "(?:oxirgi |yopilgan )?(?:tab|varaq|vkladka)(?:ni)? (?:qayta och|tikla)"),
                new("ru", "(?:верни|восстанови|открой заново) (?:последнюю |закрытую )?вкладку"),
            ],
            ReopenTab);

        yield return new Skill("browser.next_tab", "switch tab: direction next/prev", ["direction?"],
            ["next tab", "previous tab", "prev tab", "keyingi tab", "keyingi varaq", "oldingi tab", "следующая вкладка", "предыдущая вкладка"],
            [
                new("en", "(?:go to |switch to )?(?:the )?next tab", next),
                new("en", "(?:go to |switch to )?(?:the )?(?:previous|prev) tab", prev),
                new("uz", "keyingi (?:tab|varaq|vkladka)(?:(?:ga|qa) o‘?t)?", next),
                new("uz", "oldingi (?:tab|varaq|vkladka)(?:(?:ga|qa) o‘?t)?", prev),
                new("ru", "(?:следующая|переключи на следующую) вкладк[ау]", next),
                new("ru", "(?:предыдущая|переключи на предыдущую) вкладк[ау]", prev),
            ],
            NextTab);

        yield return new Skill("browser.back", "go back in browser history", [],
            ["go back", "previous page", "browser back", "orqaga", "ortga", "назад"],
            [
                new("en", "(?:go )?back(?: in (?:the )?browser)?"),
                new("en", "(?:previous page|browser back)"),
                new("uz", "(?:brauzerda )?(?:orqaga|ortga)(?: qayt)?"),
                new("uz", "oldingi sahifa(?:ga)?"),
                new("ru", "(?:вернись )?назад(?: в браузере)?"),
                new("ru", "предыдущая страница"),
            ],
            run => HistoryNav(run, back: true));

        yield return new Skill("browser.forward", "go forward in browser history", [],
            ["go forward", "next page", "browser forward", "oldinga", "вперед", "вперёд"],
            [
                new("en", "(?:go )?forward(?: in (?:the )?browser)?"),
                new("en", "(?:next page|browser forward)"),
                new("uz", "(?:brauzerda )?oldinga(?: o‘t| ot| yur)?"),
                new("uz", "keyingi sahifa(?:ga)?"),
                new("ru", "(?:перейди )?впер[её]д(?: в браузере)?"),
                new("ru", "следующая страница"),
            ],
            run => HistoryNav(run, back: false));

        yield return new Skill("browser.reload", "reload current browser page", [],
            ["reload", "refresh", "yangila", "qayta yukla", "обнови", "перезагрузи"],
            [
                new("en", "(?:reload|refresh)(?: (?:the |this )?page| (?:the )?browser)?"),
                new("uz", "(?:sahifani )?(?:yangila|yangilab ber|qayta yukla)"),
                new("ru", "(?:обнови|перезагрузи)(?: (?:эту )?страницу| браузер)?"),
            ],
            Reload);

        yield return new Skill("browser.zoom", "browser zoom: direction in/out/reset", ["direction"],
            ["zoom", "masshtab", "yaqinlashtir", "uzoqlashtir", "масштаб", "приблизь", "отдали"],
            [
                new("en", "zoom in(?: on (?:the )?page)?", zIn),
                new("en", "make (?:the )?page (?:bigger|larger)", zIn),
                new("en", "zoom out(?: on (?:the )?page)?", zOut),
                new("en", "make (?:the )?page smaller", zOut),
                new("en", "(?:reset zoom|zoom 100%?)", zReset),
                new("uz", "(?:sahifani (?:yaqinlashtir|kattalashtir)|yaqinlashtir)", zIn),
                new("uz", "(?:sahifani (?:uzoqlashtir|kichraytir)|uzoqlashtir)", zOut),
                new("uz", "(?:masshtabni|zoomni) (?:tikla|qaytar|100%?(?: qil)?)", zReset),
                new("ru", "(?:приблизь|увеличь)(?: (?:эту )?страницу| масштаб)?", zIn),
                new("ru", "(?:отдали|уменьши)(?: (?:эту )?страницу| масштаб)?", zOut),
                new("ru", "(?:сбрось масштаб|обычный масштаб)", zReset),
            ],
            Zoom);

        yield return new Skill("browser.find_on_page", "find text on current browser page", ["query"],
            ["find on page", "on this page", "on the page", "sahifada", "на странице"],
            [
                new("en", "find (?<query>.+) on (?:this |the )?page"),
                new("en", "search (?:this |the )?page for (?<query>.+)"),
                new("en", "find on page (?<query>.+)"),
                new("uz", "(?:shu )?sahifada(?:n)? (?<query>.+) (?:top|qidir|izla)"),
                new("ru", "(?:найди|поищи) (?:на|в) (?:этой )?странице (?<query>.+)"),
            ],
            FindOnPage);

        yield return new Skill("browser.download_page", "open Save As dialog for page", [],
            ["download page", "save page", "save this page", "sahifani saqla", "sahifani yuklab", "сохрани страницу", "скачай страницу"],
            [
                new("en", "(?:download|save) (?:this |the )?(?:web ?)?page"),
                new("uz", "(?:shu |bu )?sahifani (?:yuklab ol|saqla|saqlab ol)"),
                new("ru", "(?:скачай|сохрани) (?:эту )?страницу"),
            ],
            DownloadPage);
    }

    private static async Task<SkillResult> OpenSite(SkillRun run)
    {
        var raw = run.Arg("site").Trim();
        var resolved = ResolveSite(raw);
        if (resolved is not { } site)
            return run.Fail(new($"I do not recognize the site “{raw}”.", $"«{raw}» saytini tanimadim.", $"Не знаю сайт «{raw}»."));

        var windows = await run.Windows();
        var already = windows.FirstOrDefault(t => IsSiteWindow(t, site.Titles));
        if (already != null)
        {
            var exact = StripBrowser(StripUnread(already)); // the full title, so no other window with a similar word is picked
            if ((await run.Call("switch_window", new { title = exact[..Math.Min(exact.Length, 100)], look = false })).Ok)
                return run.Verified(new($"{site.Label} is open.", $"{site.Label} ochildi.", $"{site.Label} открыт."));
        }

        var cannot = new Say($"I could not open {site.Label}.", $"{site.Label} ni ocha olmadim.", $"Не удалось открыть {site.Label}.");
        if (!(await run.Call("open_item", new { target = site.Url })).Ok) return run.Fail(cannot);

        if (await run.Until(async () => (await run.Windows()).Any(t => IsSiteWindow(t, site.Titles)), 8000, 300))
            return run.Verified(new($"{site.Label} is open.", $"{site.Label} ochildi.", $"{site.Label} открыт."));

        return run.Unverified(new($"I opened {site.Label}, but cannot confirm its window appeared.",
            $"{site.Label} ni ochdim, lekin oynasi chiqqanini tasdiqlay olmadim.",
            $"Открыл {site.Label}, но не могу подтвердить, что окно появилось."));
    }

    private static async Task<SkillResult> GoogleSearch(SkillRun run)
    {
        var query = run.Arg("query");
        var cannotOpen = new Say("I could not open Google.", "Google’ni ocha olmadim.", "Не удалось открыть Google.");

        var googleWin = (await run.Windows()).FirstOrDefault(IsGooglePage);
        if (googleWin != null)
        {
            if (!(await run.Call("switch_window", new { title = StripBrowser(StripUnread(googleWin)), look = false })).Ok)
                googleWin = null;
        }
        if (googleWin == null)
        {
            if (!(await run.Call("open_item", new { target = "https://www.google.com" })).Ok) return run.Fail(cannotOpen);
            if (!(await run.Call("wait_for_window", new { title = "Google", seconds = 15, look = false })).Ok) return run.Fail(cannotOpen);
        }

        for (int way = 1; way <= 2; way++)
        {
            bool focused = way == 1
                ? await run.Until(async () =>
                {
                    foreach (var box in ActionChecks.SearchBoxNames)
                        if ((await run.Call("type_text", new { text = " ", field = box, exact = true })).Ok) return true;
                    return false;
                }, 1200, 400)
                : (await run.Call("press_keys", new { keys = "/" })).Ok;
            if (!focused) { if (run.Denied) break; continue; }
            if (!(await run.Call("press_keys", new { keys = "ctrl+a" })).Ok) continue;
            if (!(await run.Call("type_text", new { text = query })).Ok) continue;
            if (!(await run.Call("press_keys", new { keys = "enter" })).Ok) continue;

            if (await run.Until(async () => (await run.Windows()).Any(t => IsGoogleResultsFor(t, query))))
                return run.Verified(new($"Searched Google for “{query}”.", $"Google’da «{query}» qidirildi.", $"Набрал «{query}» в поиске Google."));
        }
        var unsure = new Say($"I tried to search “{query}” on Google, but cannot confirm it worked.",
            $"Google’da «{query}» ni qidirishga urindim, lekin natijani tasdiqlay olmadim.",
            $"Пытался найти «{query}» в Google, но не могу это подтвердить.");
        return run.Touched && !run.Denied ? run.Unverified(unsure) : run.Fail(unsure);
    }

    private static async Task<SkillResult> NewTab(SkillRun run)
    {
        if (await FocusBrowser(run) is not { } before)
            return run.Fail(NoBrowser());

        var beforeTabs = await ReadTabs(run);
        if (!(await run.Call("press_keys", new { keys = "ctrl+t" })).Ok)
            return run.Fail(new("Could not open a new tab.", "Yangi varaq ocha olmadim.", "Не удалось открыть новую вкладку."));

        if (await run.Until(async () =>
        {
            var afterTabs = await ReadTabs(run);
            if (beforeTabs.Count > 0 && afterTabs.Count > beforeTabs.Count) return true;
            var afterWin = (await run.Windows()).FirstOrDefault(IsBrowserWindow) ?? "";
            var afterClean = StripBrowser(StripUnread(afterWin));
            return afterClean != before && NewTabRx.IsMatch(afterClean);
        }))
            return run.Verified(new("Opened a new tab.", "Yangi varaq ochildi.", "Открыл новую вкладку."));

        return run.Unverified(new("I tried to open a new tab, but cannot confirm it opened.",
            "Yangi varaq ochishga urindim, lekin ochilganini tasdiqlay olmadim.",
            "Пытался открыть новую вкладку, но не могу это подтвердить."));
    }

    private static async Task<SkillResult> CloseTab(SkillRun run)
    {
        if (await FocusBrowser(run) is not { } before)
            return run.Fail(NoBrowser());

        var beforeWins = (await run.Windows()).Count(IsBrowserWindow);
        var beforeTabs = await ReadTabs(run);
        if (!(await run.Call("press_keys", new { keys = "ctrl+w" })).Ok)
            return run.Fail(new("Could not close the tab.", "Varaqni yopa olmadim.", "Не удалось закрыть вкладку."));

        if (await run.Until(async () =>
        {
            var wins = await run.Windows();
            if (wins.Count(IsBrowserWindow) < beforeWins) return true;
            if (beforeTabs.Count > 0 && (await ReadTabs(run)).Count < beforeTabs.Count) return true;
            var afterWin = wins.FirstOrDefault(IsBrowserWindow);
            return beforeTabs.Count == 0 && afterWin != null && StripBrowser(StripUnread(afterWin)) != before;
        }))
            return run.Verified(new("Tab closed.", "Varaq yopildi.", "Вкладка закрыта."));

        return run.Unverified(new("I tried to close the tab, but cannot confirm it closed.",
            "Varaqni yopishga urindim, lekin yopilganini tasdiqlay olmadim.",
            "Пытался закрыть вкладку, но не могу это подтвердить."));
    }

    private static async Task<SkillResult> ReopenTab(SkillRun run)
    {
        if (await FocusBrowser(run) is not { } before)
            return run.Fail(NoBrowser());

        var beforeTabs = await ReadTabs(run);
        if (!(await run.Call("press_keys", new { keys = "ctrl+shift+t" })).Ok)
            return run.Fail(new("Could not reopen the tab.", "Yopilgan varaqni qaytara olmadim.", "Не удалось восстановить вкладку."));

        string? reopened = null;
        if (await run.Until(async () =>
        {
            var afterTabs = await ReadTabs(run);
            var afterWin = (await run.Windows()).FirstOrDefault(IsBrowserWindow) ?? "";
            var afterClean = StripBrowser(StripUnread(afterWin));
            bool grew = beforeTabs.Count > 0 && afterTabs.Count > beforeTabs.Count;
            bool changed = afterClean.Length > 0 && afterClean != before;
            if (!grew && !changed) return false;
            reopened = afterClean;
            return true;
        }))
            return run.Verified(new($"Reopened tab “{reopened}”.", $"«{reopened}» varag‘i qayta ochildi.", $"Восстановил вкладку «{reopened}»."));

        return run.Unverified(new("I tried to reopen the last tab, but cannot confirm it returned.",
            "Oxirgi varaqni qayta ochishga urindim, lekin qaytganini tasdiqlay olmadim.",
            "Пытался восстановить последнюю вкладку, но не могу это подтвердить."));
    }

    private static async Task<SkillResult> NextTab(SkillRun run)
    {
        var prev = run.Arg("direction") == "prev";
        if (await FocusBrowser(run) is not { } before)
            return run.Fail(NoBrowser());

        var beforeTabs = await ReadTabs(run);
        if (beforeTabs.Count == 1)
            return run.Verified(new("There is only one tab open.", "Faqat bitta varaq ochiq.", "Открыта только одна вкладка."));

        var beforeFocused = beforeTabs.FirstOrDefault(t => t.Focused)?.Name ?? "";
        var keys = prev ? "ctrl+shift+tab" : "ctrl+tab";
        if (!(await run.Call("press_keys", new { keys })).Ok)
            return run.Fail(new("Could not switch tabs.", "Varaqni almashtira olmadim.", "Не удалось переключить вкладку."));

        string? nowTitle = null;
        if (await run.Until(async () =>
        {
            var afterWin = (await run.Windows()).FirstOrDefault(IsBrowserWindow) ?? "";
            var afterClean = StripBrowser(StripUnread(afterWin));
            if (afterClean.Length > 0 && afterClean != before) { nowTitle = afterClean; return true; }
            var afterTabs = await ReadTabs(run);
            var afterFocused = afterTabs.FirstOrDefault(t => t.Focused)?.Name ?? "";
            if (afterFocused.Length > 0 && afterFocused != beforeFocused) { nowTitle = afterFocused; return true; }
            return false;
        }))
            return run.Verified(new($"Switched to “{nowTitle}”.", $"«{nowTitle}» varag‘iga o‘tildi.", $"Переключился на «{nowTitle}»."));

        return run.Unverified(new("I pressed the tab shortcut, but cannot confirm the tab changed.",
            "Varaq almashtirish tugmasini bosdim, lekin o‘zgarganini tasdiqlay olmadim.",
            "Нажал переключение вкладки, но не могу подтвердить изменение."));
    }

    private static async Task<SkillResult> HistoryNav(SkillRun run, bool back)
    {
        if (await FocusBrowser(run) is not { } before)
            return run.Fail(NoBrowser());

        var btnRx = back ? BackBtnRx : ForwardBtnRx;
        var snap = await run.Call("screen_snapshot", new { limit = 80 });
        var btn = snap.Ok ? ParseSnapshot(snap.Text).FirstOrDefault(i => i.Role == "button" && btnRx.IsMatch(i.Name)) : null;
        if (btn != null && !btn.Enabled)
            return run.Verified(back
                ? new("Cannot go back: this is the first page.", "Orqaga qaytib bo‘lmaydi: bu birinchi sahifa.", "Нельзя вернуться назад: это первая страница.")
                : new("Cannot go forward: this is the latest page.", "Oldinga o‘tib bo‘lmaydi: bu oxirgi sahifa.", "Нельзя перейти вперёд: это последняя страница."));

        bool acted = btn != null
            ? (await run.Call("act", new { @ref = btn.Ref, action = "click" })).Ok
            : (await run.Call("press_keys", new { keys = back ? "alt+left" : "alt+right" })).Ok;
        if (!acted)
            return run.Fail(back
                ? new("Could not go back.", "Orqaga qayta olmadim.", "Не удалось вернуться назад.")
                : new("Could not go forward.", "Oldinga o‘ta olmadim.", "Не удалось перейти вперёд."));

        string? after = null;
        if (await run.Until(async () =>
        {
            var w = (await run.Windows()).FirstOrDefault(IsBrowserWindow) ?? "";
            var c = StripBrowser(StripUnread(w));
            if (c.Length == 0 || c == before) return false;
            after = c;
            return true;
        }))
            return run.Verified(back
                ? new($"Went back to “{after}”.", $"«{after}» sahifasiga qaytildi.", $"Вернулся на «{after}».")
                : new($"Went forward to “{after}”.", $"«{after}» sahifasiga o‘tildi.", $"Перешёл на «{after}»."));

        return run.Unverified(back
            ? new("I tried to go back, but cannot confirm the page changed.", "Orqaga qaytishga urindim, lekin sahifa o‘zgarganini tasdiqlay olmadim.", "Пытался вернуться назад, но не могу подтвердить смену страницы.")
            : new("I tried to go forward, but cannot confirm the page changed.", "Oldinga o‘tishga urindim, lekin sahifa o‘zgarganini tasdiqlay olmadim.", "Пытался перейти вперёд, но не могу подтвердить смену страницы."));
    }

    private static async Task<SkillResult> Reload(SkillRun run)
    {
        if (await FocusBrowser(run) is null)
            return run.Fail(NoBrowser());

        var snap = await run.Call("screen_snapshot", new { limit = 80 });
        var btn = snap.Ok ? ParseSnapshot(snap.Text).FirstOrDefault(i => i.Role == "button" && ReloadBtnRx.IsMatch(i.Name)) : null;

        SkillRun.ToolAnswer actRes = btn != null
            ? await run.Call("act", new { @ref = btn.Ref, action = "click" })
            : await run.Call("press_keys", new { keys = "f5" });
        if (!actRes.Ok)
            return run.Fail(new("Could not reload the page.", "Sahifani yangilay olmadim.", "Не удалось обновить страницу."));

        bool sawReloading = StopLoadDiffRx.IsMatch(actRes.Text);
        if (!sawReloading)
        {
            sawReloading = await run.Until(async () =>
            {
                var s = await run.Call("screen_snapshot", new { limit = 80 });
                return s.Ok && ParseSnapshot(s.Text).Any(i => i.Role == "button" && StopLoadRx.IsMatch(i.Name));
            }, 2500, 150);
        }

        if (sawReloading)
        {
            await run.Until(async () =>
            {
                var s = await run.Call("screen_snapshot", new { limit = 80 });
                return s.Ok && ParseSnapshot(s.Text).Any(i => i.Role == "button" && ReloadBtnRx.IsMatch(i.Name));
            }, 6000, 200);
            return run.Verified(new("Page reloaded.", "Sahifa yangilandi.", "Страница обновлена."));
        }

        return run.Unverified(new("I triggered reload, but cannot confirm the page reloaded.",
            "Sahifani yangilashga urindim, lekin yangilanganini tasdiqlay olmadim.",
            "Запустил обновление, но не могу подтвердить, что страница перезагрузилась."));
    }

    private static async Task<SkillResult> Zoom(SkillRun run)
    {
        var dir = run.Arg("direction");
        if (dir is not ("in" or "out" or "reset"))
            return run.Fail(new("Say zoom in, zoom out, or reset zoom.", "Yaqinlashtir, uzoqlashtir yoki tiklashni ayting.", "Скажите приблизить, отдать или сбросить масштаб."));

        if (await FocusBrowser(run) is null)
            return run.Fail(NoBrowser());

        var failMsg = new Say("Could not change browser zoom.", "Sahifa masshtabini o‘zgartira olmadim.", "Не удалось изменить масштаб страницы.");

        if (dir == "reset")
        {
            var beforeSnap = await run.Call("screen_snapshot", new { limit = 120 });
            var beforePct = beforeSnap.Ok ? ReadZoomPct(beforeSnap.Text) : null;
            if (!(await run.Call("press_keys", new { keys = "ctrl+0" })).Ok) return run.Fail(failMsg);
            if (beforePct is { } bp && bp != 100)
            {
                if (await run.Until(async () =>
                {
                    var s = await run.Call("screen_snapshot", new { limit = 120 });
                    if (!s.Ok) return false;
                    var now = ReadZoomPct(s.Text);
                    return now == null || now == 100;
                }))
                    return run.Verified(new("Zoom reset to 100%.", "Masshtab 100% ga qaytarildi.", "Масштаб сброшен до 100%."));
            }
            return run.Unverified(new("I pressed Ctrl+0 to reset zoom, but cannot confirm it changed.",
                "Masshtabni tiklash uchun Ctrl+0 bosdim, lekin o‘zgarganini tasdiqlay olmadim.",
                "Нажал Ctrl+0 для сброса масштаба, но не могу подтвердить изменение."));
        }

        // UiTools.press_keys does not support '+' or '-', so zoom in/out goes through the browser's Zoom bubble or menu.
        var snap = await run.Call("screen_snapshot", new { limit = 150 });
        if (!snap.Ok) return run.Fail(failMsg);
        var items = ParseSnapshot(snap.Text);
        int? beforeZoom = ReadZoomPct(snap.Text);
        var opener = items.FirstOrDefault(i => i.Role == "button" && ZoomLabelRx.IsMatch(i.Name))
                     ?? items.FirstOrDefault(i => i.Role == "button" && MenuBtnRx.IsMatch(i.Name));
        if (opener == null || !(await run.Call("act", new { @ref = opener.Ref, action = "click" })).Ok)
            return run.Fail(failMsg);

        var targetRx = dir == "in" ? ZoomInRx : ZoomOutRx;
        string? zBtnRef = null;
        if (!await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { text = true, limit = 180 });
            if (!s.Ok) return false;
            var hit = ParseSnapshot(s.Text).FirstOrDefault(i => i.Role == "button" && targetRx.IsMatch(i.Name));
            if (hit == null) return false;
            zBtnRef = hit.Ref;
            return true;
        }))
        {
            await run.Call("press_keys", new { keys = "esc" });
            return run.Fail(failMsg);
        }

        if (!(await run.Call("act", new { @ref = zBtnRef!, action = "click" })).Ok)
        {
            await run.Call("press_keys", new { keys = "esc" });
            return run.Fail(failMsg);
        }

        int? afterZoom = null;
        bool ok = await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { text = true, limit = 180 });
            if (!s.Ok) return false;
            afterZoom = ReadZoomPct(s.Text);
            if (afterZoom is not { } a) return false;
            if (beforeZoom is { } b) return dir == "in" ? a > b : a < b;
            return a != 100;
        });
        await run.Call("press_keys", new { keys = "esc" });

        return ok
            ? run.Verified(new($"Zoom is now {afterZoom}%.", $"Masshtab hozir {afterZoom}%.", $"Масштаб сейчас {afterZoom}%."))
            : run.Unverified(new("I clicked zoom, but cannot confirm the percentage changed.",
                "Masshtab tugmasini bosdim, lekin foiz o‘zgarganini tasdiqlay olmadim.",
                "Нажал кнопку масштаба, но не могу подтвердить изменение."));
    }

    private static async Task<SkillResult> FindOnPage(SkillRun run)
    {
        var query = run.Arg("query").Trim();
        if (await FocusBrowser(run) is null)
            return run.Fail(NoBrowser());

        if (!(await run.Call("press_keys", new { keys = "ctrl+f" })).Ok)
            return run.Fail(new("Could not open Find on page.", "Sahifadan qidiruvni ocha olmadim.", "Не удалось открыть поиск на странице."));

        SnapItem? findBox = null;
        if (!await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { limit = 120 });
            if (!s.Ok) return false;
            findBox = ParseSnapshot(s.Text).FirstOrDefault(i => i.Role == "edit" && FindBoxRx.IsMatch(i.Name));
            return findBox != null;
        }))
            return run.Unverified(new("I pressed Ctrl+F, but could not find the search box to confirm.",
                "Ctrl+F bosdim, lekin qidiruv maydonini topa olmadim.",
                "Нажал Ctrl+F, но не нашёл поле поиска на странице."));

        if (!(await run.Call("act", new { @ref = findBox!.Ref, action = "type", text = query, replace = true, submit = true })).Ok)
            return run.Fail(new("Could not type into Find on page.", "Qidiruv maydoniga yoza olmadim.", "Не удалось ввести текст в поиск на странице."));

        string? countText = null;
        bool hasQuery = false;
        if (await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { text = true, limit = 120 });
            if (!s.Ok) return false;
            var m = FindCountRx.Match(s.Text);
            if (m.Success) { countText = $"{m.Groups["cur"].Value}/{m.Groups["tot"].Value}"; return true; }
            var box = ParseSnapshot(s.Text).FirstOrDefault(i => i.Role == "edit" && FindBoxRx.IsMatch(i.Name));
            if (box != null && box.Value.Equals(query, StringComparison.OrdinalIgnoreCase)) { hasQuery = true; return true; }
            return false;
        }))
        {
            if (countText != null)
                return run.Verified(new($"Found “{query}” on the page ({countText}).", $"Sahifada «{query}» qidirildi ({countText}).", $"Поиск «{query}» на странице ({countText})."));
            if (hasQuery)
                return run.Verified(new($"Typed “{query}” into Find on page.", $"Sahifa qidiruviga «{query}» yozildi.", $"Ввёл «{query}» в поиск на странице."));
        }

        return run.Unverified(new($"I typed “{query}” into Find on page, but cannot confirm the matches.",
            $"Sahifa qidiruviga «{query}» yozdim, lekin natijani tasdiqlay olmadim.",
            $"Ввёл «{query}» в поиск на странице, но не могу подтвердить результат."));
    }

    private static async Task<SkillResult> DownloadPage(SkillRun run)
    {
        if (await FocusBrowser(run) is null)
            return run.Fail(NoBrowser());

        if (!(await run.Call("press_keys", new { keys = "ctrl+s" })).Ok)
            return run.Fail(new("Could not open the Save dialog.", "Saqlash oynasini ocha olmadim.", "Не удалось открыть окно сохранения."));

        if (await run.Until(async () =>
        {
            if ((await run.Windows()).Any(w => SaveDialogRx.IsMatch(w.Trim()))) return true;
            var s = await run.Call("screen_snapshot", new { limit = 120 });
            if (!s.Ok) return false;
            var items = ParseSnapshot(s.Text);
            return items.Any(i => i.Role == "edit" && FileNameFieldRx.IsMatch(i.Name))
                && items.Any(i => i.Role == "button" && SaveBtnRx.IsMatch(i.Name));
        }))
            return run.Verified(new("Opened the Save dialog for this page.", "Sahifani saqlash oynasi ochildi.", "Открыл окно сохранения страницы."));

        return run.Unverified(new("I pressed Ctrl+S, but cannot confirm the Save dialog opened.",
            "Ctrl+S bosdim, lekin saqlash oynasi ochilganini tasdiqlay olmadim.",
            "Нажал Ctrl+S, но не могу подтвердить, что окно сохранения открылось."));
    }

    private static Say NoBrowser() => new("No browser window is open.", "Brauzer oynasi ochiq emas.", "Окно браузера не открыто.");

    private static async Task<string?> FocusBrowser(SkillRun run)
    {
        var hit = (await run.Windows()).FirstOrDefault(IsBrowserWindow);
        if (hit == null) return null;
        var sw = await run.Call("switch_window", new { title = BrowserSwitchToken(hit), look = false });
        return sw.Ok ? StripBrowser(StripUnread(hit)) : null;
    }

    private static async Task<List<SnapItem>> ReadTabs(SkillRun run)
    {
        var s = await run.Call("screen_snapshot", new { query = "tab", limit = 200 });
        return s.Ok ? ParseSnapshot(s.Text).Where(i => i.Role == "tab").ToList() : [];
    }

    internal static (string Url, string Label, string[] Titles)? ResolveSite(string raw)
    {
        var clean = Regex.Replace(raw.Trim(), @"\s+", " ");
        if (KnownSites.TryGetValue(clean, out var known))
            return (known.Url, known.Titles[0], known.Titles);

        var m = DomainRx.Match(clean);
        if (!m.Success) return null;
        var host = m.Groups["host"].Value.ToLowerInvariant();
        if (IsForbiddenHost(host)) return null;
        var url = clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? clean
            : "https://" + clean;
        var baseName = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        var label = baseName.Split('.')[0];
        if (label.Length < 2) return null;
        return (url, baseName, [baseName, label]);
    }

    private static bool IsForbiddenHost(string host)
    {
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal))
            return true;
        if (IPAddress.TryParse(host, out var ip))
            return !WebTools.IsPublic(ip);
        return false;
    }

    internal static List<SnapItem> ParseSnapshot(string text)
    {
        var list = new List<SnapItem>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var m = SnapLineRx.Match(line);
            if (!m.Success) continue;
            list.Add(new SnapItem(
                m.Groups["ref"].Value,
                m.Groups["role"].Value.ToLowerInvariant(),
                m.Groups["name"].Value.Trim(),
                m.Groups["val"].Success ? m.Groups["val"].Value : "",
                !line.EndsWith("(disabled)", StringComparison.Ordinal),
                line.Contains(" *focused*", StringComparison.Ordinal)));
        }
        return list;
    }

    internal static int? ReadZoomPct(string text)
    {
        var m = ZoomLabelRx.Match(text);
        if (m.Success && int.TryParse(m.Groups["pct"].Value, out var p) && p is >= 25 and <= 500) return p;
        var bare = Regex.Match(text, @"(?m)^e\d+\s+\[text\]\s+(?<pct>\d{2,3})%\s*$");
        if (bare.Success && Regex.IsMatch(text, @"zoom|масштаб|masshtab", RegexOptions.IgnoreCase)
            && int.TryParse(bare.Groups["pct"].Value, out p) && ZoomStops.Contains(p)) return p;
        return null;
    }

    internal static string StripUnread(string title) => UnreadRx.Replace(title ?? "", "").Trim();
    internal static string StripBrowser(string title) => BrowserSuffixRx.Replace(title ?? "", "").Trim();
    internal static bool IsBrowserWindow(string title) => BrowserWindowRx.IsMatch(title ?? "");

    private static string BrowserSwitchToken(string title)
    {
        var m = BrowserWindowRx.Match(title);
        return m.Success ? m.Value : "Chrome";
    }

    /// <summary>A browser window where a whole part of the title is the site's name: "Meeting plan - Word" is not Meet.</summary>
    internal static bool IsSiteWindow(string windowTitle, string[] targets)
    {
        if (!IsBrowserWindow(windowTitle)) return false;
        var parts = Regex.Split(StripBrowser(StripUnread(windowTitle)), @"\s+[-—–|·:]\s+");
        return parts.Any(part => targets.Any(x => part.Equals(x, StringComparison.OrdinalIgnoreCase) || part.Equals("Google " + x, StringComparison.OrdinalIgnoreCase)));
    }

    internal static bool IsGooglePage(string title)
    {
        var t = StripBrowser(StripUnread(title));
        return t.Equals("Google", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" - Google Search", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" — Google Search", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" - Поиск в Google", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" - Google qidiruvi", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsGoogleResultsFor(string title, string query)
    {
        var t = StripUnread(title);
        return t.StartsWith(query + " - Google", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(query + " — Google", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(query + " - Поиск в Google", StringComparison.OrdinalIgnoreCase);
    }
}
