using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>The Excel or Word the user ALREADY has open, through Office's own automation (COM): exact, and no clicking.
/// Nothing is ever saved, closed or opened here: the user decides whether to keep the change.</summary>
public static partial class UiTools
{
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)] private static extern int CLSIDFromProgID(string progId, out Guid clsid);
    [DllImport("oleaut32.dll")] private static extern int GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object? obj);

    private static dynamic Running(string app)
    {
        var id = app switch
        {
            "excel" => "Excel.Application",
            "word" => "Word.Application",
            "powerpoint" => "PowerPoint.Application",
            _ => throw new ToolException("'app' is excel, word or powerpoint.")
        };
        if (CLSIDFromProgID(id, out var clsid) == 0 && GetActiveObject(ref clsid, IntPtr.Zero, out var o) == 0 && o != null) return o;
        throw new ToolException($"No running {app} was found (Microsoft Office only). Open the file first, or use create_document / create_spreadsheet / create_presentation for a new one.");
    }

    private static Task? _officeInFlight;

    /// <summary>Office can refuse (a cell is being edited, a dialog is open) or hang: both become a message the AI can act on.</summary>
    private static async Task<T> Office<T>(Func<T> work, CancellationToken ct)
    {
        if (_officeInFlight is { IsCompleted: false })
            throw new ToolException("Office is still busy from an earlier call that timed out. Close any open Office dialog first, then try again.");
        var job = Task.Run(() =>
        {
            try { return work(); }
            catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
            { throw new ToolException("Office did not accept that (is a cell being edited, a dialog open, the file protected, or no file open?). Part of it may have been written. " + Arg.Cut(e.Message, 160)); }
        }, ct);
        _officeInFlight = job;
        if (await Task.WhenAny(job, Task.Delay(15_000, ct)) != job)
        {
            ct.ThrowIfCancellationRequested();
            _ = job.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            throw new ToolException("Office did not answer in 15 s. The change may or may not have happened: check before doing it again.");
        }
        return await job;
    }

    private static string ReadExcel()
    {
        dynamic xl = Running("excel");
        dynamic sheet = xl.ActiveSheet, used = sheet.UsedRange;
        int top = used.Row, left = used.Column, rows = used.Rows.Count, cols = used.Columns.Count;
        var sb = new StringBuilder($"Workbook «{(string)xl.ActiveWorkbook.Name}», sheet «{(string)sheet.Name}», used {LiveOfficeRules.Name(top, left)}:{LiveOfficeRules.Name(top + rows - 1, left + cols - 1)}, active cell {LiveOfficeRules.Name((int)xl.ActiveCell.Row, (int)xl.ActiveCell.Column)}.");
        for (int r = 0; r < Math.Min(rows, LiveOfficeRules.MaxRows) && sb.Length < 12_000; r++)
            for (int c = 0; c < Math.Min(cols, LiveOfficeRules.MaxCols); c++)
            {
                dynamic cell = sheet.Cells[top + r, left + c];
                var text = Convert.ToString((object?)cell.Text) ?? "";
                if (text.Length > 0) sb.Append($"\n{LiveOfficeRules.Name(top + r, left + c)}: {Arg.Cut(ScreenText.Mask(text), 200)}");
            }
        if (rows > LiveOfficeRules.MaxRows || cols > LiveOfficeRules.MaxCols || sb.Length >= 12_000) sb.Append("\n[only the first part of the sheet is shown]");
        return sb.ToString();
    }

    private static string ReadWord()
    {
        dynamic doc = Running("word").ActiveDocument;
        var text = ((string)doc.Content.Text).Replace('\r', '\n').Replace('\a', '\t');
        return $"Document «{(string)doc.Name}», {text.Length} characters:\n" + Arg.Cut(ScreenText.Mask(text), 12_000);
    }

    private static string ReadPowerPoint()
    {
        dynamic pp = Running("powerpoint");
        dynamic pres = pp.ActivePresentation;
        int count = pres.Slides.Count;
        var sb = new StringBuilder($"Presentation «{(string)pres.Name}», {count} slides:");
        for (int i = 1; i <= Math.Min(count, 40) && sb.Length < 12_000; i++)
        {
            dynamic slide = pres.Slides[i];
            sb.Append($"\n--- Slide {i} ---");
            int shapes = slide.Shapes.Count;
            for (int j = 1; j <= shapes && sb.Length < 12_000; j++)
            {
                try
                {
                    dynamic sh = slide.Shapes[j];
                    if ((int)sh.HasTextFrame != 0 && (int)sh.TextFrame.HasText != 0)
                    {
                        var t = ((string)sh.TextFrame.TextRange.Text).Replace('\r', ' ').Trim();
                        if (t.Length > 0) sb.Append('\n').Append(Arg.Cut(ScreenText.Mask(t), 400));
                    }
                }
                catch (COMException) { }
            }
        }
        if (count > 40 || sb.Length >= 12_000) sb.Append("\n[only the first part of the presentation is shown]");
        return sb.ToString();
    }

    private static void RegisterLiveOffice(ToolRegistry r)
    {
        OfficeActions.Register(r, (app, work, ct) => Office<object?>(() => work((object)Running(app)), ct));

        r.Add(new ToolDef("office_read",
            "Read the Excel sheet, Word document or PowerPoint presentation the user has open right now.",
            Arg.Schema("""{"type":"object","properties":{"app":{"type":"string","enum":["excel","word","powerpoint"]}},"required":["app"]}"""),
            a => "Ochiq hujjat o‘qilmoqda",
            async (a, ctx) =>
            {
                var app = a.Str("app", true, 16);
                var label = app == "excel" ? "Excel" : app == "word" ? "Word" : "PowerPoint";
                await ctx.AskOnce("office_read", new ApprovalRequest("Eychi ochiq hujjatni o‘qimoqchi", label));
                var text = await Office(() => app switch { "excel" => ReadExcel(), "word" => ReadWord(), "powerpoint" => ReadPowerPoint(), _ => throw new ToolException("'app' is excel, word or powerpoint.") }, ctx.Ct);
                return "OK. " + FileTools.Untrusted("the open " + app + " file", text);
            }));

        r.Add(new ToolDef("office_write",
            "Write into the Excel or Word file the user has open (not saved). Excel: start cell + rows. Word: text, where = cursor or end.",
            Arg.Schema("""{"type":"object","properties":{"app":{"type":"string","enum":["excel","word"]},"start":{"type":"string","description":"Excel: first cell, e.g. A1"},"rows":{"type":"array","items":{"type":"array","items":{}}},"overwrite":{"type":"boolean","description":"Excel: true only if the user asked to replace filled cells"},"text":{"type":"string"},"where":{"type":"string","enum":["cursor","end"]}},"required":["app"]}"""),
            a => "Ochiq hujjatga yozilmoqda",
            async (a, ctx) =>
            {
                var app = a.Str("app", true, 10);
                if (app == "word")
                {
                    var text = a.Str("text", true, LiveOfficeRules.MaxText).Replace("\r\n", "\n").Replace('\n', '\r');
                    bool end = a.Str("where", false, 10) == "end";
                    var (name, selected) = await Office(() => { dynamic w = Running("word"); return ((string)w.ActiveDocument.Name, end ? 0 : (int)w.Selection.End - (int)w.Selection.Start); }, ctx.Ct);
                    await ctx.Ask(new ApprovalRequest("Eychi Word hujjatiga yozmoqchi", $"«{name}»" + (selected > 0 ? $" — belgilangan {selected} belgi almashtiriladi" : ""), Arg.Cut(a.Str("text"), 600), selected > 0));
                    await Office(() =>
                    {
                        dynamic w = Running("word");
                        if ((string)w.ActiveDocument.Name != name) throw new ToolException("Another document came to the front. Nothing was written.");
                        if (end) w.ActiveDocument.Content.InsertAfter("\r" + text); else w.Selection.Range.Text = text;
                        return true;
                    }, ctx.Ct);
                    ctx.Log?.Write("office", $"word: {text.Length} characters");
                    return $"OK. Wrote {text.Length} characters into «{name}» ({(end ? "at the end" : "at the cursor")}). Not saved; Ctrl+Z undoes it.";
                }

                var (row, col) = LiveOfficeRules.Cell(a.Str("start", true, 12));
                var grid = LiveOfficeRules.Grid(a.Items("rows", LiveOfficeRules.MaxRows));
                var (book, sheetName, filled) = await Office(() =>
                {
                    dynamic xl = Running(app), sheet = xl.ActiveSheet;
                    var taken = new List<string>();
                    for (int i = 0; i < grid.Length; i++)
                        for (int j = 0; j < grid[i].Length; j++)
                            if ((Convert.ToString((object?)sheet.Cells[row + i, col + j].Formula) ?? "").Length > 0) taken.Add(LiveOfficeRules.Name(row + i, col + j));
                    return ((string)xl.ActiveWorkbook.Name, (string)sheet.Name, taken);
                }, ctx.Ct);
                if (filled.Count > 0 && !a.Bool("overwrite"))
                    throw new ToolException($"{filled.Count} of those cells already hold something ({string.Join(", ", filled.Take(8))}). Nothing was written. Pick empty cells, or set overwrite:true only if the user asked to replace them.");
                int cells = grid.Sum(x => x.Length);
                // Excel forgets its Undo history when a program writes, so replacing data always asks
                await ctx.Ask(new ApprovalRequest("Eychi Excel jadvaliga yozmoqchi", $"«{book}» / {sheetName}: {cells} ta katak, {a.Str("start")} dan" + (filled.Count > 0 ? $" — {filled.Count} ta to‘la katak almashtiriladi" : ""),
                    Arg.Cut(string.Join("\n", grid.Select(x => string.Join(" | ", x))), 600), filled.Count > 0));
                await Office(() =>
                {
                    dynamic xl = Running("excel"), sheet = xl.ActiveSheet;
                    if ((string)xl.ActiveWorkbook.Name != book || (string)sheet.Name != sheetName) throw new ToolException("Another sheet came to the front. Nothing was written.");
                    for (int i = 0; i < grid.Length; i++)
                        for (int j = 0; j < grid[i].Length; j++)
                        {
                            dynamic cell = sheet.Cells[row + i, col + j];
                            if (grid[i][j] is string s && s.StartsWith('=')) cell.Formula = s; else cell.Value2 = grid[i][j];
                        }
                    return true;
                }, ctx.Ct);
                ctx.Log?.Write("office", $"excel: {cells} cells");
                return $"OK. Wrote {cells} cells into «{book}» / {sheetName} from {a.Str("start")}. Not saved. Check formulas with office_read.";
            }));
    }
}
