using System.Text.Json.Nodes;
using Eychi.Services;

static class BoardTests
{
    static void Check(string name, bool ok)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}");
        if (!ok) Environment.ExitCode = 1;
    }

    /// <summary>A fake AI: streams the script in small pieces, optionally waiting first.</summary>
    sealed class Fake
    {
        public readonly List<string> Asked = new();
        public Func<string, string> Script = _ => "none";
        public TaskCompletionSource? Hold;
        public async Task<DeepSeek.Reply> Ask(JsonObject payload, Action<string> onDelta, Action onReset, CancellationToken ct)
        {
            var user = payload["messages"]![1]!["content"]!.GetValue<string>();
            var said = user[(user.IndexOf("SAID NOW:\n", StringComparison.Ordinal) + 10)..];
            lock (Asked) Asked.Add(said);
            if (Hold != null) await Hold.Task.WaitAsync(ct);
            var s = Script(said);
            for (int i = 0; i < s.Length; i += 7) { ct.ThrowIfCancellationRequested(); onDelta(s.Substring(i, Math.Min(7, s.Length - i))); await Task.Yield(); }
            return new(new JsonObject { ["role"] = "assistant", ["content"] = s }, null, null);
        }
    }

    public static async Task Run()
    {
        // maths
        Check("expr: 2x+1", MathExpr.Compile("2x+1")!(3) == 7);
        Check("expr: powers and minus", MathExpr.Compile("-x^2 + 4")!(3) == -5);
        Check("expr: functions", Math.Abs(MathExpr.Compile("y = 2sin(pi/2) + sqrt(x)")!(9) - 5) < 1e-9);
        Check("expr: code is refused", MathExpr.Compile("system(1)") == null && MathExpr.Compile("x;x") == null && MathExpr.Compile(new string('(', 70)) == null);

        // geometry
        Check("pt: ToString does not recurse into Unit", new Pt(3, 4).ToString() == "3,4" && new Pt(0, 0).Unit == new Pt(0, 0));
        var s = BoardScript.Apply(BoardState.Empty, "triangle t1 right a=3 b=4");
        var t = s.Find("t1")!;
        double Len(string part) { var p = t.Prims.First(x => x.Part == part && x.Text == null); return (p.Points[1] - p.Points[0]).Length; }
        Check("triangle: sides are really 3:4:5", Math.Abs(Len("a") / Len("c") - 0.6) < 1e-9 && Math.Abs(Len("b") / Len("c") - 0.8) < 1e-9);
        Check("triangle: hypotenuse computed", t.Prims.Any(p => p.Part == "c" && p.Text == "5"));
        Check("triangle: impossible sides draw nothing", BoardScript.Apply(BoardState.Empty, "triangle t sides a=1 b=2 c=9").Objects.Count == 0);
        Check("script: half a line draws nothing", BoardScript.Apply(BoardState.Empty, "box b \"Fotosin").Objects.Count == 0);
        Check("script: junk ignored", BoardScript.ApplyAll(BoardState.Empty, "```\nnone\nplease draw\nplot nope \"x\"").Objects.Count == 0);

        var many = BoardScript.ApplyAll(BoardState.Empty, "triangle a right\ncircle b\nrect c w=4 h=2");
        var areas = many.Objects.Select(o => o.Area).ToArray();
        Check("layout: nothing overlaps", areas.SelectMany((x, i) => areas.Skip(i + 1).Select(x.Overlaps)).All(o => !o));
        Check("layout: everything on the sheet", many.Objects.SelectMany(o => o.Prims).SelectMany(p => p.Points).All(p => p.X is >= 0 and <= 1600 && p.Y is >= 0 and <= 900));
        var full = BoardState.Empty;
        for (int i = 0; i < 14; i++) full = BoardScript.Apply(full, $"circle c{i}");
        Check("layout: a full sheet starts a new one", full.Page > 1 && full.Objects.Count > 0);

        var g = BoardScript.ApplyAll(BoardState.Empty, "axes g x=-5..5 y=-5..5\nplot g \"1/x\"\npoint g x=1 y=1 \"A\"");
        Check("plot: 1/x is two branches, not joined", g.Find("g")!.Prims.Count(p => p.Part == "plot1" && p.Text == null) == 2);
        var line = BoardScript.ApplyAll(BoardState.Empty, "axes g\nplot g \"x\"").Find("g")!.Prims.First(p => p.Part == "plot1");
        Check("plot: y=x has equal scaled slope", Math.Abs((line.Points[^1].Y - line.Points[0].Y) / (line.Points[^1].X - line.Points[0].X) + 520.0 / 560) < 1e-6);
        var d = BoardScript.ApplyAll(BoardState.Empty, "box a \"Suv\"\nbox b \"Bug‘\" right_of=a\narrow a b \"isiydi\"");
        Check("diagram: box to the right, arrow drawn", d.Find("b")!.Area.X > d.Find("a")!.Area.Right && d.Find("a>b") != null);
        Check("diagram: erasing a box erases its arrow", BoardScript.Apply(d, "erase a").Objects.Count == 1);
        Check("highlight: one part", BoardScript.Apply(s, "highlight t1 c").Find("t1")!.Prims.Where(p => p.Highlight).All(p => p.Part == "c"));

        // instant commands
        Check("instant: triangle in the new alphabet", LessonSession.Instant("Tö‘ğri burçakli uçburçak çiz.")?.StartsWith("triangle") == true);
        Check("instant: with numbers", LessonSession.Instant("To‘g‘ri burchakli uchburchak 6 va 8 chiz")?.EndsWith("right a=6 b=8") == true);
        Check("instant: undo and clear", LessonSession.Instant("Ortga qaytar.") == "undo" && LessonSession.Instant("Doskani tozala") == "clear");
        Check("instant: lecture talk is not a command", LessonSession.Instant("Bugun biz doskani tozalash haqida gapirmaymiz") == null);

        Check("start words", LessonSession.IsStart("Doskani oçgin.") && LessonSession.IsStart("Doskani oç."));
        Check("start words: a task is not a lesson", !LessonSession.IsStart("Telegramni och"));

        var voice = new VoiceBrain { Lesson = true, Session = true };
        var got = new List<string>(); bool stopped = false;
        voice.Command += (c, _) => got.Add(c); voice.StopRequested += () => stopped = true;
        int seq = voice.BeginPhrase();
        voice.OnPartial(seq, "Chrome och", 400); voice.OnPartial(seq, "Chrome och", 400);
        Check("voice: no PC command starts early in a lesson", got.Count == 0);
        voice.OnFinal(seq, "bekor qil");
        Check("voice: every sentence reaches the board, stop words too", got.SequenceEqual(["bekor qil"]) && !stopped);

        // session
        var ai = new Fake { Script = _ => "title \"Pifagor\"\ntriangle t right a=3 b=4\n" };
        var shown = new List<(int Objects, bool Preview)>();
        var lesson = new LessonSession(ai.Ask);
        lesson.Changed += (b, preview) => { lock (shown) shown.Add((b.Objects.Count, preview)); };
        lesson.OnFinal("Pifagor teoremasini ko‘ramiz"); await lesson.Idle;
        Check("session: sentence is drawn", lesson.Board.Objects.Count == 1 && lesson.Board.Title == "Pifagor");
        lesson.OnFinal("ortga qaytar");
        Check("session: one undo removes the whole sentence", lesson.Board.Objects.Count == 0 && lesson.Board.Title == "");

        // preview while speaking, right guess
        ai.Script = _ => "circle c1\n"; ai.Asked.Clear(); shown.Clear();
        lesson.OnPartial("aylana haqida gaplashamiz"); lesson.OnPartial("aylana haqida gaplashamiz");
        for (int i = 0; i < 200 && !shown.Any(x => x.Preview); i++) await Task.Delay(5);
        Check("guess: preview appears before the sentence ends", shown.Any(x => x.Preview) && lesson.Board.Objects.Count == 0);
        lesson.OnFinal("Aylana haqida gaplashamiz."); await lesson.Idle;
        Check("guess: kept without a second request", lesson.Board.Objects.Count == 1 && ai.Asked.Count == 1);

        // wrong guess
        ai.Script = said => said.Contains("kvadrat") ? "rect r w=2 h=2\n" : "circle wrong\n"; ai.Asked.Clear();
        lesson.OnPartial("endi boshqa shakl"); lesson.OnPartial("endi boshqa shakl");
        lesson.OnFinal("endi boshqa shakl kvadrat"); await lesson.Idle;
        Check("guess: wrong one is thrown away", lesson.Board.Find("wrong") == null && lesson.Board.Find("r") != null);

        // clearing while the AI is still drawing
        ai.Hold = new(); ai.Script = _ => "circle late\n";
        lesson.OnFinal("yana bitta aylana kerak bizga");
        lesson.OnFinal("tozala");
        ai.Hold.SetResult(); await lesson.Idle;
        Check("session: a late answer cannot undo a clear", lesson.Board.Objects.Count == 0);
        ai.Hold = null;

        // order
        ai.Script = said => said.StartsWith("birinchi") ? "box one \"1\"\n" : "box two \"2\" right_of=one\narrow one two\n";
        lesson.OnFinal("birinchi qadam shunday boladi"); lesson.OnFinal("ikkinchi qadam shunday boladi"); await lesson.Idle;
        Check("session: sentences are drawn in order", lesson.Board.Find("one>two") != null);

        var broke = new LessonSession(ai.Ask, () => true); ai.Asked.Clear();
        broke.OnFinal("limit tugaganda ham so‘rov ketmasin"); await broke.Idle;
        Check("budget: no request over the limit", ai.Asked.Count == 0);

        // a busy board sends what piled up as ONE request, ignores noise, and always says what happened
        var busy = new LessonSession(ai.Ask); var said = new List<string>();
        busy.Status += s => { lock (said) said.Add(s); };
        ai.Hold = new(); ai.Asked.Clear(); ai.Script = _ => "circle c9\n";
        busy.OnFinal("birinchi gapni aytaman"); busy.OnFinal("ikkinchi gapni aytaman"); busy.OnFinal("uchinchi gapni aytaman"); busy.OnFinal("a."); 
        ai.Hold.SetResult(); await busy.Idle; ai.Hold = null;
        Check("queue: sentences said while drawing go together, noise is dropped", ai.Asked.Count == 2);
        lock (said) Check("status: thinking is shown, then cleared", said.Contains(LessonSession.Thinking) && said[^1] == "");
        ai.Script = _ => "none\n"; busy.OnFinal("telegramni ochib ber iltimos"); await busy.Idle;
        lock (said) Check("status: a request that draws nothing says so", said[^1] == LessonSession.NothingToDraw);
        var stuck = new LessonSession(async (_, _, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return new DeepSeek.Reply(null, null, null); }) { AiLimit = TimeSpan.FromMilliseconds(50) };
        var last = ""; stuck.Status += s => last = s;
        stuck.OnFinal("javob kelmaydigan savol"); await stuck.Idle;
        Check("status: an AI that never answers is given up on", last == LessonSession.TooSlow);
        busy.Dispose(); stuck.Dispose();

        var p = LessonSession.Payload(BoardState.Empty, "salom", []);
        Check("safety: lesson mode gives the AI no tools", p["tools"] == null);
        lesson.Dispose(); broke.Dispose();
    }
}
