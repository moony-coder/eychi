using System.Text;
namespace Eychi.Services;

/// <summary>
/// The fast path: very simple commands ("Chrome'ni och", "Notepad'ni yop", "открой калькулятор", "open YouTube") are done by Eychi itself,
/// with no AI request at all. That takes about a second instead of 5-15, costs nothing, and cannot go wrong in the AI's reasoning.
/// Anything even slightly complicated (a comma, "and", "then", more than three words) is NOT matched and goes to the AI as usual.
/// Pure code, no Windows calls: tested on any OS.
/// </summary>
public static class FastPath
{
    public sealed record Step(string Tool, string ArgsJson);

    /// <param name="Main">The action. If it fails with an error, nothing happened and the AI takes over.</param>
    /// <param name="Then">Optional check that the thing is really there (wait for the window). If it fails the answer says honestly that it could not be checked.</param>
    /// <param name="EarlySafe">Harmless and easy to undo (opening, scrolling, refreshing). Only these may start while the user is still speaking (see <see cref="EarlyIntent"/>). Closing, pasting and deleting never are.</param>
    public sealed record Plan(Step Main, Step? Then, string Say, string Done, string Unverified, bool EarlySafe = false);

    // alias (letters only, no apostrophes) -> (name for the Start menu, text in the window title)
    private static readonly Dictionary<string, (string app, string title)> Apps = new(StringComparer.Ordinal)
    {
        ["chrome"] = ("Chrome", "Chrome"), ["googlechrome"] = ("Chrome", "Chrome"), ["xrom"] = ("Chrome", "Chrome"), ["hrom"] = ("Chrome", "Chrome"), ["xrome"] = ("Chrome", "Chrome"),
        ["brauzer"] = ("Chrome", "Chrome"), ["browser"] = ("Chrome", "Chrome"), ["brauser"] = ("Chrome", "Chrome"),
        ["edge"] = ("Edge", "Edge"), ["microsoftedge"] = ("Edge", "Edge"), ["firefox"] = ("Firefox", "Firefox"),
        ["word"] = ("Word", "Word"), ["vord"] = ("Word", "Word"), ["excel"] = ("Excel", "Excel"), ["eksel"] = ("Excel", "Excel"),
        ["powerpoint"] = ("PowerPoint", "PowerPoint"), ["pauerpoint"] = ("PowerPoint", "PowerPoint"), ["paverpoint"] = ("PowerPoint", "PowerPoint"),
        ["notepad"] = ("Notepad", "Notepad"), ["bloknot"] = ("Notepad", "Notepad"),
        ["calculator"] = ("Calculator", "Calculator"), ["kalkulyator"] = ("Calculator", "Calculator"), ["calkulator"] = ("Calculator", "Calculator"), ["hisoblagich"] = ("Calculator", "Calculator"),
        ["telegram"] = ("Telegram", "Telegram"), ["spotify"] = ("Spotify", "Spotify"), ["zoom"] = ("Zoom", "Zoom"), ["teams"] = ("Teams", "Teams"),
        ["paint"] = ("Paint", "Paint"), ["settings"] = ("Settings", "Settings"), ["sozlamalar"] = ("Settings", "Settings"),
        // Stage 33: what a teacher or manager opens every day
        ["outlook"] = ("Outlook", "Outlook"), ["onenote"] = ("OneNote", "OneNote"), ["whatsapp"] = ("WhatsApp", "WhatsApp"), ["skype"] = ("Skype", "Skype"),
        ["taskmanager"] = ("Task Manager", "Task Manager"), ["dispetcher"] = ("Task Manager", "Task Manager"), ["vazifalardispetcheri"] = ("Task Manager", "Task Manager"),
        ["kamera"] = ("Camera", "Camera"), ["camera"] = ("Camera", "Camera"), ["kalendar"] = ("Calendar", "Calendar"), ["calendar"] = ("Calendar", "Calendar"), ["kalendr"] = ("Calendar", "Calendar"),
        ["rasmlar"] = ("Photos", "Photos"), ["photos"] = ("Photos", "Photos"), ["foto"] = ("Photos", "Photos"), ["fotolar"] = ("Photos", "Photos"),
        ["snippingtool"] = ("Snipping Tool", "Snipping Tool"), ["qaychi"] = ("Snipping Tool", "Snipping Tool"), ["skrinshot"] = ("Snipping Tool", "Snipping Tool"), ["screenshot"] = ("Snipping Tool", "Snipping Tool"),
        ["controlpanel"] = ("Control Panel", "Control Panel"), ["boshqaruvpaneli"] = ("Control Panel", "Control Panel"), ["wordpad"] = ("WordPad", "WordPad"),
    };

