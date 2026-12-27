using Eychi.Models;
using System.Text.Json;
using Eychi.Services;

public static class FileSkillTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };

    public static async Task Run()
    {
        var reg = SkillRegistry.Standard();
        string Ids(string say) => reg.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";
        Check(Ids("hisobot faylini o‘chir") == "files.delete:hisobot", "files: delete phrase");
        Check(Ids("rename file report to final") == "files.rename:report,final", "files: rename phrase");
        Check(Ids("hisobot faylini hujjatlarga ko‘chir") == "files.move:hisobot,hujjatlar", "files: move phrase");
        Check(Ids("open file explorer") == "-" && Ids("delete the message") == "-", "files: other things are not files");

        var dir = Directory.CreateTempSubdirectory("eychi-files").FullName;
        string Make(string name) { var p = Path.Combine(dir, name); File.WriteAllText(p, "x"); return p; }
        var report = Make("report.txt"); Make("report old.txt"); var plan = Make("plan 2026.txt");
        var calls = new List<string>(); var toolWorks = true;
        var tools = new ToolRegistry();
        tools.Add(new ToolDef("find_files", "f", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "f",
            (_, _) => Task.FromResult(string.Join("\n", Directory.GetFiles(dir).Select(f => $"{f}  (1 B, 2026-12-24)")))));
        tools.Add(new ToolDef("file_operation", "o", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "o",
            (a, _) =>
            {
                calls.Add(a.GetRawText());
                var path = a.GetProperty("path").GetString()!;
                if (toolWorks && a.GetProperty("action").GetString() == "delete") File.Delete(path);
                else if (toolWorks) File.Move(path, Path.Combine(dir, Path.GetFileName(a.GetProperty("target").GetString()!)));
                return Task.FromResult("OK.");
            }));
        async Task<string?> Say(string say) => reg.Match(say) is { } p ? await SkillExecutor.Run(p, tools, Ctx(), (_, _) => Task.CompletedTask) : "NO MATCH";

        Check((await Say("delete file plan"))!.Contains("exact name") && calls.Count == 0 && File.Exists(plan), "files: part of a name never deletes");
        Check((await Say("delete file banana"))!.Contains("did not find") && calls.Count == 0, "files: unknown name touches nothing and never goes to the AI");
        Check((await Say("sinov faylini o‘chir"))!.Contains("topilmadi") && calls.Count == 0, "files: the AI may not pick a similar file");
        toolWorks = false;
        Check((await Say("delete file report"))!.Contains("could not"), "files: no proof = not done");
        toolWorks = true;
        Check((await Say("delete file report"))!.Contains("Recycle Bin") && !File.Exists(report) && File.Exists(Path.Combine(dir, "report old.txt")), "files: the exact name wins over a similar one");
        Check((await Say("rename file plan 2026 to budget"))!.Contains("budget.txt") && File.Exists(Path.Combine(dir, "budget.txt")), "files: rename keeps the type");
        Directory.Delete(dir, true);

        // ── files.copy, files.new_folder, files.find, files.recent
        Check(Ids("copy file report to documents") == "files.copy:report,documents", "files: copy phrase en");
        Check(Ids("hisobot faylini hujjatlarga nusxala") == "files.copy:hisobot,hujjatlar", "files: copy phrase uz");
        Check(Ids("hisobot faylini ish stoliga ko'chirib qo'y") == "files.copy:hisobot,ish stoli", "files: copy phrase uz alt");
        Check(Ids("скопируй файл отчёт в загрузки") == "files.copy:отчёт,загрузки", "files: copy phrase ru");

        Check(Ids("create a folder called taxes in documents") == "files.new_folder:taxes,documents", "files: new_folder phrase en");
        Check(Ids("make a new folder Q1 on desktop") == "files.new_folder:Q1,desktop", "files: new_folder phrase en alt");
        Check(Ids("hujjatlarda loyiha papkasini yarat") == "files.new_folder:loyiha,hujjatlar", "files: new_folder phrase uz");
        Check(Ids("ish stolida darslar nomli yangi papka yarat") == "files.new_folder:darslar,ish stoli", "files: new_folder phrase uz alt");
        Check(Ids("создай папку отчёты в документах") == "files.new_folder:отчёты,документах", "files: new_folder phrase ru");
        Check(Ids("в загрузках создай новую папку проекты") == "files.new_folder:проекты,загрузках", "files: new_folder phrase ru alt");

        Check(Ids("find file report") == "files.find:report", "files: find phrase en");
        Check(Ids("search for the file budget 2026") == "files.find:budget 2026", "files: find phrase en alt");
        Check(Ids("hisobot faylini top") == "files.find:hisobot", "files: find phrase uz");
        Check(Ids("найди файл договор") == "files.find:договор", "files: find phrase ru");

        Check(Ids("recent files in downloads") == "files.recent:downloads", "files: recent phrase en");
        Check(Ids("show the newest files on desktop") == "files.recent:desktop", "files: recent phrase en alt");
        Check(Ids("yuklamalardagi oxirgi fayllar") == "files.recent:yuklamalar", "files: recent phrase uz");
        Check(Ids("hujjatlardagi so'nggi fayllarni ko'rsat") == "files.recent:hujjatlar", "files: recent phrase uz alt");
        Check(Ids("последние файлы в документах") == "files.recent:документах", "files: recent phrase ru");
        Check(Ids("покажи новые файлы на рабочем столе") == "files.recent:рабочем столе", "files: recent phrase ru alt");

        foreach (var bad in new[]
        {
            "I want to copy the file report to documents later because my boss asked",
            "please tell me where I can create a folder in documents tomorrow",
            "yuklamalarda yangi papka yarat",
            "I need to find my report before the meeting tomorrow",
            "can you check the recent files in downloads for my homework",
            "file", "open", "save", "copy"
        })
            Check(Ids(bad) == "-", $"files: longer or general phrase does not match '{bad}'");

        Check(!reg.MightRoute("find my report") && !reg.MightRoute("copy this paragraph") && !reg.MightRoute("create a plan"), "files: keywords stay specific");

        var work = Directory.CreateTempSubdirectory("eychi-files-extra").FullName;
        string MakeInWork(string name) { var p = Path.Combine(work, name); File.WriteAllText(p, "data"); return p; }
        var src = MakeInWork("notes.txt");
        MakeInWork("notes draft.txt");
        var docsRoot = Paths.Resolve("Documents");
        var copiedTarget = Path.Combine(docsRoot, "notes.txt");
        var createdDir = Path.Combine(docsRoot, "evildir");
        if (File.Exists(copiedTarget)) File.Delete(copiedTarget);
        if (Directory.Exists(createdDir)) Directory.Delete(createdDir, true);

        var opMode = "ok";
        var listReply = "Folder: Downloads\n[folder] Sub\nalpha.txt  (1 KB, 2026-12-01)\nreport (1).txt  (2 KB, 2026-12-24)\nbeta.txt  (3 KB, 2026-12-20)\ngamma.txt  (4 KB, 2026-12-22)\nold.txt  (5 KB, 2026-11-10)";
        var findReply = string.Join("\n", Enumerable.Range(1, 5).Select(i => $"{Path.Combine(work, $"match{i}.txt")}  (1 B, 2026-12-24)"));
        var useDirFind = true;
        var extraCalls = new List<string>();
        var extraTools = new ToolRegistry();
        extraTools.Add(new ToolDef("find_files", "f", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "f",
            (a, _) =>
            {
                extraCalls.Add("find_files " + a.GetRawText());
                if (opMode == "broken") throw new ToolException("broken");
                return Task.FromResult(useDirFind ? string.Join("\n", Directory.GetFiles(work).Select(f => $"{f}  (1 B, 2026-12-24)")) : findReply);
            }));
        extraTools.Add(new ToolDef("list_folder", "l", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "l",
            (a, _) =>
            {
                extraCalls.Add("list_folder " + a.GetRawText());
                if (opMode == "broken") throw new ToolException("broken");
                return Task.FromResult(listReply);
            }));
        extraTools.Add(new ToolDef("file_operation", "o", Arg.Schema("""{"type":"object","properties":{}}"""), _ => "o",
            (a, _) =>
            {
                extraCalls.Add("file_operation " + a.GetRawText());
                if (opMode == "broken") throw new ToolException("broken");
                var act = a.GetProperty("action").GetString()!;
                var p = a.GetProperty("path").GetString()!;
                if (opMode == "noproof") return Task.FromResult("OK.");
                if (act == "copy")
                {
                    var t = a.GetProperty("target").GetString()!;
                    Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                    if (opMode == "move_instead") File.Move(p, t);
                    else File.Copy(p, t);
                    return Task.FromResult("OK. Copied.");
                }
                if (act == "create_folder")
                {
                    if (Directory.Exists(p)) return Task.FromResult($"OK. Folder already exists (nothing changed): {p}");
                    Directory.CreateDirectory(p);
                    return Task.FromResult($"OK. Folder created: {p}");
                }
                return Task.FromResult("OK.");
            }));
        async Task<string?> SayExtra(string say) => reg.Match(say) is { } p ? await SkillExecutor.Run(p, extraTools, Ctx(), (_, _) => Task.CompletedTask) : "NO MATCH";

        // copy
        extraCalls.Clear();
        Check((await SayExtra("copy file note to documents"))!.Contains("exact name") && !extraCalls.Any(c => c.StartsWith("file_operation")), "files.copy: part of a name changes nothing");
        extraCalls.Clear();
        Check((await SayExtra("copy file missing to documents"))!.Contains("did not find") && !extraCalls.Any(c => c.StartsWith("file_operation")), "files.copy: unknown file changes nothing");
        opMode = "noproof";
        Check((await SayExtra("copy file notes to documents"))!.Contains("could not copy") && !File.Exists(copiedTarget), "files.copy: no proof = not done");
        opMode = "move_instead";
        Check((await SayExtra("copy file notes to documents"))!.Contains("could not copy") && File.Exists(copiedTarget) && !File.Exists(src), "files.copy: missing old file = not done");
        File.Move(copiedTarget, src);
        opMode = "broken";
        Check(await SayExtra("copy file notes to documents") == null, "files.copy: broken tool hands over");
        opMode = "ok";
        Check((await SayExtra("copy file notes to documents"))!.Contains("copied to Documents") && File.Exists(copiedTarget) && File.Exists(src), "files.copy: verified when both exist");

        // new_folder
        extraCalls.Clear();
        Check(await SayExtra("create folder ../.. in documents") == null && extraCalls.Count == 0, "files.new_folder: empty after SafeName touches nothing");
        opMode = "noproof";
        Check((await SayExtra("create folder ../evil:dir in documents"))!.Contains("could not create") && !Directory.Exists(createdDir), "files.new_folder: no proof = not done");
        opMode = "broken";
        Check(await SayExtra("create folder ../evil:dir in documents") == null, "files.new_folder: broken tool hands over");
        opMode = "ok";
        Check((await SayExtra("create folder ../evil:dir in documents"))!.Contains("evildir") && Directory.Exists(createdDir), "files.new_folder: SafeName + verified");
        Check((await SayExtra("create folder ../evil:dir in documents"))!.Contains("already exists"), "files.new_folder: already exists is honest");

        // find
        useDirFind = false; extraCalls.Clear();
        var foundRes = await SayExtra("find file match");
        Check(foundRes == "Found: match1.txt, match2.txt, match3.txt." && extraCalls.All(c => c.StartsWith("find_files")), "files.find: find_files only, max 3 names");
        findReply = "No files found.";
        Check((await SayExtra("find file match"))!.Contains("did not find"), "files.find: empty search is honest");
        opMode = "broken";
        Check(await SayExtra("find file match") == null, "files.find: broken tool hands over");

        // recent
        opMode = "ok"; extraCalls.Clear();
        var recRes = await SayExtra("recent files in downloads");
        Check(recRes == "Newest in Downloads: report (1).txt, gamma.txt, beta.txt." && extraCalls.All(c => c.StartsWith("list_folder")), "files.recent: newest 3 files, ignores folders, keeps parens");
        listReply = "Folder: Downloads\n(empty)";
        Check((await SayExtra("recent files in downloads"))!.Contains("no files in Downloads"), "files.recent: empty folder");
        listReply = "OK.";
        Check((await SayExtra("recent files in downloads"))!.Contains("could not read the file dates"), "files.recent: unrecognized output = unverified");
        opMode = "broken";
        Check(await SayExtra("recent files in downloads") == null, "files.recent: broken tool hands over");

        if (File.Exists(copiedTarget)) File.Delete(copiedTarget);
        if (Directory.Exists(createdDir)) Directory.Delete(createdDir, true);
        Directory.Delete(work, true);

        // Part 10: FileSearch (apostrophes, typos, date filters, SQL sanitization, content fallback, ambiguity prompt)
        Check(FileSearch.ScoreName("O‘quvchilar_jadvali.xlsx", FileSearch.QueryWords("o'quvchi")) > 0, "p10: apostrophe variants match");
        Check(FileSearch.ScoreName("O‘quvchilar_jadvali.xlsx", FileSearch.QueryWords("oquvchi")) > 0, "p10: omitted apostrophe matches");
        Check(FileSearch.ScoreName("O‘quvchilar_jadvali.xlsx", FileSearch.QueryWords("ўқувчи")) > 0, "p10: Cyrillic Uzbek matches Latin file");
        Check(FileSearch.ScoreName("Taqdimot.pptx", FileSearch.QueryWords("taqdmiot")) > 0, "p10: small typo (transposition/edit<=2) matches");
        Check(FileSearch.ScoreName("O‘quvchilar.docx", FileSearch.QueryWords("oquvchlar")) > 0, "p10: missing letter typo matches");
        Check(FileSearch.ScoreName("dog.txt", FileSearch.QueryWords("cat")) == 0, "p10 negative: short unrelated word does not match");
        Check(FileSearch.ScoreName("O‘quvchilar.docx", FileSearch.QueryWords("oquvchi")) > FileSearch.ScoreName("O‘quvchilar.docx", FileSearch.QueryWords("oquvchlar")), "p10: exact match outranks typo match");

        var today = new DateTime(2026, 12, 26);
        var (yFrom, yTo) = FileSearch.ParseDateFilter("kechagi", today);
        Check(yFrom == new DateTime(2026, 12, 25) && yTo == new DateTime(2026, 12, 26), "p10: 'kechagi' parses to yesterday range");
        Check(FileSearch.MatchesDate(new DateTime(2026, 12, 25, 23, 59, 0), yFrom, yTo) && !FileSearch.MatchesDate(new DateTime(2026, 12, 26, 0, 0, 0), yFrom, yTo), "p10: date filter end is exclusive");
        var (lwFrom, _) = FileSearch.ParseDateFilter("last_week", today);
        Check(lwFrom == new DateTime(2026, 12, 19), "p10: last_week range");
        var sqlTerms = FileSearch.SanitizeIndexWords("dars'; DROP TABLE SystemIndex; --");
        Check(sqlTerms.All(w => w.All(char.IsLetterOrDigit)) && !string.Join(' ', sqlTerms).Contains('\''), "p10 security: Windows Search index terms strip SQL punctuation");

        var p10Dir = Path.Combine(AppContext.BaseDirectory, "p10-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(p10Dir);
        try
        {
            var f1 = Path.Combine(p10Dir, "alpha.txt"); File.WriteAllText(f1, "Fotosintez darsi rejasi O'quvchilar uchun");
            var f2 = Path.Combine(p10Dir, "o‘quvchi_test_1.txt"); File.WriteAllText(f2, "bir");
            var f3 = Path.Combine(p10Dir, "o‘quvchi_test_2.txt"); File.WriteAllText(f3, "ikki");
            File.SetLastWriteTime(f2, DateTime.Today.AddDays(-1).AddHours(12));
            File.SetLastWriteTime(f3, DateTime.Today.AddDays(-5));
            var ft = new ToolRegistry(); FileTools.Register(ft);
            var fctx = new ToolContext { Gate = new Gate(), OutputFolder = p10Dir, Ct = default };
            async Task<string> Find(string json) { using var d = JsonDocument.Parse(json); return await ToolRunner.Run(ft.Find("find_files")!, d.RootElement.Clone(), fctx); }

            var contentHit = await Find(JsonSerializer.Serialize(new { query = "fotosintez", folder = p10Dir }));
            Check(contentHit.Contains("alpha.txt") && contentHit.Contains("match"), "p10: content fallback finds file by text inside it");
            var dateHit = await Find(JsonSerializer.Serialize(new { query = "", date = "yesterday", folder = p10Dir }));
            Check(dateHit.Contains("o‘quvchi_test_1.txt") && !dateHit.Contains("o‘quvchi_test_2.txt"), "p10: date=yesterday filters strictly to yesterday");
            var twoHits = await Find(JsonSerializer.Serialize(new { query = "o'quvchi test", folder = p10Dir }));
            Check(twoHits.Contains("o‘quvchi_test_1.txt") && twoHits.Contains("o‘quvchi_test_2.txt") && twoHits.Contains("ask the user"), "p10: two matches instruct AI to ask the user");
        }
        finally { try { Directory.Delete(p10Dir, true); } catch { } }

        // Part 11: OCR for scanned PDFs/images, unclear flagging, locked & unsupported file messages
        var p11Dir = Path.Combine(AppContext.BaseDirectory, "p11-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(p11Dir);
        var oldOcrImg = DocReader.OcrImage; var oldOcrPdf = DocReader.OcrPdf;
        try
        {
            var flagged = DocReader.FlagUnclearLines("Bugun 5-sinf darsi boshlandi.\n@@@###$$$ %%% ^^^\nSoz \uFFFD xato");
            Check(flagged.Contains("Bugun 5-sinf darsi boshlandi.") && !flagged.Contains("boshlandi. [? unclear]"), "p11: clean Uzbek line is not flagged");
            Check(flagged.Contains("@@@###$$$ %%% ^^^ [? unclear]") && flagged.Contains("\uFFFD xato [? unclear]") && flagged.Contains("OCR warning: 2 line(s)"), "p11: noisy and replacement-char lines are flagged");

            var img = Path.Combine(p11Dir, "page.jpg"); File.WriteAllBytes(img, [1, 2, 3]);
            DocReader.OcrImage = (_, _) => Task.FromResult("Oquvchi bali 4000 1234 5678 9010\n###$$$%%%&&&");
            var imgText = await DocReader.ReadAsync(img, 5000);
            Check(imgText.Contains("number hidden") && !imgText.Contains("4000") && imgText.Contains("[? unclear]"), "p11: image OCR masks card numbers and flags unclear lines");

            var scanPdf = Path.Combine(p11Dir, "scan.pdf");
            File.WriteAllText(scanPdf, "%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n3 0 obj << /Type /Page /Parent 2 0 R >> endobj\n%%EOF");
            DocReader.OcrPdf = (_, _, _) => Task.FromResult("--- Page 1 (OCR) ---\nSkaner qilingan sahifa matni");
            var pdfText = await DocReader.ReadAsync(scanPdf, 5000);
            Check(pdfText.Contains("Skaner qilingan sahifa matni") && pdfText.Contains("OCR note"), "p11: scanned PDF falls back to OCR hook");

            var locked = Path.Combine(p11Dir, "locked.txt"); File.WriteAllText(locked, "secret-data");
            string lockMsg = "";
            using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { await DocReader.ReadAsync(locked, 1000); } catch (ToolException ex) { lockMsg = ex.Message; }
            }
            Check(lockMsg.Contains("locked by another program"), $"p11: locked file gives clear message ({lockMsg})");

            foreach (var (ext, expect) in new[] { (".zip", "archive"), (".mp4", "video"), (".mp3", "audio"), (".doc", "Save As"), (".xyz", "Unsupported") })
            {
                var bad = Path.Combine(p11Dir, "test" + ext); File.WriteAllBytes(bad, [1, 2, 3]);
                string msg = "";
                try { await DocReader.ReadAsync(bad, 1000); } catch (ToolException ex) { msg = ex.Message; }
                Check(msg.Contains(expect, StringComparison.OrdinalIgnoreCase), $"p11: {ext} gives clear error ({expect})");
            }
        }
        finally
        {
            DocReader.OcrImage = oldOcrImg; DocReader.OcrPdf = oldOcrPdf;
            try { Directory.Delete(p11Dir, true); } catch { }
        }

        // Part 12: safe bulk rename/move with full preview, upfront validation, and single Journal undo restoring all 50 files
        var p12Dir = Path.Combine(AppContext.BaseDirectory, "p12-" + Guid.NewGuid().ToString("N")[..8]);
        var inbox = Path.Combine(p12Dir, "inbox");
        Directory.CreateDirectory(inbox);
        try
        {
            var originals = new List<(string Src, string Dst, string Content)>();
            for (int i = 1; i <= 50; i++)
            {
                string cat = i % 5 == 0 ? "Docs" : i % 5 == 1 ? "Tests" : i % 5 == 2 ? "Grades" : i % 5 == 3 ? "Notes" : "Archive";
                var fromPath = Path.Combine(inbox, $"o‘quvchi_{i:00}.txt");
                var content = $"data-{i}-uzbek";
                File.WriteAllText(fromPath, content);
                var toPath = Path.Combine(p12Dir, "sorted", cat, $"item_{i:00}.txt");
                originals.Add((fromPath, toPath, content));
            }
            var reg12 = new ToolRegistry(); FileTools.Register(reg12);
            var bulkTool = reg12.Find("file_operation")!;
            string BulkArgs(IEnumerable<(string Src, string Dst)> items) =>
                JsonSerializer.Serialize(new { action = "bulk", items = items.Select(x => new { path = x.Src, target = x.Dst }) });

            // 1. Refusal: preview holds all 50 items, Danger=true, nothing moves
            ApprovalRequest? seenApproval = null;
            var denyGate = new CaptureGate(false, r => seenApproval = r);
            var denyCtx = new ToolContext { Gate = denyGate, OutputFolder = p12Dir, Ct = default };
            using (var d = JsonDocument.Parse(BulkArgs(originals.Select(o => (o.Src, o.Dst)))))
            {
                var r = await ToolRunner.Run(bulkTool, d.RootElement.Clone(), denyCtx);
                Check(r.StartsWith("DENIED") && seenApproval is { Danger: true } && seenApproval.Code!.Contains("50. ") && seenApproval.Code.Contains("item_50.txt"), "p12: bulk preview lists all 50 items with Danger=true");
            }
            Check(originals.All(o => File.Exists(o.Src) && !File.Exists(o.Dst)) && !Directory.Exists(Path.Combine(p12Dir, "sorted")), "p12: refused bulk move leaves all 50 files and creates no folders");

            // 2. Validation: collision at #49, duplicate target, secret target all abort before moving #1
            var allowGate = new CaptureGate(true, _ => { });
            var okCtx = new ToolContext { Gate = allowGate, OutputFolder = p12Dir, Ct = default };
            Directory.CreateDirectory(Path.GetDirectoryName(originals[48].Dst)!);
            File.WriteAllText(originals[48].Dst, "existing");
            using (var d = JsonDocument.Parse(BulkArgs(originals.Select(o => (o.Src, o.Dst)))))
                Check((await ToolRunner.Run(bulkTool, d.RootElement.Clone(), okCtx)).Contains("already exists"), "p12: target collision aborts entire batch");
            Check(originals.All(o => File.Exists(o.Src)), "p12: collision left item #1 untouched");
            File.Delete(originals[48].Dst);
            Directory.Delete(Path.GetDirectoryName(originals[48].Dst)!, true);
            Directory.Delete(Path.Combine(p12Dir, "sorted"), true);

            var dupList = originals.Select(o => (o.Src, o.Dst)).ToList();
            dupList[39] = (dupList[39].Src, dupList[9].Dst);
            using (var d = JsonDocument.Parse(BulkArgs(dupList)))
                Check((await ToolRunner.Run(bulkTool, d.RootElement.Clone(), okCtx)).Contains("duplicate target"), "p12: duplicate destination aborts entire batch");
            Check(originals.All(o => File.Exists(o.Src)), "p12: duplicate target moved 0 files");

            var secList = originals.Select(o => (o.Src, o.Dst)).ToList();
            secList[24] = (secList[24].Src, Path.Combine(Paths.DataFolder, "deepseek.key"));
            using (var d = JsonDocument.Parse(BulkArgs(secList)))
                Check((await ToolRunner.Run(bulkTool, d.RootElement.Clone(), okCtx)).Contains("not allowed"), "p12 security: secret destination aborts entire batch");
            Check(originals.All(o => File.Exists(o.Src)), "p12 security: secret destination moved 0 files");

            // 3. Approved move of all 50 files + ONE undo restores every single file and removes created folders
            using (var d = JsonDocument.Parse(BulkArgs(originals.Select(o => (o.Src, o.Dst)))))
            {
                var ok = await ToolRunner.Run(bulkTool, d.RootElement.Clone(), okCtx);
                Check(ok.StartsWith("OK. Moved/renamed 50 item(s)"), $"p12: 50 test files organized ({ok})");
            }
            Check(originals.All(o => !File.Exists(o.Src) && File.Exists(o.Dst) && File.ReadAllText(o.Dst) == o.Content), "p12: all 50 files exist at new paths with exact contents");

            var undoMsg = Journal.UndoLatest();
            Check(undoMsg != null && undoMsg.Contains("56 ta amal qaytarildi"), $"p12: single UndoLatest restored 50 files + 6 created folders ({undoMsg})");
            Check(originals.All(o => File.Exists(o.Src) && !File.Exists(o.Dst) && File.ReadAllText(o.Src) == o.Content), "p12: all 50 files fully restored with exact contents");
            Check(!Directory.Exists(Path.Combine(p12Dir, "sorted")), "p12: all created category folders removed on undo");
        }
        finally { try { Directory.Delete(p12Dir, true); } catch { } }
    }

    private sealed class CaptureGate(bool yes, Action<ApprovalRequest> onAsk) : IUserGate
    {
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) { onAsk(r); return Task.FromResult(yes); }
    }
}
