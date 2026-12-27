namespace Eychi.Services;

/// <summary>
/// Every Office command. Add rows here (or in a new part of this class); nothing else needs to change.
/// These rows are the patterns: switch, set a value, count something before and after, answer a question, write a file, delete.
/// </summary>
public static partial class OfficeCatalog
{
    public static IEnumerable<OfficeOp> All() => Common().Concat(FormatMore()).Concat(Word()).Concat(WordMore()).Concat(Excel()).Concat(ExcelMore()).Concat(PowerPoint()).Concat(PowerPointMore()).Concat(FilesMore());

    /// <summary>Office says "true" as -1, a .NET bool, or (mixed selection) 9999999.</summary>
    public static bool On(object? v) => v is bool b ? b : v != null && Convert.ToInt32(v) == -1;

    private static Phrase[] P(string uz, string en, string ru) => [new("uz", uz), new("en", en), new("ru", ru)];
    private static OfficeImpl W(Func<dynamic, OfficeArgs, object?> run) => new("Word", run);
    private static OfficeImpl X(Func<dynamic, OfficeArgs, object?> run) => new("Excel", run);
    private static OfficeImpl S(Func<dynamic, OfficeArgs, object?> run) => new("PowerPoint", run);

    private static Func<bool> Check(Func<bool> f) => f;