    // Things opened with open_item, not through the Start menu: the file manager and the user's own folders (the path is read when the command runs).
    private static readonly Dictionary<string, (Func<string> target, string label)> Places = new(StringComparer.Ordinal)
    {
        ["explorer"] = (() => "explorer", "Fayllar"), ["provodnik"] = (() => "explorer", "Fayllar"), ["fayllar"] = (() => "explorer", "Fayllar"), ["conductor"] = (() => "explorer", "Fayllar"),
        ["yuklamalar"] = (() => Paths.Downloads, "Yuklamalar"), ["downloads"] = (() => Paths.Downloads, "Yuklamalar"), ["zagruzki"] = (() => Paths.Downloads, "Yuklamalar"), ["yuklab"] = (() => Paths.Downloads, "Yuklamalar"),
        ["hujjatlar"] = (() => Paths.Documents, "Hujjatlar"), ["documents"] = (() => Paths.Documents, "Hujjatlar"), ["dokumenti"] = (() => Paths.Documents, "Hujjatlar"),
        ["ishstoli"] = (() => Paths.Desktop, "Ish stoli"), ["desktop"] = (() => Paths.Desktop, "Ish stoli"), ["rabochiystol"] = (() => Paths.Desktop, "Ish stoli"),
        ["eychipapkasi"] = (() => Paths.Output, "Eychi fayllari"), ["fayllarim"] = (() => Paths.Output, "Eychi fayllari"),
    };

    // Keys for the most common spoken edits. Key = the words as the fast path sees them (Latin, no apostrophes, fillers removed).
    private sealed record KeyCmd(string Keys, string Say, string Done, bool Early);
    private static readonly Dictionary<string, KeyCmd> KeyCmds = BuildKeys();
    private static Dictionary<string, KeyCmd> BuildKeys()
    {
        var d = new Dictionary<string, KeyCmd>(StringComparer.Ordinal);
        void A(string keys, string say, string done, bool early, params string[] words) { var k = new KeyCmd(keys, say, done, early); foreach (var w in words) d[w] = k; }
        A("f5", "Sahifa yangilanmoqda", "Sahifa yangilandi.", true, "yangila", "yangilash", "yangilab", "sahifa yangila", "sahifa yangilash", "obnovi", "obnovit", "refresh", "reload");
        A("alt+left", "Orqaga qaytilmoqda", "Orqaga qaytdim.", true, "orqaga", "ortga", "orqaga qayt", "ortga qayt", "orqaga qaytish", "back", "go back", "nazad");
        A("alt+right", "Oldinga o‘tilmoqda", "Oldinga o‘tdim.", true, "oldinga", "oldinga yur", "oldinga otish", "forward", "vpered");
        A("pagedown", "Pastga suriladi", "Pastga surdim.", true, "pastga", "pastga sur", "pastga tush", "pastga tushir", "pastga yur", "pastga aylantir", "pastroq", "scroll down", "vniz");
        A("pageup", "Tepaga suriladi", "Tepaga surdim.", true, "tepaga", "yuqoriga", "tepaga sur", "yuqoriga sur", "tepaga chiq", "yuqoriga aylantir", "scroll up", "vverx");
        A("ctrl+s", "Saqlanmoqda", "Saqlash tugmasi bosildi.", false, "saqla", "saqlash", "saqlab qoy", "save", "soxrani");
        A("ctrl+c", "Nusxa olinmoqda", "Nusxa olindi.", false, "nusxa ol", "nusxala", "nusxalash", "nusxa olish", "kopiya ol", "copy", "skopiruy");
        A("ctrl+v", "Joylashtirilmoqda", "Joylashtirildi.", false, "joylashtir", "joylashtirish", "qistir", "paste", "vstav", "vstavi");
        A("ctrl+a", "Hammasi tanlanmoqda", "Hammasi tanlandi.", false, "hammasini tanla", "hammasi tanla", "barchasini tanla", "barchasi tanla", "hammasini belgila", "select all", "vibrat vse", "viberi vse");
        A("ctrl+z", "Bekor qilinmoqda", "Oxirgi amal ortga qaytarildi.", false, "ortga qaytar", "orqaga qaytar", "undo");
        A("ctrl+y", "Qayta bajarilmoqda", "Oxirgi bekor qilingan amal qaytarildi.", false, "qayta bajar", "oldinga qaytar", "redo");
        A("ctrl+shift+t", "Yopilgan varaq ochilmoqda", "Yopilgan varaq qayta ochildi.", false, "yopilgan tabni och", "yopilgan varaqni och", "yopilgan tab och", "reopen tab", "reopen closed tab");
        A("ctrl+t", "Yangi varaq ochilmoqda", "Yangi varaq ochildi.", true, "yangi tab", "yangi varaq", "yangi tab och", "yangi varaq och", "yangi vkladka", "new tab", "novaya vkladka");
        A("ctrl+n", "Yangisi ochilmoqda", "Yangi oyna yoki hujjat ochildi.", false, "yangi oyna", "yangi oyna och", "yangi hujjat", "yangi hujjat och", "yangi fayl", "new window", "new document", "novoe okno");
        A("ctrl+w", "Varaq yopilmoqda", "Varaq yopildi.", false, "tab yop", "varaq yop", "close tab", "zakroy vkladku");
        A("ctrl+p", "Chop etish oynasi ochilmoqda", "Chop etish oynasi ochildi.", false, "chop et", "chop etish", "print", "pechat");
        A("ctrl+f", "Qidiruv ochilmoqda", "Qidiruv maydoni ochildi.", true, "sahifada qidir", "find", "sahifada topish");
        A("f11", "To‘liq ekran", "To‘liq ekran almashtirildi.", true, "toliq ekran", "fullscreen", "full screen", "na ves ekran");
        A("esc", "Esc bosilmoqda", "Esc bosildi.", false, "escape", "esc");
        A("enter", "Enter bosilmoqda", "Enter bosildi.", false, "enter", "enter bos");
        A("ctrl+tab", "Keyingi varaq", "Keyingi varaqqa o‘tdim.", true, "keyingi tab", "keyingi varaq", "next tab");
        A("ctrl+shift+tab", "Oldingi varaq", "Oldingi varaqqa o‘tdim.", true, "oldingi tab", "oldingi varaq", "previous tab", "prev tab");
        A("ctrl+b", "Qalin qilinmoqda", "Qalin (bold) bosildi.", false, "qalin", "bold", "jirniy");
        A("ctrl+i", "Kursiv qilinmoqda", "Kursiv bosildi.", false, "kursiv", "italic");
        A("ctrl+u", "Tagiga chizilmoqda", "Tagiga chizish bosildi.", false, "tagiga chiz", "tagiga chiziq", "underline");
        A("volumeup", "Ovoz balandlatilmoqda", "Ovoz balandladi.", false, "ovozni kotar", "ovoz kotar", "ovozni balandlat", "ovozni balandlantir", "ovozni oshir", "balandroq", "volume up", "gromche");
        A("volumedown", "Ovoz pasaytirilmoqda", "Ovoz pasaydi.", false, "ovozni pasaytir", "ovoz pasaytir", "ovozni kamaytir", "pastroq ovoz", "volume down", "tishe");
        A("playpause", "Ijro / pauza", "Ijro tugmasi bosildi.", false, "pauza", "pauza qil", "pause", "pause video", "davom ettir", "play", "ijro et", "toxtat", "toxtating", "videoni toxtat", "video toxtat", "videoni toxtatish", "musiqani toxtat", "musiqa videoni toxtat", "videoni pauza qil", "videoni qoy", "videoni qaytib qoy", "videoni davom ettir", "stop video");
        A("nexttrack", "Keyingisi", "Keyingisiga o‘tdim.", false, "keyingi qoshiq", "keyingi trek", "next song");
        A("alt+tab", "Oyna almashtirilmoqda", "Oynani almashtirdim.", false, "oynani almashtir", "keyingi oyna", "switch window");
        A("ctrl+e", "Markazga tekislanmoqda", "Markazga tekislash bosildi.", false, "markazga", "markazga tekisla", "center");
        return d;
    }

