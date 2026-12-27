using Eychi.Services;

/// <summary>Tests for teacher workflows (Parts 18–20) using made-up student data only.</summary>
static class TeacherWorkflowTests
{
    sealed class YesGate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    public static void Run()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "teacher-wf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            // Part 18: Check papers (30 made-up students)
            var key = PaperChecker.ParseAnswerKey("1. A\n2) B\n3: C\n4-D\n5 A");
            Check(key.Count == 5 && key[1] == "A" && key[5] == "A", "p18: parses answer key formats");

            var grades = new List<StudentGrade>();
            // 27 clean papers (everyone misses Q2 so Q2 leads mistake analysis)
            for (int i = 1; i <= 27; i++)
                grades.Add(PaperChecker.Grade($"TestStudent {i:00}", key, "1. A\n2. C\n3. C\n4. D\n5. A"));
            // 3 deliberately unclear/ambiguous/duplicate/blank papers — must NEVER be guessed
            var unclear1 = PaperChecker.Grade("TestStudent 28", key, "1. A\n2. B [? unclear]\n3. C\n4. D\n5. A");
            var unclear2 = PaperChecker.Grade("TestStudent 29", key, "1. A\n2. A, B\n3. C\n4. blank\n5. AB");
            var unclear3 = PaperChecker.Grade("TestStudent 30", key, "1. A\n1. B\n2. B\n3. C\n4. D\n5. ?");
            grades.AddRange([unclear1, unclear2, unclear3]);

            Check(unclear1.NeedsReview && unclear1.Unclear == 1 && unclear1.Wrong == 0 && unclear1.FlaggedQuestions.SequenceEqual([2]), "p18 safety: OCR [? unclear] is flagged, never guessed right or wrong");
            Check(unclear2.NeedsReview && unclear2.Unclear == 2 && unclear2.Blank == 1 && unclear2.FlaggedQuestions.SequenceEqual([2, 4, 5]), "p18 safety: double-mark, AB, and blank are all flagged");
            Check(unclear3.NeedsReview && unclear3.Unclear == 2 && unclear3.FlaggedQuestions.SequenceEqual([1, 5]), "p18 safety: duplicate question line and '?' are flagged");
            Check(grades.Count == 30 && grades.Take(27).All(g => !g.NeedsReview && g.Correct == 4 && g.Wrong == 1 && g.Percent == 80.0), "p18: 27 clean papers scored accurately");

            var mistakes = PaperChecker.AnalyzeMistakes(key, grades);
            Check(mistakes[0].Number == 2 && mistakes[0].WrongCount == 27 && mistakes[0].UnclearCount == 2 && mistakes[0].GradedClearCount == 28 && mistakes[0].MissRatePercent == 96.4, "p18: mistake analysis ignores unclear answers when calculating miss rate");

            var xlsx = PaperChecker.SaveGradebook(Path.Combine(dir, "grades.xlsx"), "Mock Test", key, grades);
            var xlsxCheck = FileVerifier.Inspect(xlsx);
            Check(xlsxCheck.Ok && xlsxCheck.Sheets == 2 && FileVerifier.ContainsText(xlsxCheck, "NEEDS REVIEW") && FileVerifier.ContainsText(xlsxCheck, "TestStudent 30"), "p18: Excel gradebook verified with Results + Mistake Analysis + NEEDS REVIEW");

            var practice = PaperChecker.SavePracticeSheet(Path.Combine(dir, "practice.docx"), "Mashq varaqasi", mistakes);
            var pracCheck = FileVerifier.Inspect(practice);
            Check(pracCheck.Ok && pracCheck.PageBreaks >= 1 && FileVerifier.ContainsText(pracCheck, "Savol #2"), "p18: practice sheet targets weakest question with separate answer key page");

            bool keyErr = false;
            try { PaperChecker.ParseAnswerKey("1. A\n1. B"); } catch (ToolException) { keyErr = true; }
            Check(keyErr, "p18 negative: duplicate question in answer key rejected");

            // Part 19: Fill eMaktab (30 made-up students, preview, strict mismatch refusal, never presses Save)
            var roster30 = Enumerable.Range(1, 30).Select(i => $"O‘quvchi Demo {i:00}").ToList();
            var excel30 = roster30.Select((name, idx) => new JournalGrade(name.Replace('‘', '\''), ((idx % 4) + 2).ToString(), (idx % 4) + 2)).ToList();
            var cleanVal = EmaktabBridge.ValidateAndMatch(excel30, roster30);
            Check(cleanVal.CanFill && cleanVal.Matched.Count == 30 && cleanVal.Issues.Count == 0, "p19: 30 grades match exactly across Uzbek apostrophe variants");

