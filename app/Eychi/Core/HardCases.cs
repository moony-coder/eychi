namespace Eychi.Services;

/// <summary>Hard desktop automation cases: elevated/admin apps, pop-up dialogs, loading screens, and duplicate button labels (Part 14).</summary>
public static class HardCases
{
    private static readonly string[] LoadingWords =
    [
        "loading", "please wait", "connecting", "preparing", "initializing", "processing",
        "yuklanmoqda", "iltimos kuting", "ulanmoqda", "tayyorlanmoqda",
        "загрузка", "подождите", "подключение", "подготовка"
    ];

    private static readonly HashSet<string> DialogButtons = new(StringComparer.OrdinalIgnoreCase)
    {
        "ok", "cancel", "yes", "no", "save", "don't save", "dont save", "allow", "deny", "retry", "abort", "ignore", "close",
        "ha", "yo‘q", "yo'q", "saqlash", "saqlamaslik", "bekor qilish", "ruxsat", "rad etish", "yopish",
        "да", "нет", "сохранить", "не сохранять", "отмена", "повторить", "закрыть"
    };

    private static readonly HashSet<string> ClickableRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "button", "menu", "tab", "link", "checkbox", "radio", "dropdown", "edit", "item"
    };

    public static string AdminMessage(string appName) =>
        $"BLOCKED: «{Arg.Cut(string.IsNullOrWhiteSpace(appName) ? "this window" : appName, 80)}» is running as Administrator. Windows blocks Eychi from clicking or typing inside elevated apps. Do NOT retry; ask the user to do this step themselves.";

    public static string HungMessage(string title) =>
        $"[not responding] «{Arg.Cut(string.IsNullOrWhiteSpace(title) ? "window" : title, 80)}» is busy or not responding. Wait a moment or ask the user instead of clicking repeatedly.";

    public static string? IsLoadingSnapshot(string title, IReadOnlyList<(string Role, string Name)> controls)
    {
        int clickable = controls.Count(c => ClickableRoles.Contains(c.Role));
        if (clickable > 3) return null;
        var hay = (title + " " + string.Join(' ', controls.Select(c => c.Name))).ToLowerInvariant();
        if (LoadingWords.Any(w => hay.Contains(w, StringComparison.Ordinal)))
            return "[loading screen detected: wait 2-3 seconds and call screen_snapshot again; do not click repeatedly]";
        return null;
    }

    public static string? DescribePopup(string windowClass, string title, IReadOnlyList<(string Role, string Name)> controls)
    {
        bool dialogClass = windowClass is "#32770" or "TaskDialog" || windowClass.Contains("Dialog", StringComparison.OrdinalIgnoreCase);
        int clickable = controls.Count(c => ClickableRoles.Contains(c.Role));
        int dlgBtns = controls.Count(c => c.Role.Equals("button", StringComparison.OrdinalIgnoreCase) && DialogButtons.Contains(c.Name.Trim().TrimEnd('.')));
        if (dialogClass || (clickable is >= 1 and <= 8 && dlgBtns >= 2))
            return $"[pop-up dialog detected: «{Arg.Cut(title, 60)}» — handle or ask the user about this dialog before acting on any window behind it]";
        return null;
    }

    public static string PositionHint(double cx, double cy, double winLeft, double winTop, double winW, double winH)
    {
        if (winW <= 1 || winH <= 1) return "unknown";
        double rx = (cx - winLeft) / winW;
        double ry = (cy - winTop) / winH;
        string v = ry < 0.33 ? "top" : ry > 0.67 ? "bottom" : "middle";
        string h = rx < 0.33 ? "left" : rx > 0.67 ? "right" : "center";
        return v == "middle" && h == "center" ? "center" : $"{v}-{h}";
    }

    public static string DescribeDuplicates(string name, IReadOnlyList<(string Role, string Label, string Position)> matches) =>
        $"Several controls match '{name}' ({matches.Count} found): " +
        string.Join("; ", matches.Take(8).Select((m, i) => $"#{i + 1} [{m.Role}] {Arg.Cut(m.Label, 40)} ({m.Position})")) +
        ". Do NOT guess: specify index/ref or ask the user which one.";
}
