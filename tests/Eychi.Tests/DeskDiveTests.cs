using Eychi.Services;

static class DeskDiveTests
{
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) Environment.ExitCode = 1; }

    static ScreenFrame Picture(int dot = -1, int x = 0)
    {
        var p = new byte[1280 * 3 * 720];
        if (dot >= 0) for (int dy = 0; dy < 3; dy++) for (int dx = 0; dx < 9; dx++) p[(dot + dy) * 1280 * 3 + dot * 3 + dx] = 255;
        return ScreenFrame.FromBgr24(p, 1280, 720, 1280 * 3, (x, 0, 1920, 1080));
    }

    static void Feed(VoiceSegmenter s, int ms, short level, List<short[]> done)
    {
        var pcm = new short[VoiceSegmenter.SampleRate * ms / 1000];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(i % 2 == 0 ? level : -level);
        done.AddRange(s.Feed(pcm));
    }

    public static void Run()
    {
        Check("frame: identical pictures match", Picture().SameAs(Picture()));
        Check("frame: a 3x3 dot is a change", !Picture().SameAs(Picture(dot: 300)));
        Check("frame: another region is a change", !Picture().SameAs(Picture(x: 5)));

        var ctx = new ToolContext { Gate = null!, OutputFolder = ".", Ct = default };
        Check("frame: first picture is sent", ctx.OfferScreenshot("a", Picture()));
        ctx.ShownFrame = ctx.PendingFrame; ctx.PendingImage = null;
        Check("frame: same screen is not sent again", !ctx.OfferScreenshot("b", Picture()) && ctx.PendingImage == null);
        Check("frame: changed screen is sent", ctx.OfferScreenshot("c", Picture(dot: 300)));
        Check("frame: a newer picture replaces a waiting one", ctx.OfferScreenshot("d", Picture()) && ctx.PendingImage == "d");

        var seg = new VoiceSegmenter { EndSilenceMs = 850 };
        var done = new List<short[]>();
        Feed(seg, 600, 20, done); Feed(seg, 600, 6000, done); Feed(seg, 300, 20, done);
        var early = seg.TakeEarly();
        Check("early: offered once during the pause", early != null && seg.TakeEarly() == null && done.Count == 0);
        Feed(seg, 900, 20, done);
        Check("early: kept when the pause was the end", done.Count == 1 && ReferenceEquals(seg.EarlyFor(done[0]), early));

        done.Clear(); Feed(seg, 600, 6000, done); Feed(seg, 300, 20, done);
        var stale = seg.TakeEarly();
        Feed(seg, 300, 6000, done); Feed(seg, 1000, 20, done);
        Check("early: retracted when speech resumed", stale != null && done.Count == 1 && !ReferenceEquals(seg.EarlyFor(done[0]), stale));
    }
}
