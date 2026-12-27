using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi.Services;

static class Stage63Tests
{
    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }

        // ---- 1. Board diagrams (flow, timeline, cycle, map, molecule) ----
        {
            var flow = BoardScript.Apply(BoardState.Empty, "diagram f1 kind=flow \"Start|Process|End\"");
            Check("board diagram flow: 3 boxes + 2 arrows", flow.Objects.Count(o => o.Kind == "box") == 3 && flow.Objects.Count(o => o.Kind == "arrow") == 2);

            var cycle = BoardScript.Apply(BoardState.Empty, "diagram c1 kind=cycle \"Bug'lanish|Kondensatsiya|Yog'in\"");
            Check("board diagram cycle: 3 boxes + 3 arrows", cycle.Objects.Count(o => o.Kind == "box") == 3 && cycle.Objects.Count(o => o.Kind == "arrow") == 3);

            var map = BoardScript.Apply(BoardState.Empty, "diagram m1 kind=map \"Geografiya|Okean|Qit'a|Tog'|Daryo\"");
            Check("board diagram map: 5 boxes + 4 arrows", map.Objects.Count(o => o.Kind == "box") == 5 && map.Objects.Count(o => o.Kind == "arrow") == 4);

            var mol = BoardScript.Apply(BoardState.Empty, "diagram mol kind=molecule \"O|H|H\"");
            var bonds = mol.Objects.Where(o => o.Kind == "arrow").ToList();
            Check("board diagram molecule: bonds have no arrow head", bonds.Count == 2 && bonds.All(b => b.Prims.Count == 1));

            // Phase 5: science, geography and language exercises
            var layers = BoardScript.Apply(BoardState.Empty, "layers earth \"Yadro|Mantiya|Qobiq\"");
            Check("board layers: concentric rings + labels", layers.Objects.Count == 1 && layers.Objects[0].Kind == "layers" && layers.Objects[0].Prims.Count(p => p.Text != null) == 3);

            var compass = BoardScript.Apply(BoardState.Empty, "compass geo1");
            Check("board compass: N/S/E/W labels", compass.Objects.Count == 1 && compass.Objects[0].Kind == "compass" && compass.Objects[0].Prims.Count(p => p.Text != null) == 4);

            var match = BoardScript.Apply(BoardState.Empty, "match voc1 \"book=kitob|water=suv|sun=quyosh\"");
            Check("board match: 3 left + 3 right boxes", match.Objects.Count(o => o.Id.StartsWith("voc1L")) == 3 && match.Objects.Count(o => o.Id.StartsWith("voc1R")) == 3);
            Check("board match: right column rotated (not trivially aligned)", match.Find("voc1R1")!.Info.Contains("suv"));

            var blank = BoardScript.Apply(BoardState.Empty, "blank ex1 \"She ___ to school every day.\" words=\"go|goes|going\"");
            Check("board blank: sentence + word bank", blank.Objects.Count == 1 && blank.Objects[0].Prims.Any(p => p.Part == "bank" && p.Text!.Contains("goes")));
        }

        // ---- 2. run_plan: scheduling, dependency failure isolation, parallel reads, skip already done ----
        {
            var reg = new ToolRegistry();
            var log = new List<string>();
            reg.Add(new ToolDef("read_file", "mock read", Arg.Schema("""{"type":"object","properties":{"path":{"type":"string"}}}"""), _ => "read", async (a, _) =>
            {
                var p = a.Str("path");
                log.Add("start:" + p);
                await Task.Delay(30);
                log.Add("end:" + p);
                return "CONTENT:" + p;
            }));
            reg.Add(new ToolDef("write_mock", "mock write", Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"},"fail":{"type":"boolean"}}}"""), _ => "write", (a, _) =>
            {
                var n = a.Str("name");
                log.Add("write:" + n);
                return Task.FromResult(a.Bool("fail") ? "ERROR: disk full" : "OK. Wrote " + n);
            }));
            PlanRunner.Register(reg);
            var ctx = new ToolContext { Gate = new AllowAll(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None };

            var planJson = """
            {"steps":[
              {"id":"r1","tool":"read_file","args":"{\"path\":\"a.txt\"}","expect":"CONTENT:a.txt"},
              {"id":"r2","tool":"read_file","args":"{\"path\":\"b.txt\"}","expect":"CONTENT:b.txt"},
              {"id":"w1","tool":"write_mock","args":"{\"name\":\"ok.txt\"}","after":["r1","r2"],"expect":"OK"},
              {"id":"w2","tool":"write_mock","args":"{\"name\":\"bad.txt\",\"fail\":true}","after":["w1"]},
              {"id":"w3","tool":"write_mock","args":"{\"name\":\"blocked.txt\"}","after":["w2"]},
              {"id":"w4","tool":"write_mock","args":"{\"name\":\"free.txt\"}","after":["w1"]}
            ]}
            """;
            using var doc = JsonDocument.Parse(planJson);
            var res = await ToolRunner.Run(reg.Find("run_plan")!, doc.RootElement.Clone(), ctx);
            Check("run_plan: partial failure reports incomplete", res.StartsWith("ERROR: the plan is incomplete"));
            Check("run_plan: blocked step did not run", !log.Contains("write:blocked.txt") && res.Contains("Not run: w3"));
            Check("run_plan: independent step after w1 still ran", log.Contains("write:free.txt"));
            Check("run_plan: parallel reads started together", log.IndexOf("start:b.txt") < log.IndexOf("end:a.txt"));

            // Progress notes enqueued
            var notes = new List<string>();
            while (ctx.Notes.TryDequeue(out var n)) notes.Add(n);
            Check("run_plan: enqueues progress notes", notes.Any(n => n.StartsWith("r1:")) && notes.Any(n => n.StartsWith("w1:")));

            // Re-running corrected plan skips already completed write
            log.Clear();
            var retryJson = """
            {"steps":[
              {"id":"w1","tool":"write_mock","args":"{\"name\":\"ok.txt\"}","expect":"OK"},
              {"id":"w2","tool":"write_mock","args":"{\"name\":\"bad.txt\",\"fail\":false}","after":["w1"],"expect":"OK"}
            ]}
            """;
            using var doc2 = JsonDocument.Parse(retryJson);
            var res2 = await ToolRunner.Run(reg.Find("run_plan")!, doc2.RootElement.Clone(), ctx);
            Check("run_plan: corrected plan finishes cleanly", res2.StartsWith("OK. Plan finished"));
            Check("run_plan: already-done write is not repeated", !log.Contains("write:ok.txt") && log.Contains("write:bad.txt"));
        }

        // ---- 3. Batch progress + redirect pause + web steps stale-id guard ----
        {
            var reg = new ToolRegistry();
            int clicks = 0;
            reg.Add(new ToolDef("web_page_type", "type", Arg.Schema("""{"type":"object","properties":{"id":{"type":"integer"},"text":{"type":"string"},"enter":{"type":"boolean"}}}"""), a => "type " + a.Int("id", 0, 0, int.MaxValue), (_, _) => Task.FromResult("[ok] type")));
            reg.Add(new ToolDef("web_page_click", "click", Arg.Schema("""{"type":"object","properties":{"id":{"type":"integer"}}}"""), a => "click " + a.Int("id", 0, 0, int.MaxValue), (_, _) => { clicks++; return Task.FromResult("[ok] click"); }));
            BatchTools.Register(reg);

            // Two types then one click: allowed in one batch
            var ctx = new ToolContext { Gate = new AllowAll(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None };
            using (var d = JsonDocument.Parse("""{"actions":[{"tool":"web_page_type","id":1,"text":"a"},{"tool":"web_page_type","id":2,"text":"b"},{"tool":"web_page_click","id":3}]}"""))
            {
                var r = await ToolRunner.Run(reg.Find("batch")!, d.RootElement.Clone(), ctx);
                Check("batch: web type + type + click succeeds in one call", r.StartsWith("OK. Batch finished") && clicks == 1);
                var notes = new List<string>();
                while (ctx.Notes.TryDequeue(out var n)) notes.Add(n);
                Check("batch: progress notes report 1/3, 2/3, 3/3", notes.Count == 3 && notes[0].StartsWith("1/3:") && notes[2].StartsWith("3/3:"));
            }

            // Click followed by id step: paused to prevent stale id click
            clicks = 0;
            using (var d = JsonDocument.Parse("""{"actions":[{"tool":"web_page_click","id":3},{"tool":"web_page_click","id":4}]}"""))
            {
                var r = await ToolRunner.Run(reg.Find("batch")!, d.RootElement.Clone(), ctx);
                Check("batch: id step after web click is paused", r.Contains("page may have changed") && clicks == 1);
            }

            // Redirect pauses batch before next step
            int step = 0;
            clicks = 0;
            var rCtx = new ToolContext { Gate = new AllowAll(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None, Redirected = () => step >= 1 };
            reg.Add(new ToolDef("wait", "wait", Arg.Schema("""{"type":"object","properties":{"seconds":{"type":"integer"}}}"""), _ => "wait", (_, _) => { step++; return Task.FromResult("OK."); }));
            using (var d = JsonDocument.Parse("""{"actions":[{"tool":"wait","seconds":1},{"tool":"wait","seconds":1}]}"""))
            {
                var r = await ToolRunner.Run(reg.Find("batch")!, d.RootElement.Clone(), rCtx);
                Check("batch: redirect pauses before step 2", r.Contains("new instructions") && step == 1);
            }
        }

        // ---- 4. AppRepository (app_skill): save, list, run, version change invalidates ----
        {
            var oldFp = AppRepository.Fingerprint;
            var tempDir = Path.Combine(Path.GetTempPath(), "eychi-skill-test-" + Guid.NewGuid().ToString("N"));
            var prevHome = Environment.GetEnvironmentVariable("EYCHI_HOME");
            try
            {
                string currentFp = "1.0|1000|2026-01-01";
                AppRepository.Fingerprint = app => app == "mockapp" ? currentFp : null;

                var reg = new ToolRegistry();
                reg.Add(new ToolDef("wait_for", "wait_for", Arg.Schema("""{"type":"object","properties":{"target":{"type":"string"}}}"""), _ => "wait", (_, _) => Task.FromResult("OK. Found")));
                BatchTools.Register(reg);
                AppRepository.Register(reg);

                var ctx = new ToolContext { Gate = new AllowAll(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None, Request = "test save" };
                using (var d = JsonDocument.Parse("""{"action":"save","app":"mockapp","name":"open_menu","actions":[{"tool":"wait_for","target":"File"}]}"""))
                {
                    var r = await ToolRunner.Run(reg.Find("app_skill")!, d.RootElement.Clone(), ctx);
                    Check("app_skill: save creates candidate", r.Contains("candidate"));
                }
                using (var d = JsonDocument.Parse("""{"action":"list","app":"mockapp"}"""))
                {
                    var r = await ToolRunner.Run(reg.Find("app_skill")!, d.RootElement.Clone(), ctx);
                    Check("app_skill: list shows candidate", r.Contains("open_menu: candidate"));
                }
                using (var d = JsonDocument.Parse("""{"action":"run","app":"mockapp","name":"open_menu"}"""))
                {
                    var r = await ToolRunner.Run(reg.Find("app_skill")!, d.RootElement.Clone(), ctx);
                    Check("app_skill: run verifies skill", r.StartsWith("OK. Batch finished"));
                }
                using (var d = JsonDocument.Parse("""{"action":"list","app":"mockapp"}"""))
                {
                    var r = await ToolRunner.Run(reg.Find("app_skill")!, d.RootElement.Clone(), ctx);
                    Check("app_skill: list shows verified on same version", r.Contains("open_menu: verified"));
                }
                currentFp = "2.0|2000|2026-06-01";
                using (var d = JsonDocument.Parse("""{"action":"list","app":"mockapp"}"""))
                {
                    var r = await ToolRunner.Run(reg.Find("app_skill")!, d.RootElement.Clone(), ctx);
                    Check("app_skill: list marks outdated when version changes", r.Contains("open_menu: outdated"));
                }
            }
            finally
            {
                AppRepository.Fingerprint = oldFp;
            }
        }

        // ---- 5. TeachingTools: lesson_pack, gradebook, progress_report ----
        {
            var outDir = Path.Combine(Path.GetTempPath(), "eychi-teach-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDir);
            var reg = new ToolRegistry();
            OfficeTools.Register(reg);
            TeachingTools.Register(reg);
            var ctx = new ToolContext { Gate = new AllowAll(), OutputFolder = outDir, Ct = CancellationToken.None };

            var gbJson = """
            {"title":"Test Gradebook","tasks":["Quiz 1","Quiz 2"],"max":[10,20],"students":[
              {"name":"Ali","marks":[8,16]},
              {"name":"Vali","marks":[10,20]}
            ]}
            """;
            using (var d = JsonDocument.Parse(gbJson))
            {
                var r = await ToolRunner.Run(reg.Find("gradebook")!, d.RootElement.Clone(), ctx);
                Check("teaching: gradebook creates verified xlsx", r.StartsWith("OK.") && Directory.GetFiles(outDir, "*.xlsx").Length == 1);
            }

            var prJson = """
            {"title":"Test Progress","tests":["T1","T2","T3"],"students":[
              {"name":"Ali","percents":[60,70,85]},
              {"name":"Vali","percents":[75,80,90]}
            ]}
            """;
            using (var d = JsonDocument.Parse(prJson))
            {
                var r = await ToolRunner.Run(reg.Find("progress_report")!, d.RootElement.Clone(), ctx);
                Check("teaching: progress_report creates verified xlsx", r.StartsWith("OK.") && Directory.GetFiles(outDir, "*.xlsx").Length == 2);
            }

            var lpJson = """
            {"topic":"Water Cycle",
             "plan":[{"type":"heading","level":1,"text":"Objectives"},{"type":"paragraph","text":"Learn evaporation"}],
             "support":[{"type":"paragraph","text":"Match the words"}],
             "core":[{"type":"paragraph","text":"Explain each stage"}],
             "extension":[{"type":"paragraph","text":"Compare climates"}],
             "answers":[{"type":"paragraph","text":"Answer key"}]}
            """;
            using (var d = JsonDocument.Parse(lpJson))
            {
                var r = await ToolRunner.Run(reg.Find("lesson_pack")!, d.RootElement.Clone(), ctx);
                Check("teaching: lesson_pack creates 5 verified docx files", r.StartsWith("OK.") && Directory.GetFiles(outDir, "*.docx").Length == 5);
            }
            try { Directory.Delete(outDir, true); } catch { }
        }

        // ---- 6. Real-voice regressions from 2026-12-22 mic test (whiteboard/Store bug, wake stripping, ASR typos) ----
        {
            Check("voice regression: 'Eyçi doskani oç.' opens Eychi board", LessonSession.IsStart("Eyçi doskani oç."));
            Check("voice regression: 'Whiteboardni och' opens Eychi board", LessonSession.IsStart("Whiteboardni och"));
            Check("voice regression: 'Microsoft Whiteboardni och' is NOT hijacked", !LessonSession.IsStart("Microsoft Whiteboardni och"));
            Check("voice regression: 'Doska.' opens board and is not noise", LessonSession.IsStart("Doska.") && !VoiceBrain.IsNoise("Doska."));
            Check("voice regression: 'H.' is treated as noise", VoiceBrain.IsNoise("H."));
            var vol = WakeWord.Detect("Eyçi ovozni kötar.");
            Check("voice regression: 'Eyçi ovozni kötar.' hits instant set_volume +15", vol.Heard && (FastPath.TryMatch(vol.Command) is { } vp && vp.Main.Tool == "set_volume" && vp.Main.ArgsJson.Contains("\"delta\":15")));
            Check("voice regression: 'calkulatorni oç.' hits instant Calculator", FastPath.TryMatch("calkulatorni oç.")?.Main.ArgsJson.Contains("Calculator") ?? false);
            Check("voice regression: prompt warns against ms-whiteboard://", Prompt.System(new JsonObject()).Contains("ms-whiteboard://"));
            var etiChrome = WakeWord.Detect("Eti xrome noç.");
            Check("voice regression: 'Eti xrome noç.' hits instant Chrome", etiChrome.Heard && (FastPath.TryMatch(etiChrome.Command)?.Main.ArgsJson.Contains("Chrome") ?? false));
            Check("voice regression: 'Eti stop.' and 'H stop.' stop running task", WakeWord.IsStop("Eti stop.") && WakeWord.IsStop("H stop."));
            Check("voice regression: 'Eyçi, yer qatlamlari diagrammasini çiz.' routes to board", LessonSession.IsDrawRequest("Eyçi, yer qatlamlari diagrammasini çiz."));
            var mute0 = WakeWord.Detect("Eçi ovozni pasaytir nol foizga.");
            Check("voice regression: 'Eçi ovozni pasaytir nol foizga.' hits instant mute", mute0.Heard && (FastPath.TryMatch(mute0.Command)?.Main.ArgsJson.Contains("\"level\":0") ?? false));
        }

        // ---- 7. Part 17: Teacher mode onboarding role and 3 primary front actions ----
        {
            Check("p17: front actions are exactly Check papers, Fill journal, Make materials",
                TeacherKit.FrontActions.Length == 3
                && TeacherKit.FrontActions.Select(a => a.Id).SequenceEqual(["check_papers", "fill_journal", "make_materials"])
                && !TeacherKit.FrontActions.Any(a => a.Title.Contains("Taymer") || a.Title.Contains("Jamoalar")));
            Check("p17: prompts forbid guessing unclear answers and forbid pressing Save",
                TeacherKit.CheckPapersPrompt("").Contains("taxmin qilma") && TeacherKit.FillJournalPrompt("").Contains("bosma"));
            var s = new AppSettings { UserRole = "teacher" };
            var g = new AppSettings { UserRole = "general" };
            Check("p17: AppSettings.IsTeacher reflects onboarding answer", s.IsTeacher && !g.IsTeacher && !new AppSettings().IsTeacher);
        }
    }

    private sealed class AllowAll : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
}
