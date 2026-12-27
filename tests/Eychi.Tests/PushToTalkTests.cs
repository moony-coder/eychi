using Eychi.Services;

static class PushToTalkTests
{
    public static void Run()
    {
        Console.WriteLine("== push to talk");
        Check(VoiceBrain.IsJunk(""), "silence is junk");
        Check(VoiceBrain.IsJunk("H."), "a stray sound is junk");
        Check(VoiceBrain.IsJunk("Thank you for watching!"), "recogniser invention is junk");
        Check(!VoiceBrain.IsJunk("Telegram"), "one deliberate word is a command");
        Check(!VoiceBrain.IsJunk("Stop."), "stop is a command");

        var p = Path.GetTempFileName();
        try
        {
            File.WriteAllText(p, "open in Word");
            using var writer = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            Check(DocReader.ReadShared(p).Length == 12, "a file another program has open can be read");
        }
        finally { File.Delete(p); }
    }

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name);
        if (!ok) Environment.Exit(1);
    }
}