    /// <summary>How many different spoken commands the fast path understands (apps + places + sites + key commands). For the status screen and tests.</summary>
    public static int CommandCount => Apps.Values.Select(a => a.app).Distinct().Count() + Places.Values.Select(p => p.label).Distinct().Count() + Sites.Values.Distinct().Count() + KeyCmds.Values.Select(k => k.Keys).Distinct().Count();

    private static readonly Dictionary<string, string> Sites = new(StringComparer.Ordinal)
    {
        ["youtube"] = "https://www.youtube.com", ["yutub"] = "https://www.youtube.com", ["yutib"] = "https://www.youtube.com", ["yetib"] = "https://www.youtube.com", ["google"] = "https://www.google.com", ["gugl"] = "https://www.google.com",
        ["gmail"] = "https://mail.google.com", ["chatgpt"] = "https://chatgpt.com", ["gemini"] = "https://gemini.google.com", ["wikipedia"] = "https://www.wikipedia.org",
        // Stage 33
        ["classroom"] = "https://classroom.google.com", ["klassrum"] = "https://classroom.google.com",
        ["docs"] = "https://docs.google.com/document/", ["googledocs"] = "https://docs.google.com/document/", ["gdocs"] = "https://docs.google.com/document/",
        ["sheets"] = "https://docs.google.com/spreadsheets/", ["googlesheets"] = "https://docs.google.com/spreadsheets/",
        ["slides"] = "https://docs.google.com/presentation/", ["googleslides"] = "https://docs.google.com/presentation/",
        ["drive"] = "https://drive.google.com", ["googledrive"] = "https://drive.google.com", ["meet"] = "https://meet.google.com", ["googlemeet"] = "https://meet.google.com",
        ["translate"] = "https://translate.google.com", ["tarjimon"] = "https://translate.google.com", ["perevodchik"] = "https://translate.google.com",
        ["maps"] = "https://maps.google.com", ["xarita"] = "https://maps.google.com", ["karta"] = "https://maps.google.com",
        ["telegramweb"] = "https://web.telegram.org", ["claude"] = "https://claude.ai", ["deepseek"] = "https://chat.deepseek.com",
        ["instagram"] = "https://www.instagram.com", ["facebook"] = "https://www.facebook.com", ["yandex"] = "https://yandex.uz", ["olx"] = "https://www.olx.uz",
        // Uzbek school and government sites. Check each address once before shipping (they are written from memory).
        ["kundalik"] = "https://kundalik.com", ["emaktab"] = "https://e-maktab.uz", ["lex"] = "https://lex.uz", ["lexuz"] = "https://lex.uz", ["mygov"] = "https://my.gov.uz", ["mygovuz"] = "https://my.gov.uz",
    };