    private static IEnumerable<OfficeOp> Common()
    {
        yield return new("format.bold", ["qalin qil", "make it bold", "text bold", "жирным"],
            P("(?:matnni )?qalin qil", "(?:make (?:it |the text )?)?bold", "(?:сделай )?жирным"),
            new("The selection is bold.", "Belgilangan matn qalin qilindi.", "Выделенное стало жирным."),
            [
                W((a, _) => { a.Selection.Font.Bold = -1; return Check(() => On((object)a.Selection.Font.Bold)); }),
                X((a, _) => { a.Selection.Font.Bold = true; return Check(() => On((object)a.Selection.Font.Bold)); }),
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Bold = -1; return Check(() => On((object)f.Bold)); }),
            ]);

        yield return new("format.font_size", ["shrift", "font size", "размер шрифта"],
            P(@"shrift(?: o‘lchami)?(?:ni)? (?<size>\d{1,3}) ?(?:ga )?qil", @"(?:set )?(?:the )?font size (?:to )?(?<size>\d{1,3})", @"(?:сделай )?размер шрифта (?<size>\d{1,3})"),
            new("The font size is changed.", "Shrift o‘lchami o‘zgartirildi.", "Размер шрифта изменён."),
            [
                W((a, x) => { int n = x.Int("size", 1, 400); a.Selection.Font.Size = n; return Check(() => Convert.ToInt32((object)a.Selection.Font.Size) == n); }),
                X((a, x) => { int n = x.Int("size", 1, 400); a.Selection.Font.Size = n; return Check(() => Convert.ToInt32((object)a.Selection.Font.Size) == n); }),
            ]) { Sample = new() { ["size"] = "16" } };

        yield return new("file.save", ["hujjatni saqla", "faylni saqla", "taqdimotni saqla", "save the workbook", "save the presentation", "сохрани презентацию", "сохрани таблицу"],
            P("(?:hujjat|fayl|jadval|taqdimot)ni saqla", "save (?:the )?(?:document|file|workbook|presentation)", "сохрани (?:документ|файл|презентацию|таблицу)"),
            new("Saved.", "Saqlandi.", "Сохранено."),
            [
                W((a, _) => { dynamic d = a.ActiveDocument; Named((string)d.Path); d.Save(); return Check(() => On((object)d.Saved)); }),
                X((a, _) => { dynamic d = a.ActiveWorkbook; Named((string)d.Path); d.Save(); return Check(() => On((object)d.Saved)); }),
                S((a, _) => { dynamic d = a.ActivePresentation; Named((string)d.Path); d.Save(); return Check(() => On((object)d.Saved)); }),
            ]) { InSelfTest = false };

        yield return new("file.export_pdf", ["pdf qil", "pdf ga", "pdf qilib", "as pdf", "to pdf", "в pdf"],
            P("(?:hujjatni |taqdimotni |jadvalni )?pdf (?:qil|qilib saqla|ga o‘tkaz)", "(?:export|save) (?:it |this )?(?:as|to) pdf", "(?:сохрани|экспортируй) (?:как|в) pdf"),
            new("A PDF was saved next to the file.", "PDF fayl yoniga saqlandi.", "PDF сохранён рядом с файлом."),
            [
                W((a, _) => { dynamic d = a.ActiveDocument; string p = FreePdf((string)d.Path, (string)d.Name); d.ExportAsFixedFormat(p, 17); return Check(() => File.Exists(p)); }),
                X((a, _) => { dynamic d = a.ActiveWorkbook; string p = FreePdf((string)d.Path, (string)d.Name); d.ExportAsFixedFormat(0, p); return Check(() => File.Exists(p)); }),
                S((a, _) => { dynamic d = a.ActivePresentation; string p = FreePdf((string)d.Path, (string)d.Name); d.SaveCopyAs(p, 32); return Check(() => File.Exists(p)); }),
            ]) { InSelfTest = false };
    }

    private static void Named(string folder)
    {
        if (string.IsNullOrEmpty(folder)) throw new ToolException("This file has never been saved. Use 'save as' (F12) first.");
    }

    /// <summary>Next to the document, never over an existing file.</summary>
    private static string FreePdf(string folder, string name)
    {
        Named(folder);
        if (folder.StartsWith("http", StringComparison.OrdinalIgnoreCase)) throw new ToolException("This file is in the cloud; export it from Office itself.");
        var stem = Path.GetFileNameWithoutExtension(name);
        var path = Path.Combine(folder, stem + ".pdf");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{stem} ({i}).pdf");
        return path;
    }

    private static IEnumerable<OfficeOp> Word()
    {
        yield return new("word.heading1", ["sarlavha qil", "heading 1", "заголовок 1"],
            P("(?:buni )?(?:1-)?sarlavha qil", "(?:make (?:it |this )?(?:a )?)?heading 1", "(?:сделай )?заголовок 1"),
            new("The line is now Heading 1.", "Qator 1-darajali sarlavha qilindi.", "Строка стала заголовком 1."),
            [W((a, _) => { a.Selection.Range.Style = -2; return Check(() => (string)a.Selection.Range.Style.NameLocal == (string)a.ActiveDocument.Styles[-2].NameLocal); })]);

        yield return new("word.insert_table", ["jadval qo‘sh", "jadval yarat", "jadval chiz", "insert table", "add a table", "вставь таблицу", "добавь таблицу"],
            P(@"(?<rows>\d{1,2}) ?(?:ga|x|qator) ?(?<cols>\d{1,2}) ?(?:ustunli )?jadval (?:qo‘sh|yarat|chiz)", @"(?:insert|add) (?:a )?(?<rows>\d{1,2}) (?:by|x) (?<cols>\d{1,2}) table", @"(?:вставь|добавь) таблицу (?<rows>\d{1,2}) (?:на|x) (?<cols>\d{1,2})"),
            new("The table is in the document.", "Jadval hujjatga qo‘shildi.", "Таблица добавлена."),
            [W((a, x) =>
            {
                int r = x.Int("rows", 1, 60), c = x.Int("cols", 1, 20);
                dynamic d = a.ActiveDocument; int before = d.Tables.Count;
                dynamic range = a.Selection.Range; range.Collapse(0); // never replace selected text
                d.Tables.Add(range, r, c);
                return Check(() => (int)d.Tables.Count == before + 1);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["rows"] = "3", ["cols"] = "2" } };

        yield return new("word.word_count", ["nechta so‘z", "word count", "how many words", "сколько слов"],
            P("(?:hujjatda )?nechta so‘z(?: bor)?", "(?:word count|how many words(?: are there)?)", "сколько слов(?: в документе)?"),
            new("", "", ""),
            [W((a, _) => $"{(int)a.ActiveDocument.ComputeStatistics(0)}")]);
    }

    private static IEnumerable<OfficeOp> Excel()
    {
        yield return new("excel.autofit", ["ustunlarni moslashtir", "autofit", "ширину столбцов"],
            P("ustunlarni moslashtir", "autofit (?:the )?columns", "подгони ширину столбцов"),
            new("The column widths are fitted.", "Ustunlar kengligi moslashtirildi.", "Ширина столбцов подогнана."),
            [X((a, _) => { a.ActiveSheet.UsedRange.Columns.AutoFit(); return null; })]);

        yield return new("excel.new_sheet", ["yangi list", "yangi varaq", "new sheet", "новый лист"],
            P("yangi (?:list|varaq) (?:qo‘sh|och)", "(?:add|insert) (?:a )?new sheet", "(?:добавь|создай) новый лист"),
            new("A new sheet is added.", "Yangi list qo‘shildi.", "Добавлен новый лист."),
            [X((a, _) => { dynamic sheets = a.ActiveWorkbook.Worksheets; int before = sheets.Count; sheets.Add(); return Check(() => (int)a.ActiveWorkbook.Worksheets.Count == before + 1); })]);

        yield return new("excel.delete_rows", ["qatorni o‘chir", "delete row", "delete the row", "удали строку"],
            P("(?:shu |belgilangan )?qator(?:lar)?ni o‘chir", "delete (?:the |this |selected )?rows?", "удали (?:эту )?строк[уи]"),
            new("The selected rows are deleted.", "Belgilangan qatorlar o‘chirildi.", "Выделенные строки удалены."),
            [X((a, _) => { a.Selection.EntireRow.Delete(); return null; })]) { Ask = OfficeAsk.Danger };
    }

    private static IEnumerable<OfficeOp> PowerPoint()
    {
        yield return new("ppt.new_slide", ["yangi slayd", "new slide", "новый слайд"],
            P("yangi slayd(?: qo‘sh| och)?", "(?:add |insert )?(?:a )?new slide", "(?:добавь |вставь )?новый слайд"),
            new("A new slide is added.", "Yangi slayd qo‘shildi.", "Добавлен новый слайд."),
            [S((a, _) =>
            {
                dynamic slides = a.ActivePresentation.Slides; int before = slides.Count;
                slides.Add(before + 1, 2); // 2 = title and text
                return Check(() => (int)slides.Count == before + 1);
            })]);

        yield return new("ppt.title", ["slayd sarlavha", "slide title", "заголовок слайда"],
            P("slayd sarlavha(?:si)?(?:ga)? (?<text>.+?) deb yoz", "(?:set )?(?:the )?slide title (?:to )?(?<text>.+)", "заголовок слайда (?<text>.+)"),
            new("The slide title is set.", "Slayd sarlavhasi yozildi.", "Заголовок слайда изменён."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic title = a.ActiveWindow.View.Slide.Shapes.Title.TextFrame.TextRange;
                title.Text = text;
                return Check(() => (string)title.Text == text);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Eychi test" } };

        yield return new("ppt.slide_count", ["nechta slayd", "how many slides", "сколько слайдов"],
            P("nechta slayd(?: bor)?", "how many slides(?: are there)?", "сколько слайдов"),
            new("", "", ""),
            [S((a, _) => $"{(int)a.ActivePresentation.Slides.Count}")]);

        yield return new("ppt.delete_slide", ["slaydni o‘chir", "delete slide", "delete this slide", "удали слайд"],
            P("(?:shu )?slaydni o‘chir", "delete (?:this |the )?slide", "удали (?:этот )?слайд"),
            new("The slide is deleted.", "Slayd o‘chirildi.", "Слайд удалён."),
            [S((a, _) =>
            {
                dynamic slides = a.ActivePresentation.Slides; int before = slides.Count;
                a.ActiveWindow.View.Slide.Delete();
                return Check(() => (int)slides.Count == before - 1);
            })]) { Ask = OfficeAsk.Danger };
    }
}
