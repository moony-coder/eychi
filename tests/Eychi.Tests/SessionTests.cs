using Eychi.Services;

static class SessionTests
{
    public static void Run()
    {
        var got = new List<string>();
        int stops = 0; bool busy = false;
        var b = new VoiceBrain { IsBusy = () => busy, Session = true, EarlyAct = false };
        b.Command += (c, _) => got.Add(c);
        b.StopRequested += () => stops++;
        void Say(string t) => b.OnFinal(b.BeginPhrase(), t);

        Say("Chrome'ni och"); Say("Eychi, Word'ni och");
        Check("session: commands run without the name", got.SequenceEqual(new[] { "Chrome'ni och", "Word'ni och" }));
        Say("stop");
        Check("session: stop while idle is not a command", got.Count == 2 && stops == 0);
        busy = true; Say("bugun havo issiq"); Say("to'xta");
        Check("session: while busy, stop works and room talk is ignored", got.Count == 2 && stops == 1);
        busy = false; b.Session = false; Say("Chrome'ni och");
        Check("session over: the name is needed again", got.Count == 2);
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) Environment.ExitCode = 1;
    }
}
