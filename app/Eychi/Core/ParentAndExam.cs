using System.Text.Json;
namespace Eychi.Services;

public sealed record ParentDraft(string StudentName, string RecipientLabel, string Text, bool RequiresApproval = true, bool AutoSend = false);
public sealed record ParentDraftBatch(string TestTitle, IReadOnlyList<ParentDraft> Drafts, bool RequiresApproval = true, bool AutoSend = false);

public sealed record McqItem(string Question, IReadOnlyList<string> Options, int CorrectIndex);
public sealed record ExamVariantItem(int Number, string Question, IReadOnlyList<(string Letter, string Text)> Options, string CorrectLetter);
public sealed record ExamVariant(string Label, IReadOnlyList<ExamVariantItem> Items);

/// <summary>
/// Parent Telegram message drafts (teacher approves each batch; never auto-sends) and shuffled mock-exam variants with exact answer keys (Part 20).
/// </summary>
public static class ParentAndExam
{
    public static ParentDraftBatch DraftParentMessages(string testTitle, IReadOnlyList<StudentGrade> grades, IReadOnlyList<string>? weakTopics = null)
    {
        if (string.IsNullOrWhiteSpace(testTitle)) throw new ToolException("Test title is empty.");
        var drafts = new List<ParentDraft>();
        var topicNote = weakTopics is { Count: > 0 }
            ? $" Takrorlash uchun mavzu: {string.Join(", ", weakTopics.Take(3))}."
            : "";

        foreach (var g in grades)
        {
            if (string.IsNullOrWhiteSpace(g.StudentName)) continue;
            string body = g.NeedsReview
                ? $"Assalomu alaykum! {g.StudentName}ning «{testTitle.Trim()}» bo‘yicha dastlabki natijasi: {g.Correct}/{g.Total} ({g.Percent}%). {g.FlaggedQuestions.Count} ta javob o‘qituvchi tomonidan qo‘shimcha tekshirilmoqda — yakuniy ball tasdiqlangach yuboriladi."
                : $"Assalomu alaykum! {g.StudentName}ning «{testTitle.Trim()}» bo‘yicha natijasi: {g.Correct}/{g.Total} ({g.Percent}%)." +
                  (g.Wrong > 0 ? $" Xato javoblar: {g.Wrong} ta.{topicNote}" : " Barcha savollarga to‘g‘ri javob berdi, barakalla!");
            drafts.Add(new ParentDraft(g.StudentName, $"{g.StudentName} (ota-onasi)", body, RequiresApproval: true, AutoSend: false));
        }
        return new ParentDraftBatch(testTitle.Trim(), drafts, RequiresApproval: true, AutoSend: false);
    }

    public static List<ExamVariant> GenerateVariants(IReadOnlyList<McqItem> questions, int variantCount, int seed = 42)
    {
        if (questions.Count == 0) throw new ToolException("Question list is empty.");
        if (variantCount is < 1 or > 10) throw new ToolException("Variant count must be between 1 and 10.");
        foreach (var q in questions)
        {
            if (string.IsNullOrWhiteSpace(q.Question)) throw new ToolException("A question has empty text.");
            if (q.Options.Count is < 2 or > 6) throw new ToolException("Each question must have 2–6 options.");
            if (q.CorrectIndex < 0 || q.CorrectIndex >= q.Options.Count) throw new ToolException($"Invalid CorrectIndex for «{Arg.Cut(q.Question, 40)}».");
        }

        var variants = new List<ExamVariant>();
        for (int v = 0; v < variantCount; v++)
        {
            var rng = new Random(seed + v * 997);
            var qOrder = Enumerable.Range(0, questions.Count).ToList();
            Shuffle(qOrder, rng);
            var items = new List<ExamVariantItem>();
            for (int i = 0; i < qOrder.Count; i++)
            {
                var src = questions[qOrder[i]];
                var optOrder = Enumerable.Range(0, src.Options.Count).ToList();
                // "All of the above" or "A va B" point at positions: moving them would make the key wrong
                if (!src.Options.Any(RefersToOthers.IsMatch)) Shuffle(optOrder, rng);
                var mapped = new List<(string Letter, string Text)>();
                string correctLetter = "";
                for (int j = 0; j < optOrder.Count; j++)
                {
                    var letter = ((char)('A' + j)).ToString();
                    mapped.Add((letter, src.Options[optOrder[j]]));
                    if (optOrder[j] == src.CorrectIndex) correctLetter = letter;
                }
                items.Add(new ExamVariantItem(i + 1, src.Question, mapped, correctLetter));
            }
            variants.Add(new ExamVariant(((char)('A' + v)).ToString(), items));
        }
        return variants;
    }

    private static readonly System.Text.RegularExpressions.Regex RefersToOthers = new(
        @"barcha|hammasi|hech\s+(biri|qaysi)|yuqoridagi|all of|none of|both|все|ни один|^\s*[A-F]\s*(va|and|,|и)\s*[A-F]\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static void Shuffle<T>(IList<T> list, Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static JsonElement J(string s) => JsonSerializer.SerializeToElement(s);

    public static string SaveExamDocx(string path, string title, IReadOnlyList<ExamVariant> variants)
    {
        var b = new Docx.Builder();
        for (int vi = 0; vi < variants.Count; vi++)
        {
            if (vi > 0) b.Body.Append(Docx.PageBreak());
            var variant = variants[vi];
            b.Body.Append(Docx.Para($"{title} — {variant.Label}-variant", "Title"));
            b.Body.Append(Docx.Para("Ism: ____________________   Sinf: ________   Sana: ____________"));
            var numId = b.NewNumbered();
            foreach (var item in variant.Items)
            {
                var opts = string.Join("   ", item.Options.Select(o => $"{o.Letter}) {o.Text}"));
                b.Body.Append(Docx.Numbered($"{item.Question}\n{opts}", numId));
            }
        }
        b.Body.Append(Docx.PageBreak());
        b.Body.Append(Docx.Para("Javoblar kaliti (o‘qituvchi uchun)", "Heading1"));
        var maxQ = variants.Max(v => v.Items.Count);
        var cols = new[] { "Savol" }.Concat(variants.Select(v => $"{v.Label}-variant")).ToArray();
        var rows = Enumerable.Range(1, maxQ)
            .Select(n => new[] { J(n.ToString()) }.Concat(variants.Select(v => J(v.Items.FirstOrDefault(x => x.Number == n)?.CorrectLetter ?? ""))).ToArray())
            .ToArray();
        b.Body.Append(Docx.Table(cols, rows));
        Docx.Save(path, title, b, Docx.PortraitSection());
        return path;
    }
}
