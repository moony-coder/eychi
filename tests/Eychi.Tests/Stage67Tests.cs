using Eychi.Services;

static class Stage67Tests
{
    public static void Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        Check("sum", Instant.Answer("25*17") == "425" && Instant.Answer("10 / 4 nechchi?") == "2.5");
        Check("ordinary request is left to the AI", Instant.Answer("25 ta savol tuz") == null);
        var yt = FastPath.TryMatch("YouTube'da tabiat videolari qidir");
        Check("youtube search", yt != null && yt.Main.ArgsJson.Contains("search_query=tabiat%20videolari"));
        Check("english google search", FastPath.TryMatch("search google for water cycle")?.Main.ArgsJson.Contains("q=water%20cycle") == true);
        Check("two-step request is not taken", FastPath.TryMatch("google'da ob-havo qidir va saqla") == null);
    }
}
