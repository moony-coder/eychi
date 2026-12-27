using System.Text;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>The teacher buttons' real work: grading, exam variants and the journal preview, as tools the AI can call.</summary>
public static class TeacherTools
{
    private static readonly string[] Scans = [".jpg", ".jpeg", ".png", ".bmp", ".pdf", ".txt"];

    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("check_tests",
            "Grade multiple-choice tests and save an Excel gradebook plus a practice sheet. key: '1.A, 2.C, 3.B'. Give students (name + answers as '1.A, 2.B' or a photo path), or folder with one photo per student named after them. Never invent or guess answers. scale = lowest percent for 5, 4, 3, only if the teacher gave it.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"key":{"type":"string"},"students":{"type":"array","items":{"type":"object","properties":{"name":{"type":"string"},"answers":{"type":"string"},"photo":{"type":"string"}},"required":["name"]}},"folder":{"type":"string"},"scale":{"type":"array","items":{"type":"number"}}},"required":["title","key"]}"""),
            a => "Testlar tekshirilmoqda", Check));

        r.Add(new ToolDef("make_exam",
            "Shuffled exam variants (A, B, ...) with an answer key, as one Word file. correct = letter of the right option as you list them.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"variants":{"type":"integer"},"questions":{"type":"array","items":{"type":"object","properties":{"question":{"type":"string"},"options":{"type":"array","items":{"type":"string"}},"correct":{"type":"string"}},"required":["question","options","correct"]}}},"required":["title","questions"]}"""),
            a => "Test variantlari yaratilmoqda", Exam));

        r.Add(new ToolDef("journal_preview",
            "ALWAYS call before typing grades into eMaktab: reads the gradebook's Baho column, matches names with the journal's list (students) and asks the teacher to approve. Then fill exactly those grades. Never press Save.",
            Arg.Schema("""{"type":"object","properties":{"excel":{"type":"string"},"students":{"type":"array","items":{"type":"string"}}},"required":["excel"]}"""),
            a => "Baholar tekshirilmoqda", Journal));
    }

    private static string Lines(string s) => s.Replace(',', '\n').Replace(';', '\n');

    private static async Task<string> Read(ToolContext ctx, string input)
    {
        var path = FileTools.FullChecked(input, true);
        await FileTools.AllowOutside(ctx, path, "Eychi odatiy papkalardan tashqaridagi faylni o‘qimoqchi");
        return await DocReader.ReadAsync(path, 8000, 5, ctx.Ct);
    }

    private static async Task<string> Check(JsonElement a, ToolContext ctx)
    {
        var title = a.Str("title", true, 60).Trim();
        var key = PaperChecker.ParseAnswerKey(Lines(a.Str("key", true, 4000)));
        var scale = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("scale", out var sc) && sc.ValueKind == JsonValueKind.Array
            ? sc.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetDouble()).ToArray() : [];
        if (scale.Length != 0 && (scale.Length != 3 || !(scale[0] > scale[1] && scale[1] > scale[2])))
            throw new ToolException("scale needs three falling percents: the lowest for 5, for 4 and for 3.");

        var grades = new List<StudentGrade>();
        var photos = new HashSet<string>();
        var unread = new List<string>();
        async Task Photo(string name, string path)
        {
            try { grades.Add(PaperChecker.Grade(name, key, await Read(ctx, path))); photos.Add(name.Trim()); }
            catch (ToolException e) { unread.Add($"{name}: {e.Message}"); } // one bad photo must not lose the whole class
        }
        foreach (var s in a.Items("students", 100))
        {
            var name = s.Str("name", true, 80);
            var photo = s.Str("photo", false, 500);
            if (photo.Length > 0) await Photo(name, photo);
            else grades.Add(PaperChecker.Grade(name, key, Lines(s.Str("answers", true, 4000))));
        }
        var folder = a.Str("folder", false, 500);
        if (folder.Length > 0)
        {
            var dir = FileTools.FullChecked(folder, true);
            await FileTools.AllowOutside(ctx, dir, "Eychi odatiy papkalardan tashqaridagi papkani o‘qimoqchi");
            if (!Directory.Exists(dir)) throw new ToolException("folder is not a folder.");
            var files = Directory.EnumerateFiles(dir).Where(f => Scans.Contains(Path.GetExtension(f).ToLowerInvariant())).Order().ToList();
            if (files.Count > 100) throw new ToolException("More than 100 files: check one class at a time.");
            foreach (var f in files) await Photo(Path.GetFileNameWithoutExtension(f), f);
        }
        if (grades.Count == 0) throw new ToolException("No student papers could be read. " + string.Join("; ", unread.Take(5)));

        // no final mark while any answer is unsure: the teacher decides
        int? Mark(StudentGrade g) => scale.Length == 0 || g.NeedsReview ? null : g.Percent >= scale[0] ? 5 : g.Percent >= scale[1] ? 4 : g.Percent >= scale[2] ? 3 : 2;

        var book = Paths.NewFile(ctx.OutputFolder, title + " - baholar", ".xlsx");
        PaperChecker.SaveGradebook(book, title, key, grades, Mark);
        var made = OfficeTools.Done(ctx, book, "gradebook");
        var practice = Paths.NewFile(ctx.OutputFolder, title + " - mashq", ".docx");
        PaperChecker.SavePracticeSheet(practice, title, PaperChecker.AnalyzeMistakes(key, grades));
        made += "\n" + OfficeTools.Done(ctx, practice, "practice sheet");

        var text = new StringBuilder();
        foreach (var g in grades)
            text.AppendLine($"{g.StudentName}: {g.Correct}/{g.Total}" + (g.NeedsReview ? $" CHECK questions {string.Join(", ", g.FlaggedQuestions)}" : "") + (photos.Contains(g.StudentName) ? " (read from a photo)" : ""));
        foreach (var u in unread) text.AppendLine("NOT READ " + u);
        if (photos.Count > 0) text.AppendLine("Photo reading can misread letters: tell the teacher to compare a few papers.");
        if (scale.Length == 0) text.AppendLine("The Baho column is empty: ask the teacher for the grading scale or let them fill it.");
        return made + "\n" + FileTools.Untrusted("student papers", text.ToString());
    }

    private static Task<string> Exam(JsonElement a, ToolContext ctx)
    {
        var title = a.Str("title", true, 80).Trim();
        var questions = a.Items("questions", 100).Select((q, i) =>
        {
            var options = q.Strings("options", 6);
            var correct = q.Str("correct", true, 200).Trim().TrimEnd(')', '.');
            int at = correct.Length == 1 && char.ToUpperInvariant(correct[0]) is >= 'A' and <= 'F'
                ? char.ToUpperInvariant(correct[0]) - 'A' : Array.FindIndex(options, o => o.Equals(correct, StringComparison.OrdinalIgnoreCase));
            if (at < 0 || at >= options.Length) throw new ToolException($"Question {i + 1}: 'correct' does not name one of its options.");
            return new McqItem(q.Str("question", true, 1000), options, at);
        }).ToList();
        int count = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("variants", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 2;
        var variants = ParentAndExam.GenerateVariants(questions, count, Random.Shared.Next(1_000_000));
        var path = Paths.NewFile(ctx.OutputFolder, title, ".docx");
        ParentAndExam.SaveExamDocx(path, title, variants);
        return Task.FromResult(OfficeTools.Done(ctx, path, $"exam with {count} variants"));
    }

    private static async Task<string> Journal(JsonElement a, ToolContext ctx)
    {
        ctx.NoSave = true; // from here on Eychi refuses to press Save: the teacher does
        var path = FileTools.FullChecked(a.Str("excel", true, 500), true);
        await FileTools.AllowOutside(ctx, path, "Eychi odatiy papkalardan tashqaridagi faylni o‘qimoqchi");
        var rows = EmaktabBridge.ReadExcelGrades(path);
        var students = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("students", out _) ? a.Strings("students", 100) : [];
        var check = EmaktabBridge.ValidateAndMatch(rows, students.Length > 0 ? students : rows.Select(x => x.StudentName).ToArray());
        var preview = EmaktabBridge.BuildPreview(check);
        if (!check.CanFill) return FileTools.Untrusted("gradebook", "NOT READY. Do not type anything into the journal. Tell the teacher:\n" + preview);
        await ctx.Ask(new ApprovalRequest("Jurnalga shu baholar yozilsinmi?", $"{check.Matched.Count} ta baho. «Saqlash»ni o‘zingiz bosasiz.", preview, Danger: true));
        return FileTools.Untrusted("gradebook", "APPROVED by the teacher. Type exactly these grades, do not press Save.\n" + preview
            + (students.Length == 0 ? "\nNames were not compared with the journal: compare each name on screen before typing." : ""));
    }
}
