namespace Eychi.Services;

/// <summary>The plain rules behind "act": which of several same-named controls is meant, whether text may be set directly, and whether the expected result happened.</summary>
public static class ActionChecks
{
    /// <summary>The text to type. Spaces are real text (the search skills type one to find the box); only nothing is refused.</summary>
    public static string TextToType(System.Text.Json.JsonElement a)
    {
        var text = a.Str("text", false, 5000);
        return text.Length > 0 ? text : throw new ToolException("'text' is empty.");
    }

    public static readonly string[] SearchBoxNames = ["Search", "Найти", "Поиск", "Qidirish"];

    /// <summary>Keys that may be repeated without asking the AI each time: movement only, nothing that sends, closes or deletes.</summary>
    public static string[] GameKeys(string keys)
    {
        var list = keys.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (list.Length is < 1 or > 12 || list.Any(k => k is not ("up" or "down" or "left" or "right" or "space" or "w" or "a" or "s" or "d")))
            throw new ToolException("'keys' must be 1-12 of: up down left right space w a s d.");
        return list;
    }

    public static bool WantsScreenshot(string? request) =>
        request != null && System.Text.RegularExpressions.Regex.IsMatch(request, "screen ?shot|s[ck]rin ?shot|скрин|snip|ekran(ni)? ras", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool IsBrowserTitle(string title) =>
        System.Text.RegularExpressions.Regex.IsMatch(title, @"(Google Chrome|Microsoft\W*Edge|Mozilla Firefox|Brave|Opera|Yandex( Browser)?)\s*$");

    /// <summary>The command points at something ("bu", "ana", "this").</summary>
    public static bool PointsAtSomething(string request) =>
        System.Text.RegularExpressions.Regex.IsMatch(request, @"\b(bu|buni|bunga|shu|shuni|shunga|ana|mana|this|here|that one|вот|это|этот|сюда|тут)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Disabled twins are ignored. More than one left = the caller must not guess.</summary>
    public static List<T> Usable<T>(IReadOnlyList<T> matches, Func<T, bool> enabled)
    {
        var on = matches.Where(enabled).ToList();
        return on.Count > 0 ? on : matches.ToList();
    }

    /// <summary>Ctrl+Enter (or Win+Enter) sends the message in mail programs and many chats.</summary>
    public static bool IsSendChord(string combo)
    {
        var parts = combo.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p is "enter" or "return") && parts.Any(p => p is "ctrl" or "control" or "win" or "meta");
    }

    public static bool IsCloseChord(string combo)
    {
        var parts = combo.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Contains("alt") && parts.Contains("f4");
    }

    private static readonly string[] ChatPrograms = ["telegram", "whatsapp", "whatsapp.root", "discord", "slack", "teams", "ms-teams", "outlook", "olk", "skype", "viber", "signal", "wechat"];
    private static readonly string[] ChatTitles = ["telegram", "whatsapp", "discord", "slack", "messenger", "instagram", "gmail", "outlook", "teams"];
    private static readonly string[] Hosts = ["chrome", "msedge", "firefox", "brave", "opera", "browser", "applicationframehost"];

    /// <summary>A chat or mail window, where Enter sends.</summary>
    public static bool IsMessaging(string process, string title) =>
        ChatPrograms.Contains(process, StringComparer.OrdinalIgnoreCase)
        || Hosts.Contains(process, StringComparer.OrdinalIgnoreCase) && ChatTitles.Any(t => title.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static readonly System.Text.RegularExpressions.Regex WriteWord = new(
        @"\b(yoz(?!uv)\w*|write|type|напиши\w*|напечатай\w*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex SendWord = new(
        @"\b(yubor\w*|jo[‘’ʻ'`]?nat\w*|tashla\w*|send\w*|отправ\w*|пошли|скинь)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public const string NotSent = "Not sent: the user asked only to WRITE. Leave the text in the message box, do not press Enter or Send, and tell the user to say \"yubor\" (send) to send it. To open a chat from search, click it.";

    /// <summary>"salom deb yoz" asks for text in the box; only a send word lets it go out.</summary>
    public static bool OnlyWrite(string request) => WriteWord.IsMatch(request ?? "") && !SendWord.IsMatch(request ?? "");

    /// <summary>Where Enter in Telegram's search cannot reach another person: Saved Messages, or no chat open.</summary>
    public static bool IsChatSearchWindow(string title) => System.Text.RegularExpressions.Regex.IsMatch((title ?? "").Replace("\u200E", "").Trim(),
        @"^(?:Saved Messages|Избранное|Saqlangan xabarlar|Telegram)(?:\s*[–-]?\s*\(\d+\))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A Save button that must be left for the teacher: after a journal preview, or on the journal's own page.</summary>
    public static bool BlocksSave(string button, string window, bool noSave) =>
        System.Text.RegularExpressions.Regex.IsMatch((button ?? "").Trim(), @"^(saqla\w*|save\b.*|сохран\w*|сақла\w*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        && (noSave || System.Text.RegularExpressions.Regex.IsMatch(window ?? "", "e-?maktab|kundalik", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    public const string NotSaved = "Eychi does not press Save in the school journal. Stop here and ask the teacher to check the grades and press Save.";

    public static bool IsSendButton(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch((name ?? "").Trim(), @"^(send( message)?|отправить( сообщение)?|yuborish)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string Where(double x, double y, double left, double top, double width, double height)
    {
        if (width <= 0 || height <= 0) return "";
        double fx = (x - left) / width, fy = (y - top) / height;
        var v = fy < 0.34 ? "top" : fy > 0.66 ? "bottom" : "middle";
        var h = fx < 0.34 ? "left" : fx > 0.66 ? "right" : "centre";
        return v + "-" + h;
    }

    /// <summary>Only native Windows fields, and only when the whole text is replaced. Web and Electron editors often ignore a value set behind their back.</summary>
    public static bool MaySetDirectly(string? framework, string role, bool replace, bool readOnly) =>
        replace && !readOnly && role == "edit" && framework is "Win32" or "WinForm" or "WPF";

    public static bool SameText(string? a, string? b) => (a ?? "").Replace("\r\n", "\n").Replace('\r', '\n') == (b ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Looks until the control is there (or gone). Wakes on a UI event, otherwise looks again after <paramref name="pollMs"/>.</summary>
    public static async Task<bool> WaitFor(Func<Task<bool>> present, bool gone, int timeoutMs, UiPulse pulse, CancellationToken ct, int pollMs = 400)
    {
        var started = Environment.TickCount64;
        while (true)
        {
            var changed = pulse.Next;
            if (await present() != gone) return true;
            var left = timeoutMs - (Environment.TickCount64 - started);
            if (left <= 0) return false;
            await Task.Delay((int)Math.Min(60, left), ct); // a busy app sends events in bursts: never look more than ~16 times a second
            if (!changed.IsCompleted) await Task.WhenAny(changed, Task.Delay((int)Math.Min(pollMs, left), ct));
            ct.ThrowIfCancellationRequested();
        }
    }
}
