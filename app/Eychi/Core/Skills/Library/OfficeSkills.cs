using System.Globalization;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// The open Word, Excel and PowerPoint. Nothing is typed or pressed until the window title proves the right program is in front.
/// Writing is proven by reading the file back. Creating a whole document about a topic stays with the AI.
/// </summary>
public static class OfficeSkills
{
    private static readonly string[] Keys = ["wordga", "wordda", "in word", "excelga", "excelda", "in excel", "katagiga", "yangi word", "yangi excel", "yangi powerpoint", "в ворд", "в эксел"];

    /// <summary>"Word", "Excel" or "PowerPoint" windows end with "- Word" and so on; a browser tab about Word does not.</summary>
    public static bool IsApp(string title, string app) => Regex.IsMatch(title ?? "", @"(?:^|[-–—]\s)" + app + @"\s*$", RegexOptions.IgnoreCase);

    /// <summary>Brings the program to the front. Null when it is not open. Every Office skill starts with this.</summary>
    public static async Task<string?> Front(SkillRun run, string app)
    {
        var r = await run.Call("switch_window", new { title = app, look = false });
        var m = Regex.Match(r.Text, @"In front now: (.*)\.\s*$", RegexOptions.Singleline);
        return r.Ok && m.Success && IsApp(m.Groups[1].Value, app) ? m.Groups[1].Value : null;
    }

    public static Say NotOpen(string app) => new($"{app} is not open.", $"{app} ochiq emas.", $"{app} не открыт.");

    /// <summary>A command acts only on the window the user is looking at: "select all" said over Chrome must never reach Word.</summary>
    private static Skill FromRow(OfficeOp op) =>
        new(op.Id, op.Id.Replace('.', ' ').Replace('_', ' '),
            op.Sample.Keys.ToArray(), op.Keywords, op.Phrases,
            async run =>
            {
                var front = (await run.Windows()).FirstOrDefault() ?? "";
                var impl = op.Apps.FirstOrDefault(i => IsApp(front, i.App) || (i.App == "PowerPoint" && IsSlideShow(front)));
                if (impl == null) return run.Fail(NotOpen(string.Join(" / ", op.Apps.Select(i => i.App))));
                var args = op.Sample.Keys.ToDictionary(k => k, run.Arg);
                var r = await run.Call("office_do", new { app = impl.App.ToLowerInvariant(), op = op.Id, args });
                if (!r.Ok) return Stop(run, new("Office did not do that.", "Office buni bajarmadi.", "Office этого не сделал."));
                if (r.Text.StartsWith("OK. ANSWER ", StringComparison.Ordinal)) { var n = r.Text[11..]; return run.Verified(new(n, n, n)); }
                return r.Text.StartsWith("OK. VERIFIED", StringComparison.Ordinal)
                    ? run.Verified(op.Done)
                    : run.Unverified(new("I ran it, but cannot confirm the result. Please look.", "Bajardim, lekin natijani tasdiqlay olmayman. Qarab ko‘ring.", "Выполнил, но не могу подтвердить. Посмотрите."));
            });

    /// <summary>A running slideshow has its own window title, without the usual "- PowerPoint" at the end.</summary>
    public static bool IsSlideShow(string title) =>
        Regex.IsMatch(title ?? "", @"^(?:PowerPoint Slide Show|PowerPoint Presenter View|Демонстрация PowerPoint|Слайд-шоу PowerPoint)", RegexOptions.IgnoreCase);

    private static SkillResult Stop(SkillRun run, Say s) => run.Denied || run.Stopped ? run.Fail(s) : new(SkillStatus.Failed, s);

