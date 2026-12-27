using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Volume and brightness. The tools read the value back, so the answer can show the real number.</summary>
public static class MediaSkills
{
    public static IEnumerable<Skill> All()
    {
        yield return Level("volume", "set_volume", "speaker volume", 15,
            ["volume", "sound", "louder", "quieter", "ovoz", "громк", "звук"],
            "(?:the )?(?:volume|sound)", "ovoz(?:ni|ini)?", "(?:громкость|звук)",
            new Say("Volume", "Ovoz", "Громкость"));
        yield return Level("brightness", "set_brightness", "screen brightness", 20,
            ["brightness", "brighter", "dimmer", "yorug", "яркост"],
            "(?:the )?(?:screen )?brightness", "(?:ekran )?(?:yorug‘lik(?:ni)?|yorug‘ligini|yoruglik(?:ni)?|yorugligini)", "яркость(?: экрана)?",
            new Say("Brightness", "Yorug‘lik", "Яркость"));
    }

    private static Skill Level(string name, string tool, string what, int step, string[] keywords, string en, string uz, string ru, Say label)
    {
        var up = new Dictionary<string, string> { ["direction"] = "up" };
        var down = new Dictionary<string, string> { ["direction"] = "down" };
        const string Pct = "(?<level>\\d{1,3}) ?(?:%|percent|foiz(?:ga)?|процент\\w*)?";
        return new Skill(name + ".change", $"change {what}: level 0-100, or direction up/down", ["level?", "direction?"], keywords,
            [
                new("en", $"(?:increase|raise|turn up) {en}", up),
                new("en", $"turn {en} up", up),
                new("en", $"(?:make )?{en} (?:higher|up|louder|brighter)", up),
                new("en", $"(?:decrease|lower|reduce|turn down) {en}", down),
                new("en", $"turn {en} down", down),
                new("en", $"(?:make )?{en} (?:lower|down|quieter|dimmer)", down),
                new("en", $"(?:set |change |put )?{en} (?:to |at )?{Pct}"),
                new("uz", $"{uz} (?:oshir|ko‘tar|kotar|balandlat|balandlashtir)(?:ib ber)?", up),
                new("uz", $"{uz} (?:pasaytir|kamaytir|tushir)(?:ib ber)?", down),
                new("uz", $"{uz} {Pct} ?(?:ga)? (?:qil|qo‘y|qoy|qilib ber)"),
                new("ru", $"(?:увеличь|прибавь|подними|сделай выше) {ru}", up),
                new("ru", $"(?:уменьши|убавь|понизь|сделай ниже) {ru}", down),
                new("ru", $"(?:поставь |сделай |установи )?{ru} (?:на )?{Pct}"),
            ],
            async run =>
            {
                var failed = new Say($"I could not change the {name}.", $"{label.Uz}ni o‘zgartira olmadim.", $"Не удалось изменить: {label.Ru.ToLowerInvariant()}.");
                object args;
                if (int.TryParse(run.Arg("level").TrimEnd('%'), out var level) && level is >= 0 and <= 100) args = new { level };
                else if (run.Arg("direction") is "up" or "down") args = new { delta = run.Arg("direction") == "up" ? step : -step };
                else return run.Fail(failed);

                var r = await run.Call(tool, args);
                if (!r.Ok) return run.Fail(failed);
                var now = Regex.Matches(r.Text, @"(\d{1,3})%").LastOrDefault()?.Groups[1].Value;
                return now == null
                    ? run.Unverified(new($"I changed the {name}, but could not read it back.", $"{label.Uz} o‘zgartirildi, lekin qiymatini o‘qiy olmadim.", $"{label.Ru}: изменил, но не смог проверить."))
                    : run.Verified(new($"{label.En} is now {now}%.", $"{label.Uz} hozir {now}%.", $"{label.Ru} сейчас {now}%."));
            });
    }
}
