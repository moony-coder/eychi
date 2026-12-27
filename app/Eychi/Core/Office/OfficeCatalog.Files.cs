namespace Eychi.Services;

public static partial class OfficeCatalog
{
    private static string FreeExportFile(string folder, string stem, string ext)
    {
        Named(folder);
        if (folder.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            throw new ToolException("This file is in the cloud; export it from Office itself.");
        var safe = Paths.SafeName(stem, "export");
        var path = Path.Combine(folder, safe + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{safe} ({i}){ext}");
        return path;
    }

    private static string ReadRecentFiles(dynamic a)
    {
        dynamic rf = a.RecentFiles;
        int count = Math.Min((int)rf.Count, 10);
        if (count == 0) return "No recent files.";
        var names = new List<string>(count);
        for (int i = 1; i <= count; i++)
            names.Add(Path.GetFileName((string)rf[i].Name));
        return string.Join(", ", names);
    }

    private static IEnumerable<OfficeOp> FilesMore()
    {
        yield return new("file.new", ["yangi hujjat", "yangi jadval", "yangi taqdimot", "new document", "new workbook", "new presentation", "новый документ", "новую книгу", "новую презентацию"],
            P("yangi (?:hujjat|fayl|jadval|taqdimot)(?: och| yarat)?", "(?:open |create )?(?:a )?new (?:blank )?(?:document|workbook|presentation)", "(?:открой |создай )?нов(?:ый документ|ую книгу|ую презентацию)"),
            new("Opened a new file.", "Yangi fayl ochildi.", "Открыт новый файл."),
            [
                W((a, _) => { dynamic c = a.Documents; int b = c.Count; c.Add(); return Check(() => (int)c.Count == b + 1); }),
                X((a, _) => { dynamic c = a.Workbooks; int b = c.Count; c.Add(); return Check(() => (int)c.Count == b + 1); }),
                S((a, _) => { dynamic c = a.Presentations; int b = c.Count; c.Add(); return Check(() => (int)c.Count == b + 1); }),
            ]) { InSelfTest = false };

        // Opens Backstage Print Preview/Print non-blockingly; never prints directly (rules 7 and 8).
        yield return new("file.print_dialog", ["chop etish oynasi", "chop etish", "print dialog", "open print", "окно печати", "диалог печати"],
            P("chop etish(?: oynasini och)?", "(?:open (?:the )?)?print(?: dialog| preview)?", "(?:открой )?(?:окно|диалог) печати"),
            new("Opened the Print screen.", "Chop etish oynasi ochildi.", "Открыто окно печати."),
            [
                W((a, _) => { a.CommandBars.ExecuteMso("PrintPreviewAndPrint"); return null; }),
                X((a, _) => { a.CommandBars.ExecuteMso("PrintPreviewAndPrint"); return null; }),
                S((a, _) => { a.CommandBars.ExecuteMso("PrintPreviewAndPrint"); return null; }),
            ]) { InSelfTest = false };

        // Note: file.redo is skipped because Core/Skills/Library/TextSkills.cs already handles text.redo.
        yield return new("file.undo", ["ortga qaytar", "orqaga qaytar", "bekor qil", "undo last", "undo that", "undo it", "undo action", "отмени действие", "отмени последнее"],
            P("(?:oxirgi amalni )?(?:bekor qil|ortga qaytar|orqaga qaytar)", "undo(?: (?:that|it|the last (?:action|change|edit)))?", "(?:отмени(?: последнее действие| действие)?|верни назад)"),
            new("Undid the last action.", "Oxirgi amal bekor qilindi.", "Последнее действие отменено."),
            [
                W((a, _) => { if (!(bool)a.ActiveDocument.Undo(1)) throw new ToolException("Nothing to undo."); return null; }),
                X((a, _) => { a.Undo(); return null; }),
                S((a, _) => { a.CommandBars.ExecuteMso("Undo"); return null; }),
            ]);

        yield return new("file.zoom_in", ["hujjatni yaqinlashtir", "zoom in document", "zoom in file", "увеличь масштаб документа", "приблизь документ"],
            P("(?:hujjatni|jadvalni|slaydni) yaqinlashtir", "zoom in (?:the )?(?:document|file|sheet|slide)", "(?:увеличь масштаб документа|приблизь документ)"),
            new("Zoomed in.", "Masshtab kattalashtirildi.", "Масштаб увеличен."),
            [
                W((a, _) => { dynamic z = a.ActiveWindow.View.Zoom; int b = z.Percentage; if (b >= 500) throw new ToolException("Already at maximum zoom."); z.Percentage = Math.Min(500, b + 15); return Check(() => Convert.ToInt32((object)z.Percentage) > b); }),
                X((a, _) => { dynamic w = a.ActiveWindow; int b = w.Zoom; if (b >= 400) throw new ToolException("Already at maximum zoom."); w.Zoom = Math.Min(400, b + 15); return Check(() => Convert.ToInt32((object)w.Zoom) > b); }),
                S((a, _) => { dynamic v = a.ActiveWindow.View; int b = v.Zoom; if (b >= 400) throw new ToolException("Already at maximum zoom."); v.Zoom = Math.Min(400, b + 15); return Check(() => Convert.ToInt32((object)v.Zoom) > b); }),
            ]);

        yield return new("file.zoom_out", ["hujjatni uzoqlashtir", "zoom out document", "zoom out file", "уменьши масштаб документа", "отдали документ"],
            P("(?:hujjatni|jadvalni|slaydni) uzoqlashtir", "zoom out (?:the )?(?:document|file|sheet|slide)", "(?:уменьши масштаб документа|отдали документ)"),
            new("Zoomed out.", "Masshtab kichraytirildi.", "Масштаб уменьшен."),
            [
                W((a, _) => { dynamic z = a.ActiveWindow.View.Zoom; int b = z.Percentage; if (b <= 10) throw new ToolException("Already at minimum zoom."); z.Percentage = Math.Max(10, b - 15); return Check(() => Convert.ToInt32((object)z.Percentage) < b); }),
                X((a, _) => { dynamic w = a.ActiveWindow; int b = w.Zoom; if (b <= 10) throw new ToolException("Already at minimum zoom."); w.Zoom = Math.Max(10, b - 15); return Check(() => Convert.ToInt32((object)w.Zoom) < b); }),
                S((a, _) => { dynamic v = a.ActiveWindow.View; int b = v.Zoom; if (b <= 10) throw new ToolException("Already at minimum zoom."); v.Zoom = Math.Max(10, b - 15); return Check(() => Convert.ToInt32((object)v.Zoom) < b); }),
            ]);

        // Only closes if Saved is true; never discards unsaved work.
        yield return new("file.close_saved", ["hujjatni yop", "faylni yop", "jadvalni yop", "taqdimotni yop", "close document", "close this file", "close workbook", "close presentation", "закрой документ", "закрой файл", "закрой книгу", "закрой презентацию"],
            P("(?:shu |bu )?(?:hujjat|fayl|jadval|taqdimot)ni yop", "close (?:this |the )?(?:document|file|workbook|presentation)", "закрой (?:этот |эту )?(?:документ|файл|книгу|презентацию)|закрой (?:документ|файл|книгу|презентацию)"),
            new("Closed the saved file.", "Saqlangan fayl yopildi.", "Сохранённый файл закрыт."),
            [
                W((a, _) =>
                {
                    dynamic d = a.ActiveDocument;
                    if (!SafeOn((object?)d.Saved)) throw new ToolException("This document has unsaved changes. Save it first.");
                    int before = a.Documents.Count;
                    d.Close(0); // wdDoNotSaveChanges=0 (already verified Saved == true)
                    return Check(() => (int)a.Documents.Count == before - 1);
                }),
                X((a, _) =>
                {
                    dynamic d = a.ActiveWorkbook;
                    if (!SafeOn((object?)d.Saved)) throw new ToolException("This workbook has unsaved changes. Save it first.");
                    int before = a.Workbooks.Count;
                    d.Close(false);
                    return Check(() => (int)a.Workbooks.Count == before - 1);
                }),
                S((a, _) =>
                {
                    dynamic d = a.ActivePresentation;
                    if (!SafeOn((object?)d.Saved)) throw new ToolException("This presentation has unsaved changes. Save it first.");
                    int before = a.Presentations.Count;
                    d.Close();
                    return Check(() => (int)a.Presentations.Count == before - 1);
                }),
            ]) { InSelfTest = false };

        // PowerPoint VBA has no RecentFiles collection; see report.
        yield return new("file.recent", ["oxirgi hujjatlar", "so‘nggi hujjatlar", "recent file list", "recent documents", "open recent files", "недавние документы", "список недавних файлов"],
            P("(?:oxirgi|so‘nggi) hujjatlar(?:ni ko‘rsat)?", "(?:open |show )?(?:the )?recent (?:file(?:s)? list|files|documents)", "(?:покажи |открой )?(?:недавние документы|список недавних файлов)"),
            new("", "", ""),
            [
                W((a, _) => ReadRecentFiles(a)),
                X((a, _) => ReadRecentFiles(a)),
            ]) { InSelfTest = false };

        yield return new("file.export_page_pdf", ["shu sahifani pdf", "joriy sahifani pdf", "current page to pdf", "export page to pdf", "текущую страницу в pdf", "эту страницу в pdf"],
            P("(?:shu|joriy) sahifani pdf (?:qil|qilib saqla|ga o‘tkaz)", "(?:export|save) (?:the |this )?(?:current )?page (?:as|to) pdf", "(?:сохрани|экспортируй) (?:эту|текущую) страницу (?:как|в) pdf"),
            new("Saved the current page as PDF next to the file.", "Joriy sahifa PDF qilib yoniga saqlandi.", "Текущая страница сохранена в PDF рядом с файлом."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                int page = Convert.ToInt32((object)a.Selection.Information(3)); // wdActiveEndPageNumber=3
                string stem = Path.GetFileNameWithoutExtension((string)d.Name);
                string p = FreeExportFile((string)d.Path, $"{stem}-page-{page}", ".pdf");
                // ExportAsFixedFormat(OutputFileName, ExportFormat=17, OpenAfterExport=false, OptimizeFor=0, Range=2 wdExportCurrentPage)
                d.ExportAsFixedFormat(p, 17, false, 0, 2);
                return Check(() => File.Exists(p));
            })]) { InSelfTest = false };

        yield return new("file.export_slide_png", ["slaydni png", "slaydni rasm", "slide to png", "slide as png", "export slide as png", "слайд в png", "слайд как картинку"],
            P("(?:shu |joriy )?slaydni (?:png|rasm) (?:qil|qilib saqla|ga o‘tkaz)", "(?:export|save) (?:this |the |current )?slide (?:as|to) png", "(?:сохрани|экспортируй) (?:этот |текущий )?слайд (?:как|в) (?:png|картинку)"),
            new("Saved the current slide as PNG next to the file.", "Slayd PNG qilib yoniga saqlandi.", "Слайд сохранён в PNG рядом с файлом."),
            [S((a, _) =>
            {
                dynamic d = a.ActivePresentation;
                dynamic s = a.ActiveWindow.View.Slide;
                int idx = s.SlideIndex;
                string stem = Path.GetFileNameWithoutExtension((string)d.Name);
                string p = FreeExportFile((string)d.Path, $"{stem}-slide-{idx}", ".png");
                s.Export(p, "PNG");
                return Check(() => File.Exists(p));
            })]) { InSelfTest = false };
    }
}
