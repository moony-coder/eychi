using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// Text editing shortcuts via press_keys.
/// undo (ctrl+z), select all (ctrl+a), and save (ctrl+s) are already handled by FastPath.cs, so they are intentionally not duplicated here.
/// </summary>
public static class TextSkills
{
    public static IEnumerable<Skill> All()
    {
        yield return new Skill("text.redo", "redo the last undone action (ctrl+y)", [],
            ["redo last", "redo that", "redo it", "redo action", "redo change", "oldinga qaytar", "qayta bajar", "повтори действие", "верни действие", "верни обратно"],
            [
                new("en", "redo(?: (?:that|it|this|the last (?:action|change|edit)))?"),
                new("uz", "(?:oxirgi amalni )?(?:qayta bajar|oldinga qaytar)(?:ib qo‘y)?"),
                new("ru", "(?:повтори (?:последнее )?действие|верни (?:отмен[её]нное )?(?:действие|обратно))"),
            ],
            async run =>
            {
                var r = await run.Call("press_keys", new { keys = "ctrl+y" });
                return r.Ok
                    ? run.Unverified(new("I pressed Ctrl+Y to redo, but cannot confirm it changed.", "Qayta bajarish uchun Ctrl+Y bosdim, lekin o‘zgarganini tasdiqlay olmadim.", "Нажал Ctrl+Y для повтора, но не могу подтвердить изменение."))
                    : run.Fail(new("I could not press Ctrl+Y.", "Ctrl+Y tugmasini bosa olmadim.", "Не удалось нажать Ctrl+Y."));
            });

        yield return new Skill("text.copy_all", "select all and copy text to clipboard (ctrl+a ctrl+c)", [],
            ["copy all", "copy everything", "copy whole text", "copy the text", "hammasini nusxala", "barchasini nusxala", "hammasidan nusxa", "скопируй всё", "скопируй все", "скопируй весь текст"],
            [
                new("en", "copy (?:all(?: (?:the )?(?:text|content))?|everything|the whole text)"),
                new("uz", "(?:hammasini|barchasini|hamma matnni|barcha matnni) (?:nusxala|nusxa ol|kopiya qil)(?:ib ol|ib qo‘y)?"),
                new("uz", "(?:hammasidan|barchasidan) nusxa ol"),
                new("ru", "(?:скопируй|копируй) (?:вс[её]|весь текст)"),
            ],
            async run =>
            {
                var r = await run.Call("press_keys", new { keys = "ctrl+a ctrl+c" });
                if (!r.Ok)
                    return run.Fail(new("I could not copy the text.", "Matndan nusxa ololmadim.", "Не удалось скопировать текст."));
                if (r.Text.Contains("no text on the clipboard", StringComparison.OrdinalIgnoreCase))
                    return run.Fail(new("Nothing was copied; the clipboard has no text.", "Hech narsa nusxalanmadi; xotirada matn yo‘q.", "Ничего не скопировано; в буфере нет текста."));
                if (r.Text.Contains("clipboard did not change", StringComparison.OrdinalIgnoreCase))
                    return run.Unverified(new("I pressed Ctrl+A and Ctrl+C, but the clipboard did not change.", "Ctrl+A va Ctrl+C bosdim, lekin nusxa xotirasi o‘zgarmadi.", "Нажал Ctrl+A и Ctrl+C, но буфер обмена не изменился."));
                var m = Regex.Match(r.Text, @"Copied: the clipboard now holds (\d+) characters");
                if (m.Success && int.TryParse(m.Groups[1].Value, out var count) && count > 0)
                    return run.Verified(new($"Copied {count} characters to the clipboard.", $"{count} ta belgi nusxa xotirasiga olindi.", $"Скопировано {count} символов в буфер обмена."));
                return run.Unverified(new("I pressed Ctrl+A and Ctrl+C, but cannot confirm the clipboard has text.", "Ctrl+A va Ctrl+C bosdim, lekin nusxa olinganini tasdiqlay olmadim.", "Нажал Ctrl+A и Ctrl+C, но не могу подтвердить, что текст скопирован."));
            });
    }
}
