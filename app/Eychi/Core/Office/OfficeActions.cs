using System.Text.Json;
namespace Eychi.Services;

/// <summary>The one tool that runs a row of <see cref="OfficeCatalog"/>, and the self-test that runs them all on scratch files.</summary>
public static class OfficeActions
{
    /// <summary>Runs work against the running Office program ("word", "excel", "powerpoint"), on Office's thread with a time limit.</summary>
    public delegate Task<object?> Runner(string app, Func<dynamic, object?> work, CancellationToken ct);

    public static void Register(ToolRegistry r, Runner office, IReadOnlyList<OfficeOp>? catalog = null)
    {
        var ops = catalog ?? OfficeCatalog.All().ToList();
        r.Add(new ToolDef("office_do", "Run one ready command on the open Office file, by id (a wrong id lists the ids). op=self_test checks them all.",
            Arg.Schema("""{"type":"object","properties":{"app":{"type":"string","enum":["word","excel","powerpoint"]},"op":{"type":"string"},"args":{"type":"object"}},"required":["app","op"]}"""),
            a => "Office buyrug‘i bajarilmoqda",
            async (a, ctx) =>
            {
                var app = a.Str("app", true, 12).ToLowerInvariant();
                var id = a.Str("op", true, 60);
                if (id == "self_test") return await SelfTest(ops, office, ctx);
                var op = ops.FirstOrDefault(o => o.Id == id);
                var impl = op?.Apps.FirstOrDefault(i => i.App.Equals(app, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ToolException($"No '{id}' for {app}. Ids: " + string.Join(", ", ops.Where(o => o.Apps.Any(i => i.App.Equals(app, StringComparison.OrdinalIgnoreCase))).Select(o => o.Id)));
                var values = a.TryGetProperty("args", out var j) && j.ValueKind == JsonValueKind.Object
                    ? j.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString()) : new Dictionary<string, string>();
                if (op!.Ask != OfficeAsk.No)
                {
                    var note = impl.App == "Excel" && op.Ask == OfficeAsk.Danger ? " (Excel’da buni Ctrl+Z bilan qaytarib bo‘lmaydi)" : "";
                    await ctx.Ask(new ApprovalRequest($"Eychi {impl.App}’da o‘zgartirish qilmoqchi", op.Id + note, Arg.Cut(string.Join("\n", values.Select(v => v.Key + ": " + v.Value)), 600), op.Ask == OfficeAsk.Danger));
                }
                var answer = (string)(await office(app, o => Perform(impl, (object)o, new OfficeArgs(values)), ctx.Ct))!;
                ctx.Log?.Write("office", $"{app} {id}");
                return answer;
            }));
    }

    private static string Perform(OfficeImpl impl, object app, OfficeArgs args)
    {
        object? result = impl.Do(app, args);
        if (result is string text) return "OK. ANSWER " + text;
        if (result is Func<bool> proof) return proof() ? "OK. VERIFIED by reading it back." : "OK. UNVERIFIED: it does not read back as expected.";
        return "OK. UNVERIFIED: done without a way to read it back.";
    }

    /// <summary>Every command on a new scratch file, which is closed without saving. The user's own files are never the active one.</summary>
    private static async Task<string> SelfTest(IReadOnlyList<OfficeOp> ops, Runner office, ToolContext ctx)
    {
        await ctx.Ask(new ApprovalRequest("Eychi Office buyruqlarini sinamoqchi", "Yangi bo‘sh sinov fayllari ochiladi va saqlanmasdan yopiladi. Test tugaguncha Office’ga tegmang."));
        int good = 0, unsure = 0, bad = 0, skipped = 0;
        var notes = new List<string>();
        foreach (var app in new[] { "Word", "Excel", "PowerPoint" })
        {
            var key = app.ToLowerInvariant();
            object? scratch;
            try { scratch = await office(key, a => Open(app, (object)a), ctx.Ct); }
            catch (ToolException e) { notes.Add($"{app}: not tested ({Arg.Cut(e.Message, 80)})"); continue; }
            try
            {
                var stuck = false;
                foreach (var op in ops.Where(o => o.InSelfTest))
                    foreach (var impl in op.Apps.Where(i => i.App == app))
                    {
                        if (stuck) { skipped++; continue; }
                        string line;
                        try
                        {
                            line = (string)(await office(key, a =>
                            {
                                if (!ReferenceEquals(Active(app, (object)a), scratch) && !Active(app, (object)a).Equals(scratch))
                                    throw new ToolException("Another file came to the front; stopped to keep it safe.");
                                if (app == "Excel") SeedIfEmpty((object)a);
                                Select(app, (object)a);
                                return Perform(impl, (object)a, new OfficeArgs(op.Sample));
                            }, ctx.Ct))!;
                        }
                        catch (Exception e) when (e is not OperationCanceledException)
                        {
                            line = "FAIL " + Arg.Cut(e.Message, 120);
                            if (e.Message.Contains("still busy", StringComparison.OrdinalIgnoreCase)
                                || e.Message.Contains("did not answer", StringComparison.OrdinalIgnoreCase)
                                || e.Message.Contains("Another file came to the front", StringComparison.OrdinalIgnoreCase))
                                stuck = true;
                        }
                        if (line.StartsWith("FAIL", StringComparison.Ordinal)) bad++;
                        else if (line.Contains("UNVERIFIED", StringComparison.Ordinal)) unsure++;
                        else good++;
                        ctx.Log?.Write("office-test", $"{app} {op.Id}: {line}");
                        if (line.StartsWith("FAIL", StringComparison.Ordinal)) notes.Add($"{app} {op.Id}: {line}");
                    }
            }
            finally { try { await office(key, _ => { Close(app, scratch!); return null; }, ctx.Ct); } catch (ToolException) { notes.Add($"{app}: close the empty test file yourself."); } }
        }
        return $"OK. SELFTEST {good} verified, {unsure} unverified, {bad} failed{(skipped > 0 ? $", {skipped} skipped" : "")}." + (notes.Count > 0 ? "\n" + string.Join("\n", notes.Take(20)) : "");
    }

    private static object Active(string app, dynamic a) => app switch { "Word" => (object)a.ActiveDocument, "Excel" => (object)a.ActiveWorkbook, _ => (object)a.ActivePresentation };

    /// <summary>A new file with a little content for the commands to act on.</summary>
    private static object Open(string app, dynamic a)
    {
        if (app == "Word") { dynamic d = a.Documents.Add(); d.Content.Text = "Eychi test"; return (object)d; }
        if (app == "Excel")
        {
            dynamic book = a.Workbooks.Add(), sheet = book.ActiveSheet;
            for (int r = 1; r <= 3; r++) { sheet.Cells[r, 1].Value2 = "item " + r; sheet.Cells[r, 2].Value2 = r * 10; }
            return (object)book;
        }
        dynamic pres = a.Presentations.Add();
        pres.Slides.Add(1, 2).Shapes.Title.TextFrame.TextRange.Text = "Eychi test";
        pres.Slides.Add(2, 2);
        return (object)pres;
    }

    private static void SeedIfEmpty(dynamic a)
    {
        dynamic sheet = a.ActiveSheet;
        if (Convert.ToDouble((object)a.Application.WorksheetFunction.CountA(sheet.Range("A1:B3"))) > 0) return;
        for (int r = 1; r <= 3; r++) { sheet.Cells[r, 1].Value2 = "item " + r; sheet.Cells[r, 2].Value2 = r * 10; }
    }

    private static void Select(string app, dynamic a)
    {
        if (app == "Word") a.ActiveDocument.Paragraphs[1].Range.Select();
        else if (app == "Excel") a.ActiveSheet.Range("A1:B3").Select();
        else { a.ActiveWindow.View.GotoSlide(1); a.ActiveWindow.View.Slide.Shapes.Title.TextFrame.TextRange.Select(); }
    }

    private static void Close(string app, object scratch)
    {
        dynamic d = scratch;
        if (app == "Word") d.Close(0);
        else if (app == "Excel") d.Close(false);
        else { d.Saved = -1; d.Close(); }
    }
}
