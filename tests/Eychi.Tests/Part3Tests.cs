using System.Text.Json.Nodes;
using Eychi.Services;

public static class Part3Tests
{
    static int _bad;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) _bad++; }

    public static void Run()
    {
        var brain = new VoiceBrain { Session = true };
        var busy = false; var got = new List<string>(); var steered = new List<string>();
        brain.IsBusy = () => busy;
        brain.Command += (c, _) => got.Add(c);
        brain.Steer += s => steered.Add(s);

        int seq = brain.BeginPhrase();
        brain.OnPartial(seq, "open youtube", 0); brain.OnPartial(seq, "open youtube", 0);
        Check("voice: early command fires", got.SequenceEqual(["open youtube"]));
        busy = true;
        brain.OnFinal(seq, "open youtube and write Ronaldo");
        Check("voice: words after an early command are kept", steered.SequenceEqual(["write Ronaldo"]));

        seq = brain.BeginPhrase(); steered.Clear();
        brain.OnFinal(seq, "write hello to him");
        Check("voice: speech during a task without the name is ignored", steered.Count == 0);
        seq = brain.BeginPhrase(); brain.OnFinal(seq, "Eychi, write hello to him");
        seq = brain.BeginPhrase(); brain.OnFinal(seq, "Aka.");
        Check("voice: the name adds to a running task, noise is dropped", steered.SequenceEqual(["write hello to him"]));

        Check("tools: writing gets screen tools", ToolGroups.Pick("write down Ronaldo").Contains("screen"));
        Check("tools: separate browser not offered for YouTube", !ToolGroups.Pick("search Ronaldo on youtube").Contains("webpage"));
        Check("board: explain goes to the board", LessonSession.IsExplainRequest("explain photosynthesis") && LessonSession.IsExplainRequest("Fotosintezni tushuntirib ber"));
        Check("board: file or retry requests do not", !LessonSession.IsExplainRequest("explain this in an html file") && !LessonSession.IsExplainRequest("Tushunmadim, soddaroq tushuntir"));
        Check("pointing: what's this", TeacherAsk.Classify("what's this") == TeacherAsk.Kind.What);
        var home = Environment.GetEnvironmentVariable("EYCHI_HOME");
        Environment.SetEnvironmentVariable("EYCHI_HOME", Directory.CreateTempSubdirectory().FullName);
        try
        {
            Lessons.Learn([("screen_snapshot", "{}", "SNAPSHOT#1 window «Chat - MyApp (2)», 9 controls"), ("act", "{\"name\":\"Menu\"}", "OK"), ("press_keys", "{\"keys\":\"esc\"}", "OK"), ("act", "{\"name\":\"Find\"}", "OK")]);
            var learned = Lessons.For([new JsonObject { ["content"] = "open myapp" }]);
            Check("lessons: wrong click and the working one are remembered", learned.Contains("Menu") && learned.Contains("worked instead: click «Find»"));
            Check("lessons: not shown for other apps", Lessons.For([new JsonObject { ["content"] = "open Word" }]) == "");

            var tools = ToolRegistry.Standard();
            var ctx = new ToolContext { Gate = null!, OutputFolder = Paths.Output, Ct = default };
            string Job(string json) { using var d = System.Text.Json.JsonDocument.Parse(json); return tools.Find("job")!.Run(d.RootElement, ctx).Result; }
            Job("{\"action\":\"start\",\"how\":\"do it\",\"items\":[\"one\",\"two\"]}");
            Check("job: next item is given", Job("{\"action\":\"done\",\"n\":1}").Contains("NEXT #2: two") && JobStore.Left() == 1 && ctx.ItemsClosed == 1);
            Check("job: survives and finishes with failures listed", Job("{\"action\":\"fail\",\"n\":2,\"note\":\"no link\"}").Contains("FINISHED") && JobStore.Left() == 0);
        }
        finally { Environment.SetEnvironmentVariable("EYCHI_HOME", home); }
        var same = ("act", "{\"name\":\"Menu\"}", "OK");
        Check("loop: same control counted", AgentEngine.RepeatedStep([same, ("press_keys", "{}", "OK"), same, same]) == 3);
        if (_bad > 0) throw new Exception(_bad + " Part3 tests failed");
    }
}
