using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Reference skill: copy this shape. Open or reuse, act like a person, then PROVE it.</summary>
public static class YouTubeSkills
{
    private static readonly Regex PauseBtnRx = new(@"^(?:pause|пауза|pauza)(?:\s*\(k\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlayBtnRx = new(@"^(?:play|воспроизвести|смотреть|ijro etish)(?:\s*\(k\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EnterFullRx = new(@"^(?:full\s?screen|во весь экран|на весь экран|to‘liq ekran)(?:\s*\(f\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ExitFullRx = new(@"^(?:exit full\s?screen|выход из полноэкранного режима|выйти из полноэкранного режима|to‘liq ekrandan chiqish)(?:\s*\(f\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MuteBtnRx = new(@"^(?:mute|отключить звук|выключить звук|ovozni o‘chirish)(?:\s*\(m\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UnmuteBtnRx = new(@"^(?:unmute|включить звук|ovozni yoqish)(?:\s*\(m\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SettingsBtnRx = new(@"^(?:settings|настройки|sozlamalar)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SpeedMenuRx = new(@"(?:playback speed|скорость воспроизведения|ijro tezligi)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TimePairRx = new(@"\b(?<m>\d{1,2}):(?<s>\d{2})(?::(?<s2>\d{2}))?\s*/\s*\d{1,2}:\d{2}", RegexOptions.CultureInvariant);
    private static readonly Regex DurationOnlyRx = new(@"^\d{1,2}:\d{2}(?::\d{2})?$", RegexOptions.CultureInvariant);

    private static readonly Regex ChannelRx = new(@"\bverified\b|\bsubscribers?\b|подписчик|подтвержд|obunachi|tasdiqlangan| @[\w.]{3,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlayerButtonRx = new(@"^(?:pause|play|пауза|pauza|воспроизвести|смотреть|ijro etish)\s*\(k\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LikeBtnRx = new(@"^(?:like this video.*|like|i like this|лайк|нравится|yoqdi)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UnlikeBtnRx = new(@"^(?:unlike|remove like|убрать отметку .*|yoqdi belgisini olib tashlash)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NavLinks = new(StringComparer.OrdinalIgnoreCase)
    {
        "YouTube Home", "Home", "Shorts", "Subscriptions", "You", "History", "Playlists", "Your videos",
        "Watch later", "Liked videos", "Downloads", "Library", "Explore", "Trending", "Music", "Movies",
        "Live", "Gaming", "News", "Sports", "Learning", "Courses", "Podcasts", "Shopping",
        "Fashion & Beauty", "Settings", "Report history", "Help", "Send feedback", "About", "Press",
        "Copyright", "Contact us", "Creators", "Advertise", "Developers", "Terms", "Privacy",
        "Policy & Safety", "How YouTube works", "Test new features", "Sign in", "Skip navigation",
        "Главная", "Навигатор", "Подписки", "Вы", "История", "Плейлисты", "Смотреть позже",
        "Понравившиеся", "Bosh sahifa", "Obunalar", "Siz", "Tarix", "Keyinroq ko‘rish", "Yoqqan videolar"
    };

    private static readonly string[] SpeedSteps = ["0.25", "0.5", "0.75", "1", "1.25", "1.5", "1.75", "2"];

    public static IEnumerable<Skill> All()
    {
        const string Yt = "(?:youtube|you tube|yutub|ютуб)";
        const string Vid = $"(?:the )?(?:{Yt} )?video";
        const string Num = "(?<n>\\d{1,2}|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|1st|2nd|3rd|[4-9]th|10th|birinchi|ikkinchi|uchinchi|to‘rtinchi|beshinchi|oltinchi|yettinchi|sakkizinchi|to‘qqizinchi|o‘ninchi|первый|первое|второй|второе|третий|третье|четв[её]ртый|четв[её]ртое|пятый|пятое)";
        const string Sec = "(?<seconds>\\d{1,3}) ?(?:s|sec|secs|seconds?|soniya|sekund|сек|секунд\\w*)";
        const string Rate = "(?<rate>0[.,]25|0[.,]5|0[.,]75|1(?:[.,]0)?|1[.,]25|1[.,]5|1[.,]75|2(?:[.,]0)?|normal|oddiy|обычн\\w*)x?";

        var on = new Dictionary<string, string> { ["state"] = "on" };
        var off = new Dictionary<string, string> { ["state"] = "off" };
        var fwd = new Dictionary<string, string> { ["direction"] = "forward" };
        var back = new Dictionary<string, string> { ["direction"] = "back" };
        var up = new Dictionary<string, string> { ["direction"] = "up" };
        var down = new Dictionary<string, string> { ["direction"] = "down" };
        var norm = new Dictionary<string, string> { ["rate"] = "1" };

        yield return new Skill("youtube.search", "open or reuse YouTube and type a search in its search box", ["query"],
            ["youtube", "you tube", "yutub", "ютуб"],
            [
                new("en", $"(?:open )?{Yt},? (?:and )?(?:then )?(?:write|type|search(?: for)?|find) (?<query>.+)"),
                new("en", $"(?:search(?: for)?|find|write|type) (?<query>.+) (?:on|in) {Yt}"),
                new("en", $"search {Yt} for (?<query>.+)"),
                new("uz", $"{Yt}(?:ni)? (?:och|ochib),? (?<query>.+?) (?:(?:deb )?yoz|qidir|izla)"),
                new("uz", $"{Yt}‘?da(?:n)? (?<query>.+?) (?:qidir|qidirib ber|izla|izlab ber|top|(?:deb )?yoz)"),
                new("ru", $"открой {Yt}(?: и)? (?:напиши|найди|введи) (?<query>.+)"),
                new("ru", $"(?:найди|поищи) (?:на|в) {Yt}е? (?<query>.+)"),
            ],
            Search);

        yield return new Skill("youtube.play_result", "play nth YouTube search result (1-10)", ["n"],
            ["play video", "play result", "first video", "second video", "third video", "videoni", "первое видео", "второе видео", "третье видео", "включи видео"],
            [
                new("en", $"(?:play|open|watch) (?:the )?{Num} (?:youtube )?(?:video|result)(?: on {Yt})?"),
                new("en", $"(?:play|open|watch) (?:youtube )?(?:video|result) (?:number )?{Num}(?: on {Yt})?"),
                new("uz", $"(?:{Yt}‘?da(?:gi)? )?{Num}[- ]?(?:chi )?videoni (?:qo‘y|qoy|och|yoq|ijro et)"),
                new("ru", $"(?:включи|открой|запусти) {Num}(?:-?е|й)? (?:видео|результат)(?: на {Yt}е?)?"),
            ],
            PlayResult);

        yield return new Skill("youtube.pause", "pause YouTube video", [],
            ["pause video", "pause youtube", "videoni pauza", "videoni to", "пауза ютуб", "останови видео"],
            [
                new("en", $"(?:pause|stop) {Vid}"),
                new("en", $"(?:pause {Yt}|{Yt} pause)"),
                new("uz", $"(?:{Yt}‘?da(?:gi)? )?videoni (?:pauza qil|to‘xtat(?:ib tur)?|toxtat(?:ib tur)?)"),
                new("uz", $"{Yt}(?:ni)? pauza qil"),
                new("ru", $"(?:поставь(?: на паузу)?|останови) (?:видео(?: на {Yt}е?)?|{Yt})"),
                new("ru", $"пауза (?:на )?{Yt}е?"),
            ],
            run => ToggleState(run, PauseBtnRx, PlayBtnRx, "on",
                new("YouTube video paused.", "YouTube videosi pauzaga qo‘yildi.", "Видео на YouTube поставлено на паузу."),
                new("YouTube video is already paused.", "YouTube videosi allaqachon pauzada.", "Видео на YouTube уже на паузе."),
                new("Could not find the pause button on YouTube.", "YouTube’da pauza tugmasini topa olmadim.", "Не удалось найти кнопку паузы на YouTube."),
                new("I clicked Pause on YouTube, but cannot confirm it paused.", "YouTube’da pauzani bosdim, lekin to‘xtaganini tasdiqlay olmadim.", "Нажал паузу на YouTube, но не могу подтвердить, что видео остановилось.")));

        yield return new Skill("youtube.play", "resume YouTube video", [],
            ["resume video", "unpause video", "resume youtube", "videoni davom", "продолжи видео", "возобнови видео"],
            [
                new("en", $"(?:resume|unpause|continue|play) {Vid}"),
                new("en", $"(?:resume|unpause) {Yt}"),
                new("uz", $"(?:{Yt}‘?da(?:gi)? )?videoni (?:davom ettir|yoq|ijro et|qo‘y|qoy)"),
                new("uz", "videoni (?:qayta|qaytib)(?: (?:qo‘y|qoy|yoq))?"),
                new("uz", "ijro et"),
                new("uz", $"{Yt}(?:ni)? davom ettir"),
                new("ru", $"(?:продолжи|возобнови|запусти) (?:видео(?: на {Yt}е?)?|{Yt})"),
            ],
            run => ToggleState(run, PlayBtnRx, PauseBtnRx, "on",
                new("YouTube video resumed.", "YouTube videosi davom ettirildi.", "Воспроизведение видео на YouTube продолжено."),
                new("YouTube video is already playing.", "YouTube videosi allaqachon ijro etilmoqda.", "Видео на YouTube уже воспроизводится."),
                new("Could not find the play button on YouTube.", "YouTube’da ijro tugmasini topa olmadim.", "Не удалось найти кнопку воспроизведения на YouTube."),
                new("I clicked Play on YouTube, but cannot confirm it started.", "YouTube’da ijroni bosdim, lekin boshlanganini tasdiqlay olmadim.", "Нажал воспроизведение на YouTube, но не могу подтвердить, что видео запустилось.")));

        yield return new Skill("youtube.like", "like the YouTube video", [],
            ["layk", "like the video", "like this video", "лайк"],
            [
                new("en", "like (?:the |this )?video"),
                new("uz", "(?:videoga )?(?:layk|like) (?:bos|qo‘y|qoy)"),
                new("ru", "поставь лайк(?: видео)?"),
            ],
            run => ToggleState(run, LikeBtnRx, UnlikeBtnRx, "on",
                new("Liked the video.", "Videoga layk bosildi.", "Поставил лайк."),
                new("The video is already liked.", "Videoga allaqachon layk bosilgan.", "Лайк уже стоит."),
                new("Could not find the like button.", "Layk tugmasini topa olmadim.", "Не нашёл кнопку лайка."),
                new("I pressed Like, but cannot confirm it.", "Laykni bosdim, lekin tasdiqlay olmadim.", "Нажал лайк, но не могу подтвердить.")));

        yield return new Skill("youtube.close", "close the YouTube tab (not the whole browser)", [],
            ["youtubeni yop", "close youtube", "закрой ютуб"],
            [new("en", $"close {Yt}(?: tab)?"), new("uz", $"{Yt}(?:ni)? yop(?:ib qo‘y)?"), new("ru", $"закрой {Yt}")],
            async run =>
            {
                var cannot = new Say("I could not close the YouTube tab.", "YouTube varag‘ini yopa olmadim.", "Не удалось закрыть вкладку YouTube.");
                if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok)
                    return run.Fail(new("YouTube is not open.", "YouTube ochiq emas.", "YouTube не открыт."));
                var title = (await run.Windows()).FirstOrDefault(IsYouTubeTitle);
                if (title == null) return run.Fail(cannot); // never press Ctrl+W without seeing YouTube
                if (!(await run.Call("press_keys", new { keys = "ctrl+w" })).Ok) return run.Fail(cannot);
                return await run.Until(async () => !(await run.Windows()).Contains(title))
                    ? run.Verified(new("The YouTube tab is closed.", "YouTube varag‘i yopildi.", "Вкладка YouTube закрыта."))
                    : run.Unverified(new("I pressed Ctrl+W, but cannot confirm the tab closed.", "Ctrl+W bosdim, lekin yopilganini tasdiqlay olmadim.", "Нажал Ctrl+W, но не могу подтвердить."));
            });

        yield return new Skill("youtube.fullscreen", "YouTube fullscreen: state on/off", ["state?"],
            ["fullscreen", "full screen", "to‘liq ekran", "toliq ekran", "полный экран", "во весь экран"],
            [
                new("en", $"(?:enter |enable |turn on )?(?:{Yt} |video )?full ?screen(?: on {Yt})?", on),
                new("en", $"make {Vid} full ?screen", on),
                new("en", $"(?:exit|leave|close|turn off) (?:{Yt} |video )?full ?screen", off),
                new("uz", $"(?:{Yt}(?:ni)? |videoni )?(?:to‘liq|toliq) ekranga (?:och|o‘tkaz|otkaz|qil)", on),
                new("uz", $"(?:{Yt}(?:da)? |videoda )?(?:to‘liq|toliq) ekrandan chiq", off),
                new("ru", $"(?:включи |открой )?(?:полный экран|во весь экран)(?: (?:на )?{Yt}е?| видео)?", on),
                new("ru", $"выйди из полноэкранного режима(?: (?:на )?{Yt}е?)?", off),
            ],
            Fullscreen);

        yield return new Skill("youtube.mute", "mute/unmute YouTube: state on/off", ["state?"],
            ["mute youtube", "unmute youtube", "mute the video", "mute video", "ovozsiz qil", "звук на ютуб", "звук в видео"],
            [
                new("en", $"mute (?:{Vid}|{Yt})", on),
                new("en", $"unmute (?:{Vid}|{Yt})", off),
                new("uz", $"(?:{Yt}‘?da(?:gi)? )?video(?:ning)? ovozini o‘chir", on),
                new("uz", $"{Yt}‘?da ovozni o‘chir", on),
                new("uz", "videoni ovozsiz qil", on),
                new("uz", $"(?:{Yt}‘?da(?:gi)? )?video(?:ning)? ovozini yoq", off),
                new("uz", $"{Yt}‘?da ovozni yoq", off),
                new("ru", $"(?:выключи|отключи) звук (?:в |на )?(?:видео|{Yt}е?)", on),
                new("ru", $"включи звук (?:в |на )?(?:видео|{Yt}е?)", off),
            ],
            Mute);

        yield return new Skill("youtube.skip", "skip YouTube video: direction forward/back, seconds?", ["direction", "seconds?"],
            ["skip forward", "skip back", "skip ahead", "rewind", "oldinga o‘tkaz", "orqaga o‘tkaz", "перемотай"],
            [
                new("en", $"(?:skip|jump|seek) (?:ahead|forward) (?:by )?{Sec}(?: (?:on {Yt}|in the video))?", fwd),
                new("en", $"(?:skip|jump|seek) (?:ahead|forward)(?: {Vid}| on {Yt})?", fwd),
                new("en", $"forward {Sec}(?: on {Yt})?", fwd),
                new("en", $"(?:skip|jump|go) back(?:ward)? (?:by )?{Sec}(?: (?:on {Yt}|in the video))?", back),
                new("en", $"rewind(?: {Vid})?(?: (?:by )?{Sec})?", back),
                new("en", $"skip back(?:ward)?(?: {Vid}| on {Yt})?", back),
                new("uz", $"(?:videoni )?{Sec} oldinga (?:o‘tkaz|otkaz|sur)", fwd),
                new("uz", "(?:videoni )?oldinga (?:o‘tkaz|otkaz|sur)", fwd),
                new("uz", $"(?:videoni )?{Sec} orqaga (?:o‘tkaz|otkaz|qaytar|sur)", back),
                new("uz", "(?:videoni )?orqaga (?:o‘tkaz|otkaz|qaytar|sur)", back),
                new("ru", $"перемотай(?: видео)? на {Sec} впер[её]д", fwd),
                new("ru", "перемотай(?: видео)? впер[её]д", fwd),
                new("ru", $"перемотай(?: видео)? на {Sec} назад", back),
                new("ru", "перемотай(?: видео)? назад", back),
            ],
            Skip);

        yield return new Skill("youtube.speed", "YouTube speed: rate 0.25-2 or direction up/down", ["rate?", "direction?"],
            ["video speed", "playback speed", "youtube speed", "tezligini", "tezlashtir", "sekinlashtir", "скорость видео", "ускорь видео", "замедли видео"],
            [
                new("en", $"(?:set |change )?(?:the )?(?:youtube |video |playback )?speed (?:to |at )?{Rate}"),
                new("en", $"(?:youtube |video |playback )?speed {Rate}"),
                new("en", $"speed up {Vid}", up),
                new("en", $"slow down {Vid}", down),
                new("en", $"normal (?:youtube |video |playback )?speed", norm),
                new("uz", $"(?:{Yt} |video |ijro )?tezligini {Rate} ?(?:ga )?(?:qil|qo‘y|qoy|o‘zgartir)"),
                new("uz", "videoni tezlashtir", up),
                new("uz", "videoni sekinlashtir", down),
                new("uz", $"(?:{Yt} |video |ijro )?tezligini oddiy(?:ga)? qil", norm),
                new("ru", $"(?:поставь |сделай )?скорость (?:видео |на {Yt}е? )?(?:на )?{Rate}"),
                new("ru", $"ускорь (?:видео|{Yt})", up),
                new("ru", $"замедли (?:видео|{Yt})", down),
                new("ru", $"обычная скорость(?: видео| на {Yt}е?)?", norm),
            ],
            Speed);
    }

    internal static async Task<SkillResult> Search(SkillRun run)
    {
        var query = run.Arg("query");
        var cannotOpen = new Say("I could not open YouTube.", "YouTube’ni ocha olmadim.", "Не удалось открыть YouTube.");

        // 1. Reuse the YouTube window that is there; otherwise open one and wait for it.
        if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok)
        {
            if (!(await run.Call("open_item", new { target = "https://www.youtube.com" })).Ok) return run.Fail(cannotOpen);
            if (!(await run.Call("wait_for_window", new { title = "YouTube", seconds = 15, look = false })).Ok) return run.Fail(cannotOpen);
        }

        // 2. First way: click the search box by its name (works with any keyboard layout). Second way: YouTube's "/" key.
        for (int way = 1; way <= 2; way++)
        {
            bool focused = way == 1
                // a page that is still loading has no search box yet: look for up to 4 seconds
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

            // 3. Proof: the window is now titled "<query> - YouTube".
            if (await run.Until(async () => (await run.Windows()).Any(t => IsResultsFor(t, query))))
                return run.Verified(new($"Typed “{query}” into YouTube search.", $"YouTube qidiruviga «{query}» yozildi.", $"Ввёл «{query}» в поиск YouTube."));
        }
        var unsure = new Say($"I tried to search “{query}” on YouTube, but I cannot confirm it worked.",
            $"YouTube’da «{query}» ni qidirishga urindim, lekin natijani tasdiqlay olmadim.",
            $"Пытался найти «{query}» на YouTube, но не могу это подтвердить.");
        return run.Touched && !run.Denied ? run.Unverified(unsure) : run.Fail(unsure);
    }

    private static async Task<SkillResult> PlayResult(SkillRun run)
    {
        var n = ParseOrdinal(run.Arg("n"));
        if (n is < 1 or > 10)
            return run.Fail(new("Give a video number from 1 to 10.", "1 dan 10 gacha video raqamini ayting.", "Укажите номер видео от 1 до 10."));

        var noYt = new Say("YouTube is not open.", "YouTube ochiq emas.", "YouTube не открыт.");
        if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok) return run.Fail(noYt);

        var before = (await run.Windows()).FirstOrDefault(IsYouTubeTitle) ?? "";
        var beforeClean = CleanPageTitle(before);

        var snap = await run.Call("screen_snapshot", new { limit = 200 });
        if (!snap.Ok) return run.Fail(new("Could not read the YouTube window.", "YouTube oynasini o‘qiy olmadim.", "Не удалось прочитать окно YouTube."));

        var candidates = VideoCandidates(BrowserSkills.ParseSnapshot(snap.Text));
        if (candidates.Count < n)
            return run.Fail(new($"I could not find result #{n} on YouTube.", $"YouTube’da {n}-natijani topa olmadim.", $"Не удалось найти результат №{n} на YouTube."));

        var target = candidates[n - 1];
        if (!(await run.Call("act", new { @ref = target.Ref, action = "click" })).Ok)
            return run.Fail(new($"Could not click result #{n} on YouTube.", $"YouTube’da {n}-natijani bosa olmadim.", $"Не удалось нажать результат №{n} на YouTube."));

        string? playedTitle = null;
        if (await run.Until(async () =>
        {
            var hit = (await run.Windows()).Select(CleanPageTitle)
                .FirstOrDefault(t => IsVideoChanged(beforeClean, t));
            if (hit == null) return false;
            // a changed title is not enough (a channel page changes it too): a video player must be there
            var s = await run.Call("screen_snapshot", new { limit = 200 });
            if (!s.Ok || !BrowserSkills.ParseSnapshot(s.Text).Any(i => i.Role == "button" && PlayerButtonRx.IsMatch(i.Name))) return false;
            playedTitle = StripYouTubeSuffix(hit);
            return true;
        }))
            return run.Verified(new($"Playing “{playedTitle}” on YouTube.", $"YouTube’da «{playedTitle}» qo‘yildi.", $"Включил «{playedTitle}» на YouTube."));

        return run.Unverified(new($"I clicked result #{n} on YouTube, but cannot confirm the video started.",
            $"YouTube’da {n}-natijani bosdim, lekin video ochilganini tasdiqlay olmadim.",
            $"Нажал результат №{n} на YouTube, но не могу подтвердить, что видео открылось."));
    }

    private static async Task<SkillResult> ToggleState(SkillRun run, Regex clickRx, Regex proofRx, string targetState,
        Say verified, Say already, Say notFound, Say unverified)
    {
        if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok)
            return run.Fail(new("YouTube is not open.", "YouTube ochiq emas.", "YouTube не открыт."));

        var snap = await run.Call("screen_snapshot", new { limit = 200 });
        if (!snap.Ok) return run.Fail(notFound);
        var items = BrowserSkills.ParseSnapshot(snap.Text);
        var btn = items.FirstOrDefault(i => i.Role == "button" && clickRx.IsMatch(i.Name));
        var opp = items.FirstOrDefault(i => i.Role == "button" && proofRx.IsMatch(i.Name));
        if (btn == null && opp != null) return run.Verified(already);
        if (btn == null) return run.Fail(notFound);

        if (!(await run.Call("act", new { @ref = btn.Ref, action = "click" })).Ok)
            return run.Fail(notFound);

        if (await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { limit = 200 });
            return s.Ok && BrowserSkills.ParseSnapshot(s.Text).Any(i => i.Role == "button" && proofRx.IsMatch(i.Name));
        }))
            return run.Verified(verified);

        return run.Unverified(unverified);
    }

    private static async Task<SkillResult> Fullscreen(SkillRun run)
    {
        var wantOff = run.Arg("state") == "off";
        var clickRx = wantOff ? ExitFullRx : EnterFullRx;
        var proofRx = wantOff ? EnterFullRx : ExitFullRx;
        return await ToggleState(run, clickRx, proofRx, wantOff ? "off" : "on",
            wantOff
                ? new("Exited YouTube full screen.", "YouTube to‘liq ekrandan chiqdi.", "Вышел из полноэкранного режима YouTube.")
                : new("YouTube is now in full screen.", "YouTube to‘liq ekranga o‘tdi.", "YouTube переведён в полноэкранный режим."),
            wantOff
                ? new("YouTube is already out of full screen.", "YouTube allaqachon oddiy rejimda.", "YouTube уже не в полноэкранном режиме.")
                : new("YouTube is already in full screen.", "YouTube allaqachon to‘liq ekranda.", "YouTube уже в полноэкранном режиме."),
            new("Could not find the full screen button on YouTube.", "YouTube’da to‘liq ekran tugmasini topa olmadim.", "Не удалось найти кнопку полного экрана на YouTube."),
            new("I clicked full screen on YouTube, but cannot confirm it changed.", "YouTube’da to‘liq ekran tugmasini bosdim, lekin o‘zgarganini tasdiqlay olmadim.", "Нажал кнопку полного экрана на YouTube, но не могу подтвердить изменение."));
    }

    private static async Task<SkillResult> Mute(SkillRun run)
    {
        var wantOff = run.Arg("state") == "off";
        var clickRx = wantOff ? UnmuteBtnRx : MuteBtnRx;
        var proofRx = wantOff ? MuteBtnRx : UnmuteBtnRx;
        return await ToggleState(run, clickRx, proofRx, wantOff ? "off" : "on",
            wantOff
                ? new("YouTube video unmuted.", "YouTube videosi ovozi yoqildi.", "Звук видео на YouTube включён.")
                : new("YouTube video muted.", "YouTube videosi ovozi o‘chirildi.", "Звук видео на YouTube выключен."),
            wantOff
                ? new("YouTube video is already unmuted.", "YouTube videosi ovozi allaqachon yoniq.", "Звук видео на YouTube уже включён.")
                : new("YouTube video is already muted.", "YouTube videosi ovozi allaqachon o‘chiq.", "Звук видео на YouTube уже выключен."),
            new("Could not find the mute button on YouTube.", "YouTube’da ovoz tugmasini topa olmadim.", "Не удалось найти кнопку звука на YouTube."),
            new("I clicked the mute button on YouTube, but cannot confirm it changed.", "YouTube’da ovoz tugmasini bosdim, lekin o‘zgarganini tasdiqlay olmadim.", "Нажал кнопку звука на YouTube, но не могу подтвердить изменение."));
    }

    private static async Task<SkillResult> Skip(SkillRun run)
    {
        var back = run.Arg("direction") == "back";
        var seconds = int.TryParse(run.Arg("seconds"), out var s) && s > 0 ? Math.Clamp(s, 5, 120) : 10;
        if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok)
            return run.Fail(new("YouTube is not open.", "YouTube ochiq emas.", "YouTube не открыт."));

        int? beforeSec = await ReadVideoTimeSeconds(run);
        var keys = BuildSkipKeys(back, seconds);
        var failMsg = new Say("Could not skip the YouTube video.", "YouTube videosini o‘tkaza olmadim.", "Не удалось перемотать видео на YouTube.");
        if (!(await run.Call("press_keys", new { keys })).Ok) return run.Fail(failMsg);

        if (beforeSec is { } b)
        {
            int? afterSec = null;
            if (await run.Until(async () =>
            {
                afterSec = await ReadVideoTimeSeconds(run);
                return afterSec is { } a && (back ? a < b : a > b);
            }))
                return run.Verified(back
                    ? new($"Skipped back to {FormatTime(afterSec!.Value)} on YouTube.", $"YouTube’da {FormatTime(afterSec!.Value)} ga orqaga o‘tkazildi.", $"Перемотал назад до {FormatTime(afterSec!.Value)} на YouTube.")
                    : new($"Skipped forward to {FormatTime(afterSec!.Value)} on YouTube.", $"YouTube’da {FormatTime(afterSec!.Value)} ga oldinga o‘tkazildi.", $"Перемотал вперёд до {FormatTime(afterSec!.Value)} на YouTube."));
        }

        return run.Unverified(back
            ? new("I tried to skip back on YouTube, but cannot confirm the time changed.", "YouTube’da orqaga o‘tkazishga urindim, lekin vaqt o‘zgarganini tasdiqlay olmadim.", "Пытался перемотать назад на YouTube, но не могу подтвердить изменение времени.")
            : new("I tried to skip forward on YouTube, but cannot confirm the time changed.", "YouTube’da oldinga o‘tkazishga urindim, lekin vaqt o‘zgarganini tasdiqlay olmadim.", "Пытался перемотать вперёд на YouTube, но не могу подтвердить изменение времени."));
    }

    private static async Task<SkillResult> Speed(SkillRun run)
    {
        var rawRate = run.Arg("rate").Replace(',', '.').TrimEnd('x', 'X');
        var dir = run.Arg("direction");
        if (rawRate.Length == 0 && dir is not ("up" or "down"))
            return run.Fail(new("Give a playback speed from 0.25 to 2, or up/down.", "0.25 dan 2 gacha tezlikni yoki oshirish/kamaytirishni ayting.", "Укажите скорость от 0.25 до 2 или выше/ниже."));

        if (!(await run.Call("switch_window", new { title = "YouTube", look = false })).Ok)
            return run.Fail(new("YouTube is not open.", "YouTube ochiq emas.", "YouTube не открыт."));

        var failMsg = new Say("Could not change YouTube playback speed.", "YouTube tezligini o‘zgartira olmadim.", "Не удалось изменить скорость видео на YouTube.");
        var snap = await run.Call("screen_snapshot", new { limit = 200 });
        if (!snap.Ok) return run.Fail(failMsg);
        var settingsBtn = BrowserSkills.ParseSnapshot(snap.Text).FirstOrDefault(i => i.Role == "button" && SettingsBtnRx.IsMatch(i.Name));
        if (settingsBtn == null || !(await run.Call("act", new { @ref = settingsBtn.Ref, action = "click" })).Ok)
            return run.Fail(failMsg);

        string? speedMenuRef = null;
        string currentSpeedLabel = "";
        if (!await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { limit = 200 });
            if (!s.Ok) return false;
            var hit = BrowserSkills.ParseSnapshot(s.Text).FirstOrDefault(i => SpeedMenuRx.IsMatch(i.Name));
            if (hit == null) return false;
            speedMenuRef = hit.Ref;
            currentSpeedLabel = hit.Name;
            return true;
        }))
            return run.Fail(failMsg);

        var target = ResolveSpeed(rawRate, dir, currentSpeedLabel);
        if (target == null)
        {
            await run.Call("press_keys", new { keys = "esc" });
            return run.Fail(failMsg);
        }

        if (!(await run.Call("act", new { @ref = speedMenuRef!, action = "click" })).Ok)
            return run.Fail(failMsg);

        string? optionRef = null;
        if (!await run.Until(async () =>
        {
            var s = await run.Call("screen_snapshot", new { limit = 200 });
            if (!s.Ok) return false;
            var hit = BrowserSkills.ParseSnapshot(s.Text).FirstOrDefault(i => IsSpeedOption(i.Name, target));
            if (hit == null) return false;
            optionRef = hit.Ref;
            return true;
        }))
            return run.Fail(failMsg);

        if (!(await run.Call("act", new { @ref = optionRef!, action = "click" })).Ok)
            return run.Fail(failMsg);

        // Proof: read the Playback speed item back (re-opening Settings once if clicking the option closed the menu).
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var s = await run.Call("screen_snapshot", new { limit = 200 });
            if (!s.Ok) break;
            var items = BrowserSkills.ParseSnapshot(s.Text);
            var menu = items.FirstOrDefault(i => SpeedMenuRx.IsMatch(i.Name));
            if (menu != null)
            {
                await run.Call("press_keys", new { keys = "esc" });
                if (SpeedLabelMatches(menu.Name, target))
                    return run.Verified(new($"YouTube playback speed is now {target}x.", $"YouTube tezligi hozir {target}x.", $"Скорость видео на YouTube сейчас {target}x."));
                break;
            }
            if (attempt == 0 && items.FirstOrDefault(i => i.Role == "button" && SettingsBtnRx.IsMatch(i.Name)) is { } reopen)
                await run.Call("act", new { @ref = reopen.Ref, action = "click" });
        }

        return run.Unverified(new($"I tried to set YouTube playback speed to {target}x, but cannot confirm it.",
            $"YouTube tezligini {target}x qilishga urindim, lekin tasdiqlay olmadim.",
            $"Пытался установить скорость {target}x на YouTube, но не могу это подтвердить."));
    }

    private static async Task<int?> ReadVideoTimeSeconds(SkillRun run)
    {
        var snap = await run.Call("screen_snapshot", new { text = true, limit = 200 });
        if (!snap.Ok) return null;
        var m = TimePairRx.Match(snap.Text);
        if (!m.Success) return null;
        var a = int.Parse(m.Groups["m"].Value);
        var b = int.Parse(m.Groups["s"].Value);
        if (m.Groups["s2"].Success)
            return a * 3600 + b * 60 + int.Parse(m.Groups["s2"].Value);
        return a * 60 + b;
    }

    internal static string BuildSkipKeys(bool back, int seconds)
    {
        int tens = seconds / 10;
        int rem = seconds % 10;
        var keys = new List<string>();
        for (int i = 0; i < tens && keys.Count < 12; i++) keys.Add(back ? "j" : "l");
        if (rem >= 3 && keys.Count < 12) keys.Add(back ? "left" : "right");
        if (rem >= 8 && keys.Count < 12) keys.Add(back ? "left" : "right");
        if (keys.Count == 0) keys.Add(back ? "left" : "right");
        return string.Join(' ', keys);
    }

    private static string FormatTime(int sec) =>
        sec >= 3600 ? $"{sec / 3600}:{(sec % 3600) / 60:D2}:{sec % 60:D2}" : $"{sec / 60}:{sec % 60:D2}";

    internal static List<BrowserSkills.SnapItem> VideoCandidates(IReadOnlyList<BrowserSkills.SnapItem> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<BrowserSkills.SnapItem>();
        foreach (var it in items)
        {
            if (it.Role != "link") continue;
            var name = it.Name.Trim();
            if (name.Length < 4) continue;
            if (NavLinks.Contains(name)) continue;
            if (DurationOnlyRx.IsMatch(name)) continue;
            if (name.StartsWith('@') || ChannelRx.IsMatch(name)) continue;
            if (seen.Add(name)) result.Add(it);
        }
        return result;
    }

    internal static int ParseOrdinal(string raw)
    {
        var s = raw.Trim().ToLowerInvariant();
        if (int.TryParse(s, out var n)) return n;
        return s switch
        {
            "first" or "1st" or "birinchi" or "первый" or "первое" => 1,
            "second" or "2nd" or "ikkinchi" or "второй" or "второе" => 2,
            "third" or "3rd" or "uchinchi" or "третий" or "третье" => 3,
            "fourth" or "4th" or "to‘rtinchi" or "четвертый" or "четвёртый" or "четвертое" or "четвёртое" => 4,
            "fifth" or "5th" or "beshinchi" or "пятый" or "пятое" => 5,
            "sixth" or "6th" or "oltinchi" => 6,
            "seventh" or "7th" or "yettinchi" => 7,
            "eighth" or "8th" or "sakkizinchi" => 8,
            "ninth" or "9th" or "to‘qqizinchi" => 9,
            "tenth" or "10th" or "o‘ninchi" => 10,
            _ => 0
        };
    }

    internal static string? ResolveSpeed(string rawRate, string direction, string currentLabel)
    {
        if (rawRate.Length > 0)
        {
            if (Regex.IsMatch(rawRate, "^(?:normal|oddiy|обычн)", RegexOptions.IgnoreCase)) return "1";
            if (rawRate is "1.0" or "1") return "1";
            if (rawRate is "2.0" or "2") return "2";
            return SpeedSteps.Contains(rawRate) ? rawRate : null;
        }
        var cur = "1";
        var m = Regex.Match(currentLabel, @"\b(0\.25|0\.5|0\.75|1\.25|1\.5|1\.75|2)\b");
        if (m.Success) cur = m.Groups[1].Value;
        int idx = Array.IndexOf(SpeedSteps, cur);
        if (idx < 0) idx = 3;
        int next = direction == "up" ? Math.Min(SpeedSteps.Length - 1, idx + 1) : Math.Max(0, idx - 1);
        return SpeedSteps[next];
    }

    private static bool IsSpeedOption(string name, string target)
    {
        var t = name.Trim();
        if (target == "1")
            return t.Equals("Normal", StringComparison.OrdinalIgnoreCase)
                || t.Equals("Oddiy", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Обычн", StringComparison.OrdinalIgnoreCase)
                || t is "1" or "1.0" or "1x";
        return t.Equals(target, StringComparison.OrdinalIgnoreCase)
            || t.Equals(target + "x", StringComparison.OrdinalIgnoreCase);
    }

    private static bool SpeedLabelMatches(string menuLabel, string target)
    {
        if (target == "1")
            return Regex.IsMatch(menuLabel, @"\b(?:normal|oddiy|обычн\w*|1(?:\.0)?x?)\s*$", RegexOptions.IgnoreCase);
        return Regex.IsMatch(menuLabel, @"\b" + Regex.Escape(target) + @"x?\s*$", RegexOptions.IgnoreCase);
    }

    internal static bool IsResultsFor(string title, string query)
    {
        var t = BrowserSkills.StripUnread(title);
        return t.StartsWith(query + " - YouTube", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsYouTubeTitle(string title)
    {
        var t = CleanPageTitle(title);
        return t.Equals("YouTube", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" - YouTube", StringComparison.OrdinalIgnoreCase)
            || t.EndsWith(" — YouTube", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsVideoChanged(string beforeClean, string afterClean) =>
        afterClean.Length > 0
        && !afterClean.Equals("YouTube", StringComparison.OrdinalIgnoreCase)
        && !afterClean.Equals(beforeClean, StringComparison.OrdinalIgnoreCase)
        && (afterClean.EndsWith(" - YouTube", StringComparison.OrdinalIgnoreCase) || afterClean.EndsWith(" — YouTube", StringComparison.OrdinalIgnoreCase));

    private static string CleanPageTitle(string title) => BrowserSkills.StripBrowser(BrowserSkills.StripUnread(title));

    private static string StripYouTubeSuffix(string clean) =>
        Regex.Replace(clean, @"\s+[-—]\s+YouTube$", "", RegexOptions.IgnoreCase).Trim();
}
