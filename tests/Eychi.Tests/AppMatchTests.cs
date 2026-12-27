using Eychi.Services;

static class AppMatchTests
{
    public static void Run()
    {
        var apps = AppMatch.Parse("""[{"Name":"Uninstall Telegram","AppID":"u"},{"Name":"Telegram Desktop","AppID":"t"},{"Name":"WordPad","AppID":"p"},{"Name":"Word","AppID":"w"}]""");
        Check("apps: the app is picked, not its uninstaller", AppMatch.Find(apps, "telegram")[0].Id == "t");
        Check("apps: exact name wins", AppMatch.Find(apps, "Word")[0].Id == "w");
        Check("apps: one object and empty output parse", AppMatch.Parse("""{"Name":"A","AppID":"a"}""").Count == 1 && AppMatch.Parse("").Count == 0);
        Check("window: found by process when the title is a chat name", AppMatch.IsAppWindow("Telegram", "Ali", "Telegram"));
        Check("window: Word by its process", AppMatch.IsAppWindow("Word", "Hujjat1", "WINWORD"));
        Check("window: a browser tab about the app is not the app", !AppMatch.IsAppWindow("Telegram", "Telegram Web - Google Chrome", "chrome"));
        Check("window: Password is not Word", !AppMatch.IsAppWindow("Word", "Password manager", "keepass"));
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) Environment.ExitCode = 1;
    }
}
