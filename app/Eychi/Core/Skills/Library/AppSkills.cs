namespace Eychi.Services;

/// <summary>Open an installed app, and check that its window really appeared.</summary>
public static class AppSkills
{
    public static IEnumerable<Skill> All()
    {
        // No phrases and no keywords on purpose: FastPath already opens apps by itself. This skill is here so the router can
        // use it inside a longer command ("open Telegram and turn the volume up").
        yield return new Skill("app.open", "open an installed Windows app (not a website)", ["name"], [], [],
            async run =>
            {
                var name = run.Arg("name");
                var cannot = new Say($"I could not open {name}.", $"{name} ni ocha olmadim.", $"Не удалось открыть {name}.");
                if (!(await run.Call("launch_app", new { name })).Ok) return run.Fail(cannot);
                return (await run.Call("wait_for_window", new { title = name, seconds = 10, look = false })).Ok
                    ? run.Verified(new($"{name} is open.", $"{name} ochildi.", $"{name} открыт."))
                    : run.Unverified(new($"I started {name}, but I do not see its window yet.", $"{name} ni ishga tushirdim, lekin oynasi hali ko‘rinmayapti.", $"Запустил {name}, но окна пока не вижу."));
            });
    }
}
