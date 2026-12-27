using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Batch 2 (mute is already instant in FastPath): theme, battery, windows, desktop, screenshot. "Done" only when the tool read the state back.</summary>
public static class SystemSkills
{
    private const string Apps = "(?<name>telegram|chrome|word|excel|powerpoint|notepad|paint|calculator|телеграм|хром|калькулятор|блокнот|kalkulyator)";

    private static readonly Dictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["телеграм"] = "Telegram", ["хром"] = "Chrome", ["калькулятор"] = "Calculator", ["kalkulyator"] = "Calculator", ["блокнот"] = "Notepad",
    };

    private static Dictionary<string, string> F(string key, string value) => new() { [key] = value };

    public static IEnumerable<Skill> All()
    {
        yield return new Skill("theme.set", "Windows theme: mode dark or light", ["mode"], ["theme", "dark mode", "light mode", "тему"],
            [
                new("en", "(?:(?:turn on|switch to|enable) )?dark (?:mode|theme)", F("mode", "dark")),
                new("en", "(?:(?:turn on|switch to|enable) )?light (?:mode|theme)", F("mode", "light")),
                new("uz", "qorong‘?i (?:rejim|mavzu)(?:ni)?(?: yoq)?", F("mode", "dark")),
                new("uz", "yorug‘? (?:rejim|mavzu)(?:ni)?(?: yoq)?", F("mode", "light")),
                new("ru", "(?:включи )?(?:темную|тёмную|темная|тёмная) тему?а?", F("mode", "dark")),
                new("ru", "(?:включи )?(?:светлую|светлая) тему?а?", F("mode", "light")),
            ],
            async run =>
            {
                if (run.Arg("mode") is not ("dark" or "light")) return run.Fail(new("Dark or light?", "Qorong‘imi yoki yorug‘mi?", "Тёмную или светлую?"));
                bool dark = run.Arg("mode") == "dark";
                var r = await run.Call("system_control", new { action = dark ? "dark_mode" : "light_mode" });
                if (!r.Ok) return run.Fail(new("I could not change the theme.", "Mavzuni o‘zgartira olmadim.", "Не удалось сменить тему."));
                return run.Verified(dark ? new("Dark mode is on.", "Qorong‘i rejim yoqildi.", "Тёмная тема включена.") : new("Light mode is on.", "Yorug‘ rejim yoqildi.", "Светлая тема включена."));
            });

        yield return new Skill("battery.status", "tell the battery level", [], ["battery", "batare", "zaryad", "заряд", "батаре"],
            [
                new("en", "(?:battery(?: status| level)?|how much battery(?: do i have| is left)?)"),
                new("uz", "(?:batareya|zaryad)(?: necha foiz| qancha)?"),
                new("ru", "(?:сколько заряда|заряд батареи|батарея)"),
            ],
            async run =>
            {
                var r = await run.Call("system_control", new { action = "battery" });
                if (!r.Ok) return run.Fail(new("I could not read the battery.", "Batareyani o‘qiy olmadim.", "Не удалось узнать заряд."));
                var pct = Regex.Match(r.Text, @"(\d{1,3})%").Groups[1].Value;
                return pct.Length == 0
                    ? run.Verified(new("This computer has no battery.", "Bu kompyuterda batareya yo‘q.", "В этом компьютере нет батареи."))
                    : run.Verified(new($"Battery is at {pct}%.", $"Batareya {pct}%.", $"Заряд {pct}%."));
            });

        yield return Window("window.minimize", "minimize_window", ["minimize", "yig‘", "сверни"],
            "minimize(?: this| the)?(?: window)?", "oynani (?:yig‘|yashir|tushir)(?:ib qo‘y)?", "сверни(?: это)? окно",
            new("The window is minimized.", "Oyna kichraytirildi.", "Окно свёрнуто."));
        yield return Window("window.maximize", "maximize_window", ["maximize", "kattalashtir", "katta", "разверни"],
            "maximize(?: this| the)?(?: window)?", "(?:oynani kattalashtir|(?:oynani )?katta(?:roq)? qil)(?:gin)?(?:-da)?", "разверни(?: это)? окно",
            new("The window is maximized.", "Oyna kattalashtirildi.", "Окно развёрнуто."));

        yield return Window("window.smaller", "smaller_window", ["kichraytir", "maydaroq", "kichikroq", "smaller", "меньше"],
            "make (?:the |this )?window smaller", "(?:oynani (?:kichraytir|(?:kichikroq|maydaroq) qil)|(?:kichikroq|maydaroq) qil)(?:gin)?(?:-da)?", "(?:сделай )?окно (?:по)?меньше",
            new("The window is smaller.", "Oyna kichikroq qilindi.", "Окно стало меньше."));

        yield return new Skill("desktop.show", "show the desktop (hide all windows)", [], ["desktop", "ish stol", "рабочий стол"],
            [new("en", "show(?: the)? desktop"), new("uz", "ish stolini ko‘rsat"), new("ru", "покажи рабочий стол")],
            async run =>
            {
                var r = await run.Call("system_control", new { action = "show_desktop" });
                return r.Ok
                    ? run.Unverified(new("I pressed “show desktop”.", "“Ish stoli” tugmasini bosdim.", "Нажал «показать рабочий стол»."))
                    : run.Fail(new("I could not show the desktop.", "Ish stolini ko‘rsata olmadim.", "Не удалось показать рабочий стол."));
            });

        yield return new Skill("window.switch", "bring an open app to the front: name", ["name"], ["switch to", "переключись", "close window"],
            [
                new("en", "(?:switch|go) to " + Apps),
                new("uz", Apps + "ga o‘t"),
                new("ru", "переключись на " + Apps),
            ],
            async run =>
            {
                var name = Real(run.Arg("name"));
                var r = await run.Call("switch_window", new { title = name });
                return r.Ok && r.Text.StartsWith("OK", StringComparison.Ordinal)
                    ? run.Verified(new($"{name} is in front.", $"{name} oldinga chiqdi.", $"{name} на переднем плане."))
                    : run.Fail(new($"{name} is not open.", $"{name} ochiq emas.", $"{name} не открыт."));
            });

        yield return new Skill("window.close", "close an app window: name", ["name"], ["switch to", "переключись", "close window"],
            [
                new("en", "close " + Apps),
                new("uz", Apps + "(?:ni)? yop"),
                new("ru", "закрой " + Apps),
            ],
            async run =>
            {
                var name = Real(run.Arg("name"));
                var r = await run.Call("close_app", new { title = name });
                if (!r.Ok) return run.Fail(new($"I could not close {name}.", $"{name}ni yopa olmadim.", $"Не удалось закрыть {name}."));
                if (r.Text.StartsWith("OK. Closed", StringComparison.Ordinal))
                    return run.Verified(new($"{name} is closed.", $"{name} yopildi.", $"{name} закрыт."));
                if (r.Text.StartsWith("Nothing to close", StringComparison.Ordinal))
                    return run.Verified(new($"{name} was not open.", $"{name} ochiq emas edi.", $"{name} не был открыт."));
                return run.Unverified(new($"{name} is still open; it may be asking to save.", $"{name} hali ochiq, saqlashni so‘rayotgan bo‘lishi mumkin.", $"{name} ещё открыт, возможно спрашивает о сохранении."));
            });

        yield return new Skill("screenshot.take", "take a screenshot of the whole screen", [], ["screenshot", "skrinshot", "скриншот"],
            [
                new("en", "(?:take (?:a )?)?screenshot"),
                new("uz", "skrinshot(?: ol| qil)?"),
                new("ru", "(?:сделай )?скриншот"),
            ],
            async run =>
            {
                var failed = new Say("I could not take a screenshot.", "Skrinshot ololmadim.", "Не удалось сделать скриншот.");
                var r = await run.Call("screenshot", new { });
                if (!r.Ok) return run.Fail(failed);
                var path = Regex.Match(r.Text, @"(?:[A-Za-z]:\\|/)[^;\r\n]*?\.png").Value;
                if (path.Length == 0 || !File.Exists(path)) return run.Unverified(new("I tried, but cannot find the picture file.", "Urinib ko‘rdim, lekin rasm faylini topa olmadim.", "Попробовал, но не нахожу файл."));
                var file = Path.GetFileName(path);
                return run.Verified(new($"Screenshot saved: {file}", $"Skrinshot saqlandi: {file}", $"Скриншот сохранён: {file}"));
            });
    }

    private static string Real(string name) => AppNames.TryGetValue(name, out var real) ? real : name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : name;

    private static Skill Window(string id, string action, string[] keywords, string en, string uz, string ru, Say done) =>
        new(id, id.Replace('.', ' ') + " (the window in front)", [], keywords, [new("en", en), new("uz", uz), new("ru", ru)],
            async run =>
            {
                var r = await run.Call("system_control", new { action });
                return r.Ok ? run.Verified(done) : run.Fail(new("The window did not change.", "Oyna o‘zgarmadi.", "Окно не изменилось."));
            });
}