    private static readonly HashSet<string> OpenVerbs = new(StringComparer.Ordinal) { "och", "noch", "ochib", "oching", "ochgin", "ochginda", "ochinda", "ochish", "tushir", "tushiring", "open", "launch", "start", "run", "zapusti", "otkroy", "otkrit" };
    private static readonly HashSet<string> CloseVerbs = new(StringComparer.Ordinal) { "yop", "yoping", "yopib", "close", "zakroy", "zakrit" };
    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal) { "iltimos", "please", "pls", "menga", "mening", "tezroq", "hozir", "bir", "dasturini", "dastur", "ilovasi", "ilova", "app", "the", "my", "sayti", "sayt", "ber", "qil", "menyu", "ishga", "papka", "papkasi", "papkasini", "folder", "veb" };
    private static readonly string[] MultiStepMarks = [",", ";", " va ", " keyin ", " then ", " and ", " so‘ng ", " songra ", " lekin ", " hamda ", " потом ", " затем ", " и "];

    /// <summary>One simple command, or up to three joined by "va" / "keyin" when EVERY part is simple. Else null (the AI handles it).</summary>
    public static IReadOnlyList<Plan>? TryMatchAll(string request)
    {
        if (TryMatch(request) is { } one) return [one];
        var parts = request.Split([" va ", " keyin "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3) return null;
        var plans = parts.Select(TryMatch).ToList();
        return plans.All(p => p != null) ? plans.Select(p => p!).ToList() : null;
    }

    /// <summary>The command as a plan, or null when it is not a simple open/close (then the AI handles it).</summary>
    public static Plan? TryMatch(string request)
    {
        if (string.IsNullOrWhiteSpace(request) || request.Length > 60) return null;
        var raw = " " + request.ToLowerInvariant().Replace('’', '‘').Replace('ʻ', '‘') + " ";
        if (MultiStepMarks.Any(raw.Contains)) return null;

        if (Game(raw) is { } game) return game;
        if (Search(request) is { } search) return search;
        if (Volume(raw) is { } volume) return volume;
        if (Brightness(raw) is { } brightness) return brightness;
        if (SystemCmd(raw) is { } sysCmd) return sysCmd;

        var tokens = Words(Translit(raw));
        if (tokens.Count == 0) return null;
        tokens.RemoveAll(t => Fillers.Contains(t));
        if (tokens.Count is 0 or > 4) return null;
        if (LookupKey(tokens) is { } kc)
            return new Plan(new Step("press_keys", Json("keys", kc.Keys)), null, kc.Say, kc.Done, kc.Done, kc.Early);
        if (tokens.Count < 2) return null;

        bool open = OpenVerbs.Contains(tokens[^1]) || OpenVerbs.Contains(tokens[0]);
        bool close = CloseVerbs.Contains(tokens[^1]) || CloseVerbs.Contains(tokens[0]);
        if (open == close) return null; // neither verb, or both: not ours
        var verbs = open ? OpenVerbs : CloseVerbs;
        var rest = tokens.Where(t => !verbs.Contains(t)).ToList();
        bool siteTabOnly = false;
        if (close && rest.Count is 2 or 3 && rest[^1] is "tab" or "tabni" or "tabini" or "teb" or "tebni" or "tebini" or "vkladka" or "vkladkasini")
        {
            rest.RemoveAt(rest.Count - 1);
            siteTabOnly = true; // never let "chrome tabini yop" close the entire Chrome app window
        }
        if (rest.Count == 0 || rest.Count > 2) return null;
        // Uzbek accusative "-ni" ("chrome'ni", "chromeni", "chrome ni")
        if (rest.Count == 2 && rest[1] == "ni") rest.RemoveAt(1);
        if (rest.Count == 2) rest = [rest[0] + rest[1]]; // "google chrome", "power point"
        var name = rest[0];
        if (name.Length > 4 && name.EndsWith("ni", StringComparison.Ordinal) && !Apps.ContainsKey(name) && !Sites.ContainsKey(name) && !Places.ContainsKey(name)) name = name[..^2];
        if (open && name.Length > 5 && name.EndsWith("dan", StringComparison.Ordinal) && !Apps.ContainsKey(name) && !Sites.ContainsKey(name) && !Places.ContainsKey(name)) name = name[..^3];

        if (open && Places.TryGetValue(name, out var place))
            return new Plan(new Step("open_item", Json("target", place.target())), null, "Ochilmoqda: " + place.label, $"«{place.label}» ochildi.", $"«{place.label}» ochishga buyruq berildi.", true);
        // the recogniser often gets one letter wrong in a long app name; only for opening, never for closing
        if (open && name.Length >= 7 && !Apps.ContainsKey(name) && !Sites.ContainsKey(name))
            name = Apps.Keys.FirstOrDefault(k => k.Length >= 7 && OneLetterApart(k, name)) ?? name;
        if (Apps.TryGetValue(name, out var app) && !siteTabOnly)
        {
            if (open)
                return new Plan(new Step("launch_app", Json("name", app.app)), new Step("wait_for_window", $"{{\"title\":{Q(app.title)},\"seconds\":8,\"look\":false}}"),
                    "Ochilmoqda: " + app.app, $"«{app.app}» ochildi.", $"«{app.app}» ochishga buyruq berildi, lekin oyna paydo bo‘lganini tekshira olmadim.", true);
            return new Plan(new Step("close_app", Json("title", app.title)), null, "Yopilmoqda: " + app.app, $"«{app.app}» yopildi.", $"«{app.app}» yopishga buyruq berildi.");
        }
        if (Sites.TryGetValue(name, out var url))
        {
            var title = SiteTitle(name);
            if (open)
                return new Plan(new Step("open_item", Json("target", url)), null, "Ochilmoqda: " + title, $"{title} ochildi.", $"{title} ochishga buyruq berildi.", true);
            return new Plan(new Step("close_tab", Json("title", title)), null, "Yopilmoqda: " + title, $"{title} yopildi.", $"{title} yopishga buyruq berildi.");
        }
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex GameRx = new(
        @"^(?:google(?:‘?ning)? )?(?<g>2048|dino|dini|deno|type ?racer|type ?reyser|monkey ?type|mankey ?type)(?: (?:o‘yin|uyin)\w*| game)?(?:ni|ga)? (?:och|ochgin|noch|kir|open)(?: google ?da)?$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static Plan? Game(string raw)
    {
        var m = GameRx.Match(raw.Replace('ʼ', '‘').Replace('\'', '‘').Trim(' ', '.', '!'));
        if (!m.Success) return null;
        var (title, url) = m.Groups["g"].Value[0] switch
        {
            '2' => ("2048", "https://play2048.co/"),
            'd' => ("Dino", "https://chromedino.com/"),
            't' => ("TypeRacer", "https://play.typeracer.com/"),
            _ => ("Monkeytype", "https://monkeytype.com/"),
        };
        return new Plan(new Step("open_item", Json("target", url)), null, "Ochilmoqda: " + title, $"{title} ochildi.", $"{title} ochishga buyruq berildi.", true);
    }

    private static string SiteTitle(string key) => key switch
    {
        "youtube" or "yutub" or "yutib" or "yetib" => "YouTube",
        "google" or "gugl" => "Google",
        "chatgpt" => "ChatGPT",
        "deepseek" => "DeepSeek",
        "classroom" or "klassrum" => "Classroom",
        "docs" or "googledocs" or "gdocs" => "Docs",
        "sheets" or "googlesheets" => "Sheets",
        "slides" or "googleslides" => "Slides",
        "drive" or "googledrive" => "Drive",
        "meet" or "googlemeet" => "Meet",
        "translate" or "tarjimon" or "perevodchik" => "Translate",
        "maps" or "xarita" or "karta" => "Maps",
        "telegramweb" => "Telegram",
        "emaktab" => "eMaktab",
        "lex" or "lexuz" => "Lex",
        "mygov" or "mygovuz" => "my.gov.uz",
        _ => Cap(key)
    };

    private static bool OneLetterApart(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        int restA = a.Length >= b.Length ? i + 1 : i, restB = b.Length >= a.Length ? i + 1 : i;
        return a[Math.Min(restA, a.Length)..] == b[Math.Min(restB, b.Length)..];
    }

    private static Plan? Search(string request)
    {
        var t = request.Trim().TrimEnd('.', '!', '?');
        const System.Text.RegularExpressions.RegexOptions O = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(?<site>youtube|yutub|google|gugl)\s*['’‘ʻ]?\s*da(?:n)?\s+(?<q>.+?)\s+(?:qidir|qidirib ber|izla|izlab ber)$", O);
        if (!m.Success) m = System.Text.RegularExpressions.Regex.Match(t, @"^search (?<site>youtube|google) for (?<q>.+)$", O);
        if (!m.Success) return null;
        bool video = m.Groups["site"].Value.StartsWith("y", StringComparison.OrdinalIgnoreCase);
        var q = m.Groups["q"].Value;
        var url = (video ? "https://www.youtube.com/results?search_query=" : "https://www.google.com/search?q=") + Uri.EscapeDataString(q);
        return new Plan(new Step("open_item", Json("target", url)), null, "Qidirilmoqda: " + q, $"«{q}» qidiruvi ochildi.", "Qidiruvni ochishga buyruq berildi.");
    }

    /// <summary>Exact or relative volume control (never uses the toggle mute key, always goes through set_volume so the live HUD meter shows).</summary>
    private static Plan? Volume(string raw)
    {
        var t = string.Join(' ', Translit(raw).Replace("‘", "").Replace("'", "").Split(new[] { ' ', '.', '!', '?', '%', ',' }, StringSplitOptions.RemoveEmptyEntries));
        if (t is "ovozni ochir" or "ovozini ochir" or "ovoz ochir" or "ovozsiz" or "mute")
            return new Plan(new Step("set_volume", """{"mute":true}"""), null, "Ovoz o‘chirilmoqda", "Ovoz o‘chirildi.", "Ovoz o‘chirildi.");
        if (t is "ovozni yoq" or "ovozini yoq" or "ovoz yoq" or "unmute")
            return new Plan(new Step("set_volume", """{"mute":false}"""), null, "Ovoz yoqilmoqda", "Ovoz yoqildi.", "Ovoz yoqildi.");
        if (t is "ovozni pasaytir nol foizga" or "ovozni nol foizga" or "ovozni nolga tushir" or "ovozni nolga" or "ovozini nolga" or "ovozini nol foizga")
            return new Plan(new Step("set_volume", """{"level":0}"""), null, "Ovoz 0% ga tushirilmoqda", "Ovoz 0% ga tushirildi.", "Ovoz 0% ga tushirildi.");
        if (t is "ovozni kotar" or "ovozini kotar" or "ovoz kotar" or "ovozni kotarib ber" or "ovozni balandlat" or "ovozini balandlat" or "ovoz balandlat" or "ovozni balandlantir" or "ovozini balandlantir" or "ovozni balandlatir" or "ovozini balandlatir" or "ovozni balandlattir" or "ovozini balandlattir" or "ovoz balandlattir" or "ovozni kottaroq" or "ovozni oshir" or "ovozini oshir" or "balandroq" or "volume up" or "louder" or "gromche")
            return new Plan(new Step("set_volume", """{"delta":15}"""), null, "Ovoz balandlatilmoqda", "Ovoz balandlatildi.", "Ovoz balandlatildi.");
        if (t is "ovozni pasaytir" or "ovozini pasaytir" or "ovoz pasaytir" or "ovozni kamaytir" or "ovozini kamaytir" or "pastroq ovoz" or "volume down" or "quieter" or "tishe")
            return new Plan(new Step("set_volume", """{"delta":-15}"""), null, "Ovoz pasaytirilmoqda", "Ovoz pasaytirildi.", "Ovoz pasaytirildi.");
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(?:ovozni|ovozini|ovozning|ovoz|volume|set volume(?: to)?|gromkost)\s+(\d{1,3})(?:\s*(?:foiz|foizga|ga|percent))?(?:\s+(?:qil|qilib|qilib ber|qoy|tushir|kotar|balandlat|balandlantir|chiqar|set))?$");
        if (m.Success && int.Parse(m.Groups[1].Value) <= 100)
        {
            int lvl = int.Parse(m.Groups[1].Value);
            return new Plan(new Step("set_volume", "{\"level\":" + lvl + "}"), null, $"Ovoz {lvl}% ga sozlanmoqda", $"Ovoz {lvl}% ga qo‘yildi.", $"Ovoz {lvl}% ga qo‘yildi.");
        }
        return null;
    }

    /// <summary>Instant hardware screen brightness control (no Settings window).</summary>
    private static Plan? Brightness(string raw)
    {
        var t = string.Join(' ', Translit(raw).Replace("‘", "").Replace("'", "").Split(new[] { ' ', '.', '!', '?', '%', ',' }, StringSplitOptions.RemoveEmptyEntries));
        if (t is "yoruglikni pasaytir" or "yorugligingni pasaytir" or "yorugligining pasaytir" or "ekran yorugligini pasaytir" or "yoruglikni kamaytir" or "yoruglikni tushir" or "qorongiroq qil" or "qorongiroq" or "xiraroq qil" or "ekranni pasaytir" or "brightness down" or "dim screen" or "dimmer" or "yarkost menshe" or "yarkost vniz" or "poniz yarkost")
            return new Plan(new Step("set_brightness", """{"delta":-20}"""), null, "Yorug‘lik pasaytirilmoqda", "Ekran yorug‘ligi pasaytirildi.", "Ekran yorug‘ligi pasaytirildi.");
        if (t is "yoruglikni kotar" or "yorugligingni kotar" or "ekran yorugligini kotar" or "yoruglikni oshir" or "yoruglikni balandlat" or "yoruglikni balandlantir" or "yorugroq qil" or "yorugroq" or "brightness up" or "brighter" or "yarkost bolshe" or "yarkost vverx" or "povis yarkost")
            return new Plan(new Step("set_brightness", """{"delta":20}"""), null, "Yorug‘lik oshirilmoqda", "Ekran yorug‘ligi oshirildi.", "Ekran yorug‘ligi oshirildi.");
        if (t is "yoruglik necha foiz" or "yoruglik qancha" or "ekran yorugligi qancha" or "brightness" or "current brightness")
            return new Plan(new Step("set_brightness", "{}"), null, "Yorug‘lik tekshirilmoqda", "Ekran yorug‘ligi tekshirildi.", "Ekran yorug‘ligi tekshirildi.");
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(?:ekran\s+)?(?:yoruglikni|yorugligini|yorugligingni|yorugligining|yoruglik|brightness|set brightness(?: to)?|yarkost)\s+(\d{1,3})(?:\s*(?:foiz|foizga|ga|percent))?(?:\s+(?:qil|qilib|qilib ber|qoy|tushir|kotar|oshir|set))?$");
        if (m.Success && int.Parse(m.Groups[1].Value) <= 100)
        {
            int lvl = int.Parse(m.Groups[1].Value);
            return new Plan(new Step("set_brightness", "{\"level\":" + lvl + "}"), null, $"Yorug‘lik {lvl}% ga sozlanmoqda", $"Ekran yorug‘ligi {lvl}% ga qo‘yildi.", $"Ekran yorug‘ligi {lvl}% ga qo‘yildi.");
        }
        return null;
    }

    /// <summary>Instant native Windows system commands without opening Settings or calling AI.</summary>
    private static Plan? SystemCmd(string raw)
    {
        var t = string.Join(' ', Translit(raw).Replace("‘", "").Replace("'", "").Split(new[] { ' ', '.', '!', '?', ',', '-' }, StringSplitOptions.RemoveEmptyEntries));
        (string action, string say, string done)? hit = t switch
        {
            "qorongi rejim" or "tungi mavzu" or "dark mode" or "dark theme" or "temnaya tema" => ("dark_mode", "Qorong‘i rejim yoqilmoqda", "Qorong‘i rejim yoqildi."),
            "yorug rejim" or "kunduzgi mavzu" or "light mode" or "light theme" or "svetlaya tema" => ("light_mode", "Yorug‘ rejim yoqilmoqda", "Yorug‘ rejim yoqildi."),
            "batareya" or "zaryad" or "batareya necha foiz" or "zaryad qancha" or "battery" or "battery status" or "zaryad batarei" => ("battery", "Batareya tekshirilmoqda", "Batareya holati ko‘rsatildi."),
            "ish stolini korsat" or "ish stoliga ot" or "hamma oynani yashir" or "show desktop" or "desktop" => ("show_desktop", "Ish stoli ko‘rsatilmoqda", "Ish stoli ko‘rsatildi."),
            "oynani kattalashtir" or "kattalashtir" or "katta qil" or "oynani katta qil" or "maximize" or "maximize window" => ("maximize_window", "Oyna kattalashtirilmoqda", "Oyna kattalashtirildi."),
            "yashir" or "minimize" or "minimize window" => ("minimize_window", "Oyna kichraytirilmoqda", "Oyna kichraytirildi."),
            "oynani kichraytir" or "kichikroq qil" or "oynani kichikroq qil" or "oynani maydaroq qil" or "oynani maydaroq qilgin" or "oynani maydaroq qilgin da" => ("smaller_window", "Oyna kichraytirilmoqda", "Oyna kichikroq qilindi."),
            "ekranni qulfla" or "qulfla" or "lock screen" or "lock computer" or "lock" => ("lock", "Ekran qulflanmoqda", "Ekran qulflandi."),
            "ekranni ochir" or "turn off screen" or "screen off" => ("screen_off", "Ekran o‘chirilmoqda", "Ekran o‘chirildi."),
            "tungi rejim" or "night light" or "nochnoy svet" => ("night_light_settings", "Tungi rejim sozlamalari ochilmoqda", "Tungi rejim sozlamalari ochildi."),
            "wifi" or "wi fi" or "vayfay" or "wifi sozlamalari" => ("wifi_settings", "Wi-Fi sozlamalari ochilmoqda", "Wi-Fi sozlamalari ochildi."),
            "bluetooth" or "blutuz" or "bluetooth sozlamalari" => ("bluetooth_settings", "Bluetooth sozlamalari ochilmoqda", "Bluetooth sozlamalari ochildi."),
            _ => null
        };
        if (hit is not { } h) return null;
        return new Plan(new Step("system_control", Json("action", h.action)), null, h.say, h.done, h.done, h.action is not ("lock" or "screen_off"));
    }

    /// <summary>Context-aware follow-up: bare "100% qil", "0% qil", "3% qil", "100% qilin" right after a volume or brightness command.</summary>
    public static Plan? TryFollowUp(string request, string? lastHardwareTool)
    {
        if (lastHardwareTool is not ("set_volume" or "set_brightness") || string.IsNullOrWhiteSpace(request) || request.Length > 32)
            return null;
        var t = string.Join(' ', Translit(" " + request.ToLowerInvariant().Replace('’', '‘').Replace('ʻ', '‘') + " ")
            .Replace("‘", "").Replace("'", "").Split(new[] { ' ', '.', '!', '?', '%', ',' }, StringSplitOptions.RemoveEmptyEntries)).Replace("qilish", "qil");
        int? lvl = t switch
        {
            "nol" or "nol foiz" or "nolga" or "nol qil" or "nol foiz qil" or "nolga qoy" or "nolga tushir" => 0,
            "yuz" or "yuz foiz" or "yuzga" or "yuz qil" or "yuz foiz qil" or "yuzga qoy" or "maksimum" or "toliq qil" => 100,
            _ => null
        };
        if (lvl == null)
        {
            var m = System.Text.RegularExpressions.Regex.Match(t, @"^(\d{1,3})(?:\s*(?:foiz|foizga|ga|percent))?(?:\s+(?:qil|qilib|qilin|qiling|qilib ber|qoy|tushir|kotar|oshir|set))?$");
            if (m.Success && int.Parse(m.Groups[1].Value) <= 100) lvl = int.Parse(m.Groups[1].Value);
        }
        if (lvl is not { } v) return null;
        bool isVol = lastHardwareTool == "set_volume";
        return new Plan(new Step(lastHardwareTool, "{\"level\":" + v + "}"), null,
            isVol ? $"Ovoz {v}% ga sozlanmoqda" : $"Yorug‘lik {v}% ga sozlanmoqda",
            isVol ? $"Ovoz {v}% ga qo‘yildi." : $"Ekran yorug‘ligi {v}% ga qo‘yildi.",
            isVol ? $"Ovoz {v}% ga qo‘yildi." : $"Ekran yorug‘ligi {v}% ga qo‘yildi.");
    }

    private static KeyCmd? LookupKey(List<string> tokens)
    {
        if (KeyCmds.TryGetValue(string.Join(' ', tokens), out var k)) return k;
        var bare = tokens.Select(t => t.Length > 4 && t.EndsWith("ni", StringComparison.Ordinal) ? t[..^2] : t).ToList();
        if (KeyCmds.TryGetValue(string.Join(' ', bare), out k)) return k;
        // "sahifa" before the verb is only a pointer ("sahifani yangila"): drop it once
        if (bare.Count > 1 && bare[0] == "sahifa" && KeyCmds.TryGetValue(string.Join(' ', bare.Skip(1)), out k)) return k;
        return null;
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Q(string s) => System.Text.Json.JsonSerializer.Serialize(s);
    private static string Json(string key, string value) => "{" + Q(key) + ":" + Q(value) + "}";

    /// <summary>Lower-case letters and digits only (apostrophes and marks dropped), split into words.</summary>
    private static List<string> Words(string s)
    {
        var list = new List<string>(); var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (ch is '‘' or '\'' or '`' or '´') continue; // chrome'ni -> chromeni
            else if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    /// <summary>Cyrillic to a plain Latin spelling, so "открой хром" and "otkroy xrom" meet the same words. Latin text passes through.</summary>
    internal static string Translit(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var ch in s)
        {
            sb.Append(ch switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'д' => "d", 'е' or 'ё' or 'э' => "e", 'ж' => "j", 'з' => "z", 'и' or 'ы' => "i", 'й' => "y",
                'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "x",
                'ц' => "ts", 'ч' => "ch", 'ш' or 'щ' => "sh", 'ъ' or 'ь' => "", 'ю' => "yu", 'я' => "ya", 'ў' => "o", 'қ' => "q", 'ғ' => "g", 'ҳ' => "h",
                'ç' => "ch", 'ş' => "sh", 'ğ' => "g", 'ö' => "o", 'ü' => "u", 'ı' => "i", _ => ch.ToString()
            });
        }
        return sb.ToString();
    }
}