    public static IEnumerable<Skill> All()
    {
        yield return new Skill("office.word_write", "write text at the end of the open Word document", ["text"], Keys,
            [
                new("uz", "word(?:ga| hujjatiga) (?<text>.+?) (?:deb )?yoz"),
                new("en", "(?:write|type) (?<text>.+) (?:in|into|to) word"),
                new("ru", "(?:напиши )?в ворде? (?:напиши )?(?<text>.+)"),
            ],
            async run =>
            {
                if (await Front(run, "Word") == null) return run.Fail(NotOpen("Word"));
                var text = run.Arg("text");
                if (!(await run.Call("office_write", new { app = "word", text, where = "end" })).Ok)
                    return run.Fail(new("I could not write into Word.", "Word’ga yoza olmadim.", "Не удалось написать в Word."));
                var back = await run.Call("office_read", new { app = "word" });
                return back.Ok && back.Text.Contains(text, StringComparison.Ordinal)
                    ? run.Verified(new($"Written in Word: “{text}”. Not saved.", $"Word’ga yozildi: “{text}”. Saqlanmagan.", $"Написано в Word: «{text}». Не сохранено."))
                    : run.Unverified(new("I wrote into Word, but cannot confirm it by reading.", "Word’ga yozdim, lekin o‘qib tasdiqlay olmadim.", "Написал в Word, но не могу проверить."));
            });

        yield return new Skill("office.excel_cell", "put a value into one cell of the open Excel sheet", ["cell", "text"], Keys,
            [
                new("uz", @"(?:excel(?:da|ga) )?(?<cell>[a-z]{1,2}\d{1,4}) ?(?:ga|katagiga|yacheykaga) (?<text>.+?) (?:deb )?yoz"),
                new("en", @"(?:write|type|put) (?<text>.+) (?:in|into) (?:cell )?(?<cell>[a-z]{1,2}\d{1,4})(?: in excel)?"),
                new("ru", @"(?:в excel |в экселе )?в (?:ячейку )?(?<cell>[a-z]{1,2}\d{1,4}) (?:напиши|впиши) (?<text>.+)"),
            ],
            async run =>
            {
                var cell = run.Arg("cell").ToUpperInvariant();
                var text = run.Arg("text");
                if (await Front(run, "Excel") == null) return run.Fail(NotOpen("Excel"));
                // a plain number stays a number; "007" and "+998…" stay as said
                object value = Regex.IsMatch(text, @"^-?(?:0|[1-9]\d{0,14})(?:\.\d+)?$") ? double.Parse(text, CultureInfo.InvariantCulture) : text;
                var r = await run.Call("office_write", new { app = "excel", start = cell, rows = new[] { new[] { value } } });
                if (!r.Ok)
                    return r.Text.Contains("already hold", StringComparison.Ordinal)
                        ? Stop(run, new($"{cell} is not empty, so I changed nothing.", $"{cell} bo‘sh emas, hech narsani o‘zgartirmadim.", $"{cell} не пуста, ничего не изменил."))
                        : run.Fail(new("I could not write into Excel.", "Excel’ga yoza olmadim.", "Не удалось записать в Excel."));
                var back = await run.Call("office_read", new { app = "excel" });
                return back.Ok && back.Text.Contains(text, StringComparison.Ordinal)
                    ? run.Verified(new($"{cell} now has {text}. Not saved.", $"{cell} katagiga {text} yozildi. Saqlanmagan.", $"В {cell} записано {text}. Не сохранено."))
                    : run.Unverified(new($"I wrote into {cell}, but cannot confirm it by reading.", $"{cell} ga yozdim, lekin o‘qib tasdiqlay olmadim.", $"Записал в {cell}, но не могу проверить."));
            });

        yield return new Skill("office.new_file", "open a new empty Word, Excel or PowerPoint file", ["app"], Keys,
            [
                new("uz", "yangi (?<app>word|excel|powerpoint)(?: hujjat| fayl| jadval| taqdimot)?(?:i)?(?: och| yarat)?"),
                new("en", "(?:open |create |make )?(?:a )?new (?:blank |empty )?(?<app>word|excel|powerpoint) (?:document|file|workbook|presentation)"),
                new("ru", "(?:открой |создай )?нов(?:ый|ую) (?:документ |файл |презентацию )?(?<app>word|excel|powerpoint)"),
            ],
            async run =>
            {
                var app = run.Arg("app").ToLowerInvariant() switch { "word" => "Word", "excel" => "Excel", _ => "PowerPoint" };
                var cannot = new Say($"I could not open a new {app} file.", $"Yangi {app} faylini ocha olmadim.", $"Не удалось создать файл {app}.");
                if (await Front(run, app) == null)
                {
                    if (!(await run.Call("launch_app", new { name = app })).Ok) return run.Fail(cannot);
                    if (!await run.Until(async () => await Front(run, app) != null, 20_000, 500)) return run.Fail(cannot);
                }
                int before = (await run.Windows()).Count(t => IsApp(t, app));
                if (!(await run.Call("press_keys", new { keys = "ctrl+n" })).Ok) return run.Fail(cannot);
                return await run.Until(async () => (await run.Windows()).Count(t => IsApp(t, app)) > before, 8000, 400)
                    ? run.Verified(new($"A new {app} file is open.", $"Yangi {app} fayli ochildi.", $"Открыт новый файл {app}."))
                    : run.Unverified(new($"I pressed Ctrl+N in {app}, but do not see a new window.", $"{app}’da Ctrl+N bosdim, lekin yangi oyna ko‘rinmadi.", $"Нажал Ctrl+N в {app}, но нового окна не вижу."));
            });

        // every row of the catalog is a command
        foreach (var op in OfficeCatalog.All()) yield return FromRow(op);

        yield return new Skill("office.self_test", "test all Office commands on empty scratch files", [], ["ofis testi", "office test", "тест офиса"],
            [new("uz", "ofis testi"), new("en", "(?:run )?(?:the )?office (?:self )?test"), new("ru", "тест офиса")],
            async run =>
            {
                var r = await run.Call("office_do", new { app = "word", op = "self_test" });
                var m = Regex.Match(r.Text, @"SELFTEST (\d+) verified, (\d+) unverified, (\d+) failed");
                if (!r.Ok || !m.Success) return run.Fail(new("The Office test did not run.", "Office testi ishlamadi.", "Тест Office не запустился."));
                var (v, u, f) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
                return run.Verified(new($"Office test: {v} verified, {u} unchecked, {f} failed. Details are in the log.",
                    $"Office testi: {v} ta tasdiqlandi, {u} ta tekshirilmadi, {f} ta ishlamadi. Batafsili logda.",
                    $"Тест Office: {v} подтверждено, {u} не проверено, {f} не работает. Подробности в логе."));
            });
    }
}
