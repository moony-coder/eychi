using Eychi.Services;

static class ReplayTests
{
    public static void Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        var open = ("launch_app", """{"name":"Calculator"}""", "OK.");
        (string, string, string) Act(string json) => ("act", json, "OK.");
        Check("same words, same key", Replay.Key("Eychi, open Calculator!") == Replay.Key("open calculator"));
        Check("safe task is kept", Replay.Keep("open calculator", [open])?.Count == 1);
        Check("temporary ref is refused", Replay.Keep("x", [open, Act("""{"ref":"e3"}""")]) == null);
        Check("text the user did not say is refused", Replay.Keep("x", [open, Act("""{"name":"Box","text":"secret"}""")]) == null);
        Check("unknown tool is refused", Replay.Keep("x", [open, ("run_powershell", "{}", "OK.")]) == null);
        Check("failed step is refused", Replay.Keep("x", [("open_app", "{}", "ERROR: no")]) == null);
        Replay.Save("open calculator", Replay.Keep("open calculator", [open]));
        Check("saved and found", Replay.Find("Eychi open calculator")?.Count == 1);
        Replay.Save("open calculator", null);
        Directory.CreateDirectory(Paths.DataFolder);
        var keyFile = Path.Combine(Paths.DataFolder, "deepseek.key");
        File.WriteAllText(keyFile, "ECHO is off.");
        Check("junk key file is ignored", DeepSeek.Key() == "test-key");
        File.Delete(keyFile);
        Check("forgotten", Replay.Find("open calculator") == null);
    }
}