            bool denied = false;
            try { EmaktabBridge.BuildFillPlan(cleanVal, teacherApproved: false); } catch (DeniedException) { denied = true; }
            Check(denied, "p19 safety: refuses to build fill plan without teacher approval");

            var fillPlan = EmaktabBridge.BuildFillPlan(cleanVal, teacherApproved: true);
            Check(fillPlan.Entries.Count == 30 && !fillPlan.PressSave && fillPlan.HandoffNote.Contains("press Save yourself"), "p19 safety: fill plan has 30 exact entries and NEVER presses Save");

            var badExcel = excel30.ToList();
            badExcel[0] = new JournalGrade("Unknown Person", "5", 5);
            badExcel[1] = new JournalGrade(roster30[1], "6", 6);
            badExcel.Add(new JournalGrade(roster30[2], "4", 4));
            var badVal = EmaktabBridge.ValidateAndMatch(badExcel, roster30);
            Check(!badVal.CanFill && badVal.Issues.Any(i => i.Contains("Not found")) && badVal.Issues.Any(i => i.Contains("Invalid grade")) && badVal.Issues.Any(i => i.Contains("Duplicate")), "p19 negative: catches missing, out-of-range, and duplicate students");
            var preview = EmaktabBridge.BuildPreview(badVal);
            Check(preview.Contains("Terms of Service") && preview.Contains("Save will NOT be pressed"), "p19: preview shows ToS reminder and manual-save notice");

            // Round-trip reading Excel file via EmaktabBridge.ReadExcelGrades
            var emXlsx = Path.Combine(dir, "emaktab_30.xlsx");
            Xlsx.Save(emXlsx, [new SheetData("5-A", ["Student", "Grade"], excel30.Select(e => new[] { System.Text.Json.JsonSerializer.SerializeToElement(e.StudentName), System.Text.Json.JsonSerializer.SerializeToElement(e.Grade!.Value) }).ToArray())]);
            var readBack = EmaktabBridge.ReadExcelGrades(emXlsx);
            Check(readBack.Count == 30 && EmaktabBridge.ValidateAndMatch(readBack, roster30).CanFill, "p19: reads 30 grades cleanly from real .xlsx and validates 100% match");

            var book = Path.Combine(dir, "gradebook.xlsx");
            static System.Text.Json.JsonElement V(object o) => System.Text.Json.JsonSerializer.SerializeToElement(o);
            Xlsx.Save(book, [new SheetData("Results", ["Student", "Correct", "Wrong"], [[V("Ali"), V(4), V(1)]])]);
            bool refused = false; try { EmaktabBridge.ReadExcelGrades(book); } catch (ToolException) { refused = true; }
            Check(refused, "p19 safety: a count of correct answers is never taken as a grade");
            book = Path.Combine(dir, "gradebook2.xlsx");
            Xlsx.Save(book, [new SheetData("5-A", ["Student", "Correct", "Baho"], [[V("Ali"), V(4), V(5)]]), new SheetData("Analysis", ["Question", "Key"], [[V(1), V("A")]])]);
            var read = EmaktabBridge.ReadExcelGrades(book);
            Check(read.Count == 1 && read[0].Grade == 5, "p19: finds the Baho column and ignores other sheets");
            var fixedOrder = ParentAndExam.GenerateVariants([new McqItem("q", ["bir", "ikki", "A va B", "Hech biri"], 2)], 4);
            Check(fixedOrder.All(v => v.Items[0].CorrectLetter == "C"), "p20: options that point at other options keep their places");

