using Eychi.Services;
static class UzTextTests
{
    public static void Run()
    {
        void Check(bool ok, string name) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) throw new Exception(name); }
        Check(UzText.Modern("Eyçi, öşa töğri") == "Eychi, o‘sha to‘g‘ri", "speech spelling is modern Uzbek");
        Check(FastPath.TryMatchAll(UzText.Modern("Kalkulyatorni oç va ovozni kötar."))?.Count == 2, "two simple commands need no AI");
        Check(FastPath.TryMatchAll("Chrome'ni och va arsenal o'yinini top") == null, "a harder second part goes to the AI");
    }
}
static class MisheardTests
{
    public static void Run()
    {
        void Check(bool ok, string name) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) throw new Exception(name); }
        Check(FastPath.TryMatch("kalkulator och")?.Main.ArgsJson.Contains("Calculator") == true, "one misheard letter still opens the app");
        Check(FastPath.TryMatch("telegran och")?.Main.ArgsJson.Contains("Telegram") == true, "misheard Telegram still opens");
        Check(FastPath.TryMatch("kitobni och") == null, "an ordinary word is not turned into an app");
    }
}