            // the tools behind the teacher buttons, run the way the AI runs them
            var tools = ToolRegistry.Standard();
            var tctx = new ToolContext { Gate = new YesGate(), OutputFolder = dir, Ct = default };
            string Run1(string tool, object args) => ToolRunner.Run(tools.Find(tool)!, System.Text.Json.JsonSerializer.SerializeToElement(args), tctx).GetAwaiter().GetResult();
            var graded = Run1("check_tests", new { title = "Kasrlar", key = "1.A, 2.B, 3.C", scale = new[] { 86, 66, 46 },
                students = new[] { new { name = "Ali", answers = "1.A, 2.B, 3.C" }, new { name = "Vali", answers = "1.A, 2.?, 3.C" } } });
            var made1 = tctx.Created.Select(c => c.Path).FirstOrDefault(p => p.EndsWith(".xlsx"));
            Check(graded.Contains("Ali: 3/3") && graded.Contains("CHECK questions 2") && made1 != null, "tool check_tests: grades, flags and saves (" + graded[..Math.Min(80, graded.Length)] + ")");
            var rowsOut = EmaktabBridge.ReadExcelGrades(made1!);
            Check(rowsOut.Count == 2 && rowsOut[0].Grade == 5 && rowsOut[1].Grade == null, "tool check_tests -> journal: a sure paper has a mark, an unsure one has none");
            var blocked = Run1("journal_preview", new { excel = made1 });
            Check(blocked.Contains("NOT READY") && tctx.NoSave, "tool journal_preview: a missing mark blocks filling");
            var exam = Run1("make_exam", new { title = "Nazorat", variants = 2, questions = new[] { new { question = "2+2?", options = new[] { "3", "4" }, correct = "B" } } });
            Check(exam.StartsWith("OK.") && tctx.Created.Any(c => c.Path.EndsWith(".docx") && c.Path.Contains("Nazorat")), "tool make_exam: writes a verified Word file");
            Check(ActionChecks.BlocksSave("Saqlash", "eMaktab — jurnal", false) && ActionChecks.BlocksSave("Сохранить", "x", true) && !ActionChecks.BlocksSave("Save", "Notepad", false),
                "Save is left to the teacher in the journal, and works elsewhere");
            Check(ToolGroups.Pick(TeacherKit.CheckPapersPrompt("")).Contains("teach") && ToolGroups.Pick(TeacherKit.FillJournalPrompt("")).Contains("teach")
                && ToolGroups.Pick(TeacherKit.MakeMaterialsPrompt("kasrlar")).Contains("teach"), "each teacher button gets the teacher tools");

            // Part 20: parent Telegram message drafts + shuffled mock-exam variants with exact answer keys
            var batch = ParentAndExam.DraftParentMessages("5-sinf matematika", [grades[0], unclear1], ["Kasrlar"]);
            Check(batch.RequiresApproval && !batch.AutoSend && batch.Drafts.All(d => d.RequiresApproval && !d.AutoSend), "p20 safety: parent drafts require approval and never auto-send");
            Check(batch.Drafts[0].Text.Contains("TestStudent 01") && batch.Drafts[0].Text.Contains("Kasrlar") && batch.Drafts[0].Text.Contains("80%"), "p20: clean student draft contains exact score and weak topic");
            Check(batch.Drafts[1].Text.Contains("dastlabki") && batch.Drafts[1].Text.Contains("tekshirilmoqda"), "p20 safety: unconfirmed paper draft marks result as provisional");

            var qs = new List<McqItem>
            {
                new("2 + 3 nechchi?", ["4", "5", "6", "7"], 1),
                new("10 / 2 nechchi?", ["3", "4", "5", "6"], 2),
                new("3 * 4 nechchi?", ["9", "10", "11", "12"], 3),
                new("15 - 6 nechchi?", ["9", "8", "7", "6"], 0)
            };
            var vars = ParentAndExam.GenerateVariants(qs, 3, seed: 123);
            Check(vars.Count == 3 && vars.All(v => v.Items.Count == 4), "p20: generated 3 exam variants with 4 items each");
            // Verify every single answer key letter actually points to the exact right answer text!
            bool keysExact = vars.All(v => v.Items.All(item =>
            {
                var orig = qs.Single(q => q.Question == item.Question);
                var expectedText = orig.Options[orig.CorrectIndex];
                return item.Options.Single(o => o.Letter == item.CorrectLetter).Text == expectedText;
            }));
            Check(keysExact, "p20: every shuffled variant answer key matches the exact true option text");
            Check(!vars[0].Items.Select(i => i.Question).SequenceEqual(vars[1].Items.Select(i => i.Question)), "p20: variants actually shuffle question order");
            var examDoc = ParentAndExam.SaveExamDocx(Path.Combine(dir, "exam_variants.docx"), "Mock Exam", vars);
            var examCheck = FileVerifier.Inspect(examDoc);
            Check(examCheck.Ok && examCheck.PageBreaks >= 3 && FileVerifier.ContainsText(examCheck, "Javoblar kaliti"), "p20: exam DOCX has separate variant pages + answer key page");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
