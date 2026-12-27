namespace Eychi.Services;

public static partial class OfficeCatalog
{
    private static IEnumerable<OfficeOp> ExcelMore() => ExcelData().Concat(ExcelCells()).Concat(ExcelSheets());

    private static string ExcelCellAddr(string raw)
    {
        var (row, col) = LiveOfficeRules.Cell(raw);
        return LiveOfficeRules.Name(row, col);
    }

    internal static string ExcelNormalizeRange(string fromRaw, string toRaw)
    {
        var (r1, c1) = LiveOfficeRules.Cell(fromRaw);
        var (r2, c2) = LiveOfficeRules.Cell(toRaw);
        return LiveOfficeRules.Name(Math.Min(r1, r2), Math.Min(c1, c2)) + ":" + LiveOfficeRules.Name(Math.Max(r1, r2), Math.Max(c1, c2));
    }

    internal static bool ExcelSortedValues(IReadOnlyList<object?> values, bool ascending)
    {
        var nonEmpty = values.Where(v => v is not null and not DBNull && !string.IsNullOrEmpty(Convert.ToString(v))).ToList();
        for (int i = 1; i < nonEmpty.Count; i++)
        {
            var a = nonEmpty[i - 1]!;
            var b = nonEmpty[i]!;
            int cmp;
            if (IsNumber(a) && IsNumber(b))
                cmp = Convert.ToDouble(a).CompareTo(Convert.ToDouble(b));
            else
                cmp = string.Compare(Convert.ToString(a), Convert.ToString(b), StringComparison.OrdinalIgnoreCase);
            if (ascending ? cmp > 0 : cmp < 0) return false;
        }
        return true;
    }

    private static bool IsNumber(object v) => v is double or float or int or long or short or decimal or byte;

    internal static int ExcelCountUniqueRows(IEnumerable<string?[]> rows)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.All(string.IsNullOrEmpty)) continue; // skip empty trailing rows left by RemoveDuplicates
            seen.Add(string.Join("\u001f", row.Select(c => c ?? "")));
        }
        return seen.Count;
    }

    private static void RequireSingleBoundedRange(dynamic sel, int maxCells = LiveOfficeRules.MaxCells)
    {
        if ((int)sel.Areas.Count != 1) throw new ToolException("Select a single contiguous range first.");
        if (Convert.ToDouble((object)sel.Cells.CountLarge) > maxCells) throw new ToolException($"Select at most {maxCells} cells.");
    }

    private static void GuardExcelSort(dynamic sel, bool ascending)
    {
        RequireSingleBoundedRange(sel);
        int rows = sel.Rows.Count, cols = sel.Columns.Count;
        if (rows < 2) throw new ToolException("Select at least 2 rows to sort.");
        if (cols == 1 && (int)sel.CurrentRegion.Columns.Count > 1)
            throw new ToolException("Select the whole table before sorting, so adjacent columns stay aligned.");
        // xlAscending=1, xlDescending=2, xlNo=2 (sort the selected rows without guessing/shifting headers)
        sel.Sort(sel.Cells[1, 1], ascending ? 1 : 2, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, 2);
    }

    private static string ExcelNumberFormat(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "number" or "raqam" or "число" or "числовой" => "#,##0.00",
        "money" or "currency" or "pul" or "valyuta" or "деньги" or "денежный" or "валюта" => "$#,##0.00",
        "percent" or "percentage" or "foiz" or "процент" or "процентный" => "0.00%",
        "date" or "sana" or "дата" => "yyyy-mm-dd",
        "text" or "matn" or "текст" or "текстовый" => "@",
        _ => throw new ToolException($"Unknown format '{raw}'. Use number, money, percent, date, or text.")
    };

    private static int ExcelDecimalsCount(string fmt)
    {
        int dot = fmt.IndexOf('.');
        if (dot < 0) return 0;
        int end = dot + 1;
        while (end < fmt.Length && fmt[end] == '0') end++;
        return end - (dot + 1);
    }

    private static object ExcelDecimals(dynamic a, int delta)
    {
        dynamic s = a.Selection;
        object? raw = s.NumberFormat;
        if (raw is not string fmt || fmt.Length == 0)
            throw new ToolException("Selected cells have mixed number formats. Select cells with one format first.");
        if (fmt.Equals("General", StringComparison.OrdinalIgnoreCase) || fmt == "@")
        {
            if (delta < 0) throw new ToolException("Cannot decrease decimals on General or Text format.");
            s.NumberFormat = "0.0";
            return Check(() => s.NumberFormat is string f && ExcelDecimalsCount(f) == 1);
        }
        int semi = fmt.IndexOf(';');
        if (semi >= 0) throw new ToolException($"Cannot adjust decimals for custom format '{fmt}'.");
        int dot = fmt.IndexOf('.');
        int after;
        string next;
        if (dot >= 0)
        {
            int end = dot + 1;
            while (end < fmt.Length && fmt[end] == '0') end++;
            after = (end - (dot + 1)) + delta;
            if (after < 0) throw new ToolException("Already at 0 decimal places.");
            if (after > 10) throw new ToolException("Too many decimal places.");
            next = fmt[..dot] + (after > 0 ? "." + new string('0', after) : "") + fmt[end..];
        }
        else
        {
            if (delta < 0) throw new ToolException("Already at 0 decimal places.");
            after = 1;
            int ins = fmt.IndexOf('%');
            if (ins < 0) ins = fmt.Length;
            next = fmt[..ins] + ".0" + fmt[ins..];
        }
        s.NumberFormat = next;
        return Check(() => s.NumberFormat is string f && ExcelDecimalsCount(f) == after);
    }

    private static object ExcelPutFormula(dynamic a, string fn)
    {
        dynamic sel = a.Selection;
        if ((int)sel.Areas.Count != 1) throw new ToolException("Select a single contiguous column range first.");
        if ((int)sel.Columns.Count != 1) throw new ToolException("Select a single column range of numbers first.");
        int col = sel.Column, r1 = sel.Row, rows = sel.Rows.Count, r2 = r1 + rows - 1;
        if (rows < 2) throw new ToolException("Select at least 2 cells in the column.");
        if (r2 >= 1_048_576) throw new ToolException("No empty row below the selection.");
        string addr1 = LiveOfficeRules.Name(r1, col);
        string addr2 = LiveOfficeRules.Name(r2, col);
        string targetAddr = LiveOfficeRules.Name(r2 + 1, col);
        dynamic target = a.ActiveSheet.Cells[r2 + 1, col];
        if ((Convert.ToString((object?)target.Formula) ?? "").Length > 0)
            throw new ToolException($"Cell {targetAddr} is not empty.");
        string formula = $"={fn}({addr1}:{addr2})";
        target.Formula = formula;
        return Check(() => string.Equals(Convert.ToString((object?)target.Formula), formula, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ExcelIsSorted(dynamic sel, bool ascending)
    {
        int rows = sel.Rows.Count;
        var vals = new object?[rows];
        for (int r = 1; r <= rows; r++) vals[r - 1] = sel.Cells[r, 1].Value2;
        return ExcelSortedValues(vals, ascending);
    }

    private static int ExcelUniqueRows(dynamic sel)
    {
        int rows = sel.Rows.Count, cols = sel.Columns.Count;
        var grid = new List<string?[]>(rows);
        for (int r = 1; r <= rows; r++)
        {
            var parts = new string?[cols];
            for (int c = 1; c <= cols; c++) parts[c - 1] = Convert.ToString((object?)sel.Cells[r, c].Value2);
            grid.Add(parts);
        }
        return ExcelCountUniqueRows(grid);
    }

    private static string ExcelStat(dynamic a, string fn)
    {
        dynamic wf = a.Application.WorksheetFunction;
        dynamic sel = a.Selection;
        if (fn != "Count" && Convert.ToDouble((object)wf.Count(sel)) == 0)
            throw new ToolException("No numbers in the selection.");
        double val = fn switch
        {
            "Sum" => Convert.ToDouble((object)wf.Sum(sel)),
            "Average" => Convert.ToDouble((object)wf.Average(sel)),
            "Min" => Convert.ToDouble((object)wf.Min(sel)),
            "Max" => Convert.ToDouble((object)wf.Max(sel)),
            _ => Convert.ToDouble((object)wf.Count(sel)),
        };
        return val.ToString("G", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static IEnumerable<OfficeOp> ExcelSheets()
    {
        yield return new("excel.rename_sheet", ["list nomini", "varaq nomini", "rename sheet", "переименуй лист"],
            P(@"(?:shu |bu )?(?:list|varaq) nomini (?<name>.+?) (?:deb )?(?:o‘zgartir|qil)", @"rename (?:the |this )?sheet (?:to )?(?<name>.+)", @"переименуй лист (?:в )?(?<name>.+)"),
            new("The sheet is renamed.", "List nomi o‘zgartirildi.", "Лист переименован."),
            [X((a, x) =>
            {
                var name = x.Text("name");
                if (name.Length > 31 || name.IndexOfAny(['\\', '/', '?', '*', '[', ']', ':']) >= 0)
                    throw new ToolException("Sheet name must be 1-31 chars and cannot contain \\ / ? * [ ] :.");
                dynamic ws = a.ActiveSheet;
                ws.Name = name;
                return Check(() => (string)ws.Name == name);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["name"] = "EychiSheet" } };

        yield return new("excel.next_sheet", ["keyingi list", "keyingi varaqqa", "next sheet", "следующий лист"],
            P("keyingi (?:list|varaq)(?:ga o‘t)?", "(?:go to |switch to )?(?:the )?next sheet", "(?:перейди на )?следующий лист"),
            new("Switched to the next sheet.", "Keyingi listga o‘tildi.", "Перешёл на следующий лист."),
            [X((a, _) =>
            {
                dynamic book = a.ActiveWorkbook;
                int idx = a.ActiveSheet.Index, count = book.Worksheets.Count;
                if (idx >= count) throw new ToolException("Already on the last sheet.");
                book.Worksheets[idx + 1].Activate();
                return Check(() => (int)a.ActiveSheet.Index == idx + 1);
            })]);

        yield return new("excel.prev_sheet", ["oldingi list", "previous sheet", "prev sheet", "предыдущий лист"],
            P("oldingi (?:list|varaq)(?:ga o‘t)?", "(?:go to |switch to )?(?:the )?(?:previous|prev) sheet", "(?:перейди на )?предыдущий лист"),
            new("Switched to the previous sheet.", "Oldingi listga o‘tildi.", "Перешёл на предыдущий лист."),
            [X((a, _) =>
            {
                dynamic book = a.ActiveWorkbook;
                int idx = a.ActiveSheet.Index;
                if (idx <= 1) throw new ToolException("Already on the first sheet.");
                book.Worksheets[idx - 1].Activate();
                return Check(() => (int)a.ActiveSheet.Index == idx - 1);
            })]);

        yield return new("excel.goto_sheet", ["listga o‘t", "go to sheet", "switch to sheet", "перейди на лист"],
            P(@"(?<name>.+?) (?:list|varaq)i?ga o‘t", @"(?:go to|switch to) sheet (?<name>.+)", @"перейди на лист (?<name>.+)"),
            new("Switched to the requested sheet.", "Kerakli listga o‘tildi.", "Перешёл на нужный лист."),
            [X((a, x) =>
            {
                var name = x.Text("name");
                dynamic ws = a.ActiveWorkbook.Worksheets[name];
                ws.Activate();
                return Check(() => string.Equals((string)a.ActiveSheet.Name, name, StringComparison.OrdinalIgnoreCase));
            })]) { Sample = new() { ["name"] = "EychiSheet" } };

        yield return new("excel.dup_sheet", ["listni nusxala", "listdan nusxa", "duplicate sheet", "copy sheet", "дублируй лист", "скопируй лист"],
            P("(?:shu |bu )?(?:list|varaq)(?:ni nusxala|dan nusxa ol)", "(?:duplicate|copy) (?:this |the )?sheet", "(?:дублируй|скопируй) (?:этот )?лист"),
            new("Duplicated the sheet.", "Listdan nusxa olindi.", "Создана копия листа."),
            [X((a, _) =>
            {
                dynamic book = a.ActiveWorkbook;
                int before = book.Worksheets.Count;
                a.ActiveSheet.Copy(Type.Missing, a.ActiveSheet);
                return Check(() => (int)book.Worksheets.Count == before + 1);
            })]);

        // DisplayAlerts stays enabled (rule 8), so Excel shows its own confirmation dialog.
        yield return new("excel.delete_sheet", ["listni o‘chir", "varaqni o‘chir", "delete sheet", "delete this sheet", "удали лист"],
            P("(?:shu |bu )?(?:list|varaq)ni o‘chir", "delete (?:this |the )?sheet", "удали (?:этот )?лист"),
            new("Deleted the sheet.", "List o‘chirildi.", "Лист удалён."),
            [X((a, _) =>
            {
                dynamic book = a.ActiveWorkbook;
                int before = book.Worksheets.Count;
                if (before <= 1) throw new ToolException("Cannot delete the last sheet.");
                a.ActiveSheet.Delete();
                return Check(() => (int)book.Worksheets.Count == before - 1);
            })]) { Ask = OfficeAsk.Danger, InSelfTest = false };

        yield return new("excel.sheet_count", ["nechta list", "sheet count", "how many sheets", "сколько листов"],
            P("nechta (?:list|varaq)(?: bor)?", "(?:sheet count|how many sheets(?: are there)?)", "сколько листов"),
            new("", "", ""),
            [X((a, _) => $"{(int)a.ActiveWorkbook.Worksheets.Count}")]);

        yield return new("excel.which_sheet", ["qaysi list", "which sheet", "what sheet", "какой лист"],
            P("qaysi (?:list|varaq)(?: ochiq)?", "(?:which|what) sheet (?:is this|is open)", "какой лист(?: открыт)?"),
            new("", "", ""),
            [X((a, _) => (string)a.ActiveSheet.Name)]);

        yield return new("excel.recalculate", ["qayta hisobla", "recalculate", "пересчитай"],
            P("(?:hammasini |jadvalni )?qayta hisobla", "recalculate(?: (?:the )?(?:sheet|workbook|formulas))?", "пересчитай(?: (?:таблицу|книгу|формулы))?"),
            new("Recalculated the workbook.", "Qayta hisoblandi.", "Пересчёт выполнен."),
            [X((a, _) => { a.Calculate(); return null; })]);
    }

    private static IEnumerable<OfficeOp> ExcelData()
    {
        yield return new("excel.stat_sum", ["yig‘indisi nechchi", "tanlanganlar yig‘indisi", "sum of selection", "what is the sum", "сумма выделенного"],
            P("(?:tanlangan(?:lar)? |belgilangan(?:lar)? )?yig‘indisi(?: nechchi| qancha)?", "(?:sum of (?:the )?selection|what is the sum)", "сумма выделенн(?:ого|ых)"),
            new("", "", ""),
            [X((a, _) => ExcelStat(a, "Sum"))]);

        yield return new("excel.stat_avg", ["o‘rtachasi nechchi", "tanlanganlar o‘rtachasi", "average of selection", "what is the average", "среднее выделенного"],
            P("(?:tanlangan(?:lar)? |belgilangan(?:lar)? )?o‘rtacha(?:si)?(?: nechchi| qancha)?", "(?:average of (?:the )?selection|what is the average)", "среднее выделенн(?:ого|ых)"),
            new("", "", ""),
            [X((a, _) => ExcelStat(a, "Average"))]);

        yield return new("excel.stat_min", ["eng kichigi", "minimum of selection", "min of selection", "минимум выделенного"],
            P("(?:tanlangan(?:lar)? |belgilangan(?:lar)? )?(?:eng kichigi|minimumi)(?: nechchi| qancha)?", "(?:min(?:imum)? of (?:the )?selection|what is the min(?:imum)?)", "минимум выделенн(?:ого|ых)"),
            new("", "", ""),
            [X((a, _) => ExcelStat(a, "Min"))]);

        yield return new("excel.stat_max", ["eng kattasi", "maximum of selection", "max of selection", "максимум выделенного"],
            P("(?:tanlangan(?:lar)? |belgilangan(?:lar)? )?(?:eng kattasi|maksimumi)(?: nechchi| qancha)?", "(?:max(?:imum)? of (?:the )?selection|what is the max(?:imum)?)", "максимум выделенн(?:ого|ых)"),
            new("", "", ""),
            [X((a, _) => ExcelStat(a, "Max"))]);

        yield return new("excel.stat_count", ["nechta son", "count of selection", "how many numbers", "сколько чисел"],
            P("(?:tanlangan(?:lar)? |belgilangan(?:lar)? )?nechta son(?: bor)?", "(?:count of (?:the )?selection|how many numbers(?: are selected)?)", "сколько чисел(?: выделено)?"),
            new("", "", ""),
            [X((a, _) => ExcelStat(a, "Count"))]);

        yield return new("excel.put_sum", ["tagiga yig‘indi", "pastiga summa", "put sum below", "insert sum below", "поставь сумму снизу", "вставь сумму под"],
            P("(?:ustun )?(?:tagiga|pastiga) (?:yig‘indi|summa)(?:ni)? (?:yoz|qo‘y)", "(?:put|insert|add) sum (?:below|under)(?: (?:the )?column)?", "(?:поставь|вставь) сумму (?:снизу|под столбцом)"),
            new("Added a SUM formula below the column.", "Ustun tagiga SUM formulasi qo‘yildi.", "Формула SUM добавлена под столбцом."),
            [X((a, _) => ExcelPutFormula(a, "SUM"))]) { Ask = OfficeAsk.Yes };

        yield return new("excel.put_avg", ["tagiga o‘rtacha", "pastiga o‘rtacha", "put average below", "insert average below", "поставь среднее снизу", "вставь среднее под"],
            P("(?:ustun )?(?:tagiga|pastiga) o‘rtacha(?:ni)? (?:yoz|qo‘y)", "(?:put|insert|add) average (?:below|under)(?: (?:the )?column)?", "(?:поставь|вставь) среднее (?:снизу|под столбцом)"),
            new("Added an AVERAGE formula below the column.", "Ustun tagiga AVERAGE formulasi qo‘yildi.", "Формула AVERAGE добавлена под столбцом."),
            [X((a, _) => ExcelPutFormula(a, "AVERAGE"))]) { Ask = OfficeAsk.Yes };

        yield return new("excel.sort_asc", ["alifbo bo‘yicha sarala", "o‘sish bo‘yicha sarala", "sort a to z", "sort ascending", "отсортируй от а до я", "сортируй по возрастанию"],
            P("(?:alifbo|o‘sish) bo‘yicha sarala", "sort (?:a ?-? ?z|a to z|ascending)", "(?:отсортируй|сортируй) (?:от [аa] до [яz]|по возрастанию)"),
            new("Sorted ascending (A-Z).", "O‘sish bo‘yicha (A-Z) saralandi.", "Отсортировано по возрастанию (A-Z)."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                GuardExcelSort(sel, true);
                return Check(() => ExcelIsSorted(sel, true));
            })]) { Ask = OfficeAsk.Danger };

        yield return new("excel.sort_desc", ["teskari sarala", "kamayish bo‘yicha sarala", "sort z to a", "sort descending", "отсортируй от я до а", "сортируй по убыванию"],
            P("(?:teskari|kamayish bo‘yicha) sarala", "sort (?:z ?-? ?a|z to a|descending)", "(?:отсортируй|сортируй) (?:от [яz] до [аa]|по убыванию)"),
            new("Sorted descending (Z-A).", "Kamayish bo‘yicha (Z-A) saralandi.", "Отсортировано по убыванию (Z-A)."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                GuardExcelSort(sel, false);
                return Check(() => ExcelIsSorted(sel, false));
            })]) { Ask = OfficeAsk.Danger };

        yield return new("excel.filter_on", ["filtrni yoq", "filter on", "turn on filter", "enable filter", "включи фильтр"],
            P("filtrni yoq", "(?:turn on|enable) (?:the )?filter|filter on", "включи фильтр"),
            new("Filter turned on.", "Filtr yoqildi.", "Фильтр включён."),
            [X((a, _) =>
            {
                dynamic ws = a.ActiveSheet;
                if (!(bool)ws.AutoFilterMode) a.Selection.AutoFilter();
                return Check(() => (bool)ws.AutoFilterMode);
            })]);

        yield return new("excel.filter_off", ["filtrni o‘chir", "filter off", "turn off filter", "disable filter", "выключи фильтр"],
            P("filtrni o‘chir", "(?:turn off|disable) (?:the )?filter|filter off", "(?:выключи|убери) фильтр"),
            new("Filter turned off.", "Filtr o‘chirildi.", "Фильтр выключен."),
            [X((a, _) =>
            {
                dynamic ws = a.ActiveSheet;
                ws.AutoFilterMode = false;
                return Check(() => !(bool)ws.AutoFilterMode);
            })]);

        yield return new("excel.freeze_top_row", ["yuqori qatorni qotir", "birinchi qatorni qotir", "freeze top row", "закрепи верхнюю строку", "закрепи первую строку"],
            P("(?:yuqori|birinchi) qatorni qotir", "freeze (?:the )?(?:top|first) row", "закрепи (?:верхнюю|первую) строку"),
            new("Top row is frozen.", "Birinchi qator qotirildi.", "Верхняя строка закреплена."),
            [X((a, _) =>
            {
                dynamic w = a.ActiveWindow;
                w.FreezePanes = false; w.SplitColumn = 0; w.SplitRow = 1; w.FreezePanes = true;
                return Check(() => (bool)w.FreezePanes && Convert.ToInt32((object)w.SplitRow) == 1);
            })]);

        yield return new("excel.freeze_first_col", ["birinchi ustunni qotir", "chap ustunni qotir", "freeze first column", "закрепи первый столбец"],
            P("(?:birinchi|chap) ustunni qotir", "freeze (?:the )?first column", "закрепи первый столбец"),
            new("First column is frozen.", "Birinchi ustun qotirildi.", "Первый столбец закреплён."),
            [X((a, _) =>
            {
                dynamic w = a.ActiveWindow;
                w.FreezePanes = false; w.SplitRow = 0; w.SplitColumn = 1; w.FreezePanes = true;
                return Check(() => (bool)w.FreezePanes && Convert.ToInt32((object)w.SplitColumn) == 1);
            })]);

        yield return new("excel.unfreeze", ["qotirishni olib tashla", "qotirishni bekor qil", "unfreeze panes", "unfreeze", "сними закрепление"],
            P("(?:qotirishni (?:olib tashla|bekor qil|och))", "unfreeze(?: panes)?", "сними закрепление(?: областей)?"),
            new("Panes are unfrozen.", "Qotirish bekor qilindi.", "Закрепление снято."),
            [X((a, _) =>
            {
                dynamic w = a.ActiveWindow;
                w.FreezePanes = false; w.SplitRow = 0; w.SplitColumn = 0;
                return Check(() => !(bool)w.FreezePanes);
            })]);

        yield return new("excel.format_as_table", ["jadval sifatida formatla", "format as table", "оформи как таблицу", "форматировать как таблицу"],
            P("jadval sifatida formatla", "format as (?:a )?table", "(?:оформи|форматируй) как таблицу"),
            new("Formatted selection as a table.", "Tanlangan qism jadval qilib formatlandi.", "Диапазон оформлен как таблица."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                if ((int)sel.Areas.Count != 1) throw new ToolException("Select a single contiguous range first.");
                dynamic ws = a.ActiveSheet;
                int before = ws.ListObjects.Count;
                ws.ListObjects.Add(1, sel, Type.Missing, 0); // xlSrcRange=1, xlGuess=0
                return Check(() => (int)ws.ListObjects.Count == before + 1);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("excel.chart", ["diagramma qo‘sh", "diagramma yarat", "column chart", "line chart", "pie chart", "ustunli diagramma", "chiziqli diagramma", "doiraviy diagramma", "столбчатая диаграмма", "линейный график", "круговая диаграмма"],
            P(@"(?<type>ustunli|chiziqli|doiraviy) diagramma (?:qo‘sh|yarat|chiz)", @"(?:insert |add |create )?(?:a )?(?<type>column|line|pie) chart", @"(?:вставь |добавь |создай )?(?<type>столбчатую|линейную|круговую) диаграмму"),
            new("Created a chart from the selection.", "Tanlangan ma’lumotlardan diagramma yaratildi.", "Диаграмма создана из выделенного."),
            [X((a, x) =>
            {
                int chartType = x.Text("type").ToLowerInvariant() switch
                {
                    "column" or "ustunli" or "столбчатую" => 51, // xlColumnClustered
                    "line" or "chiziqli" or "линейную" => 4,      // xlLine
                    "pie" or "doiraviy" or "круговую" => 5,       // xlPie
                    _ => throw new ToolException("Use column, line, or pie chart.")
                };
                dynamic sel = a.Selection;
                if (Convert.ToDouble((object)a.Application.WorksheetFunction.CountA(sel)) == 0)
                    throw new ToolException("Select data for the chart first.");
                dynamic ws = a.ActiveSheet;
                int before = ws.ChartObjects().Count;
                dynamic sh = ws.Shapes.AddChart2(-1, chartType);
                sh.Chart.SetSourceData(sel);
                return Check(() => (int)ws.ChartObjects().Count == before + 1);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["type"] = "column" } };

        yield return new("excel.gridlines_off", ["setkani yashir", "katak chiziqlarini yashir", "hide gridlines", "gridlines off", "убери сетку", "скрой сетку"],
            P("(?:setka|katak chiziqlari)ni (?:yashir|o‘chir)", "(?:hide gridlines|turn off gridlines|gridlines off)", "(?:убери|скрой|выключи) сетку"),
            new("Gridlines hidden.", "Setka yashirildi.", "Сетка скрыта."),
            [X((a, _) => { a.ActiveWindow.DisplayGridlines = false; return Check(() => !(bool)a.ActiveWindow.DisplayGridlines); })]);

        yield return new("excel.gridlines_on", ["setkani ko‘rsat", "katak chiziqlarini ko‘rsat", "show gridlines", "gridlines on", "покажи сетку", "включи сетку"],
            P("(?:setka|katak chiziqlari)ni (?:ko‘rsat|yoq)", "(?:show gridlines|turn on gridlines|gridlines on)", "(?:покажи|включи) сетку"),
            new("Gridlines shown.", "Setka ko‘rsatildi.", "Сетка показана."),
            [X((a, _) => { a.ActiveWindow.DisplayGridlines = true; return Check(() => (bool)a.ActiveWindow.DisplayGridlines); })]);

        yield return new("excel.zoom", ["masshtabni", "zoom to", "set zoom", "zoom percent", "масштаб на", "масштаб процентов"],
            P(@"masshtab(?:ni)? (?<pct>\d{2,3}) ?(?:%|foiz)?(?:ga)? qil", @"(?:set )?zoom(?: to)? (?<pct>\d{2,3}) ?(?:%|percent)", @"(?:поставь |сделай )?масштаб(?: на)? (?<pct>\d{2,3}) ?(?:%|процент\w*)"),
            new("Zoom updated.", "Masshtab o‘zgartirildi.", "Масштаб изменён."),
            [X((a, x) =>
            {
                int pct = x.Int("pct", 10, 400);
                a.ActiveWindow.Zoom = pct;
                return Check(() => Convert.ToInt32((object)a.ActiveWindow.Zoom) == pct);
            })]) { Sample = new() { ["pct"] = "125" } };

        yield return new("excel.remove_duplicates", ["takrorlarni o‘chir", "dublikatlarni o‘chir", "remove duplicates", "удали дубликаты"],
            P("(?:takrorlar|dublikatlar)ni o‘chir", "remove duplicates", "удали дубликаты"),
            new("Removed duplicate rows.", "Takroriy qatorlar o‘chirildi.", "Дубликаты удалены."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                RequireSingleBoundedRange(sel);
                int before = sel.Rows.Count, cols = sel.Columns.Count;
                if (before < 2) throw new ToolException("Select at least 2 rows.");
                int unique = ExcelUniqueRows(sel);
                int usedBefore = a.ActiveSheet.UsedRange.Rows.Count;
                var colArr = Enumerable.Range(1, cols).Cast<object>().ToArray();
                sel.RemoveDuplicates(colArr, 2); // xlNo=2
                return Check(() => ExcelUniqueRows(sel) == unique && (unique == before || (int)a.ActiveSheet.UsedRange.Rows.Count < usedBefore));
            })]) { Ask = OfficeAsk.Danger };
    }

    private static IEnumerable<OfficeOp> ExcelCells()
    {
        yield return new("excel.select_range", ["gacha belgila", "select range", "выдели диапазон", "выдели от"],
            P(@"(?<from>[a-z]{1,3}\d{1,7}) dan (?<to>[a-z]{1,3}\d{1,7}) gacha belgila", @"select (?:range )?(?<from>[a-z]{1,3}\d{1,7})(?: to |:)(?<to>[a-z]{1,3}\d{1,7})", @"выдели (?:диапазон )?(?:от )?(?<from>[a-z]{1,3}\d{1,7})(?: до |:)(?<to>[a-z]{1,3}\d{1,7})"),
            new("Selected the range.", "Oraliq belgilandi.", "Диапазон выделен."),
            [X((a, x) =>
            {
                var addr = ExcelNormalizeRange(x.Text("from"), x.Text("to"));
                a.ActiveSheet.Range(addr).Select();
                return Check(() => ((string)a.Selection.Address(false, false)).Equals(addr, StringComparison.OrdinalIgnoreCase));
            })]) { Sample = new() { ["from"] = "A1", ["to"] = "B3" } };

        yield return new("excel.go_to_cell", ["katagiga o‘t", "go to cell", "select cell", "перейди к ячейке", "выдели ячейку"],
            P(@"(?<cell>[a-z]{1,3}\d{1,7}) (?:katagiga o‘t|katagini belgila)", @"(?:go to|select) cell (?<cell>[a-z]{1,3}\d{1,7})", @"(?:перейди к ячейке|выдели ячейку) (?<cell>[a-z]{1,3}\d{1,7})"),
            new("Moved to the cell.", "Katakka o‘tildi.", "Перешёл к ячейке."),
            [X((a, x) =>
            {
                var addr = ExcelCellAddr(x.Text("cell"));
                a.ActiveSheet.Range(addr).Select();
                return Check(() => ((string)a.ActiveCell.Address(false, false)).Equals(addr, StringComparison.OrdinalIgnoreCase));
            })]) { Sample = new() { ["cell"] = "B2" } };

        yield return new("excel.wrap_text", ["matnni o‘rash", "qatorga o‘ra", "wrap text", "перенос текста"],
            P("(?:matnni (?:o‘rash|qatorga o‘ra))", "wrap text", "(?:включи )?перенос текста"),
            new("Wrap text turned on.", "Matnni o‘rash yoqildi.", "Перенос текста включён."),
            [X((a, _) => { a.Selection.WrapText = true; return Check(() => SafeOn((object?)a.Selection.WrapText)); })]);

        yield return new("excel.unmerge_cells", ["kataklarni ajrat", "unmerge cells", "unmerge", "разъедини ячейки"],
            P("(?:belgilangan )?kataklar(?:ni)? ajrat", "unmerge(?: (?:the |selected )?cells)?", "разъедини (?:выделенные )?ячейки"),
            new("Unmerged the cells.", "Kataklar ajratildi.", "Ячейки разъединены."),
            [X((a, _) => { a.Selection.UnMerge(); return Check(() => !SafeOn((object?)a.Selection.MergeCells)); })]);

        yield return new("excel.borders_on", ["katak chegaralarini yoq", "add borders", "borders on", "включи границы", "добавь границы"],
            P("katak chegaralarini (?:yoq|qo‘sh)", "(?:add borders|borders on|show borders)", "(?:включи|добавь) границы(?: ячеек)?"),
            new("Borders added.", "Chegaralar qo‘shildi.", "Границы добавлены."),
            [X((a, _) => { a.Selection.Borders.LineStyle = 1; return Check(() => SafeInt((object?)a.Selection.Borders.LineStyle) == 1); })]); // xlContinuous=1

        yield return new("excel.borders_off", ["katak chegaralarini o‘chir", "remove borders", "borders off", "убери границы"],
            P("katak chegaralarini o‘chir", "(?:remove borders|borders off|clear borders)", "(?:убери|выключи) границы(?: ячеек)?"),
            new("Borders removed.", "Chegaralar o‘chirildi.", "Границы убраны."),
            [X((a, _) => { a.Selection.Borders.LineStyle = -4142; return Check(() => SafeInt((object?)a.Selection.Borders.LineStyle) == -4142); })]); // xlLineStyleNone=-4142

        yield return new("excel.number_format", ["raqam formati", "pul formati", "foiz formati", "sana formati", "matn formati", "number format", "currency format", "percent format", "date format", "text format", "формат числа", "формат валюты", "денежный формат", "процентный формат", "формат даты", "текстовый формат"],
            P(@"(?<fmt>raqam|pul|valyuta|foiz|sana|matn) formati(?:ga o‘tkaz| qil)", @"(?:set )?(?:format (?:as |to )?)?(?<fmt>number|money|currency|percent|date|text)(?: format)?", @"(?:поставь |сделай )?(?:(?<fmt>числовой|денежный|процентный|текстовый) формат|формат (?<fmt>числа|валюты|даты))"),
            new("Number format updated.", "Son formati o‘zgartirildi.", "Формат ячеек изменён."),
            [X((a, x) =>
            {
                var fmt = ExcelNumberFormat(x.Text("fmt"));
                a.Selection.NumberFormat = fmt;
                return Check(() => Convert.ToString((object?)a.Selection.NumberFormat) == fmt);
            })]) { Sample = new() { ["fmt"] = "number" } };

        yield return new("excel.decimals_more", ["kasr xonasini oshir", "ko‘proq kasr", "more decimals", "increase decimals", "увеличь разрядность", "больше знаков после запятой"],
            P("(?:kasr xonasini oshir|ko‘proq kasr ko‘rsat)", "(?:more decimals|increase decimals)", "(?:увеличь разрядность|больше знаков после запятой)"),
            new("Increased decimal places.", "Kasr xonasi oshirildi.", "Разрядность увеличена."),
            [X((a, _) => ExcelDecimals(a, +1))]);

        yield return new("excel.decimals_less", ["kasr xonasini kamaytir", "kamroq kasr", "fewer decimals", "decrease decimals", "уменьши разрядность", "меньше знаков после запятой"],
            P("(?:kasr xonasini kamaytir|kamroq kasr ko‘rsat)", "(?:fewer decimals|decrease decimals)", "(?:уменьши разрядность|меньше знаков после запятой)"),
            new("Decreased decimal places.", "Kasr xonasi kamaytirildi.", "Разрядность уменьшена."),
            [X((a, _) => ExcelDecimals(a, -1))]);

        yield return new("excel.col_width", ["ustun kengligi", "column width", "ширина столбца"],
            P(@"ustun kengligi(?:ni)? (?<width>\d{1,3}) ?(?:ga )?qil", @"(?:set )?column width (?:to )?(?<width>\d{1,3})", @"(?:поставь |сделай )?ширин[уа] столбца (?<width>\d{1,3})"),
            new("Column width updated.", "Ustun kengligi o‘zgartirildi.", "Ширина столбца изменена."),
            [X((a, x) =>
            {
                int w = x.Int("width", 1, 255);
                a.Selection.Columns.ColumnWidth = w;
                return Check(() => Math.Abs(Convert.ToDouble((object)a.Selection.Columns.ColumnWidth) - w) < 0.6);
            })]) { Sample = new() { ["width"] = "18" } };

        yield return new("excel.row_height", ["qator balandligi", "row height", "высота строки"],
            P(@"qator balandligi(?:ni)? (?<height>\d{1,3}) ?(?:ga )?qil", @"(?:set )?row height (?:to )?(?<height>\d{1,3})", @"(?:поставь |сделай )?высот[уа] строки (?<height>\d{1,3})"),
            new("Row height updated.", "Qator balandligi o‘zgartirildi.", "Высота строки изменена."),
            [X((a, x) =>
            {
                int h = x.Int("height", 1, 409);
                a.Selection.Rows.RowHeight = h;
                return Check(() => Math.Abs(Convert.ToDouble((object)a.Selection.Rows.RowHeight) - h) < 0.6);
            })]) { Sample = new() { ["height"] = "24" } };

        yield return new("excel.hide_rows", ["qatorni yashir", "qatorlarni yashir", "hide row", "hide rows", "скрой строку", "скрой строки"],
            P("(?:shu |belgilangan )?qator(?:lar)?ni yashir", "hide (?:the |this |selected )?rows?", "скрой (?:эту |выделенные )?строк[уи]"),
            new("Rows hidden.", "Qatorlar yashirildi.", "Строки скрыты."),
            [X((a, _) => { a.Selection.EntireRow.Hidden = true; return Check(() => SafeOn((object?)a.Selection.EntireRow.Hidden)); })]);

        yield return new("excel.unhide_rows", ["qatorni ko‘rsat", "qatorlarni ko‘rsat", "unhide row", "unhide rows", "покажи строку", "покажи строки"],
            P("(?:shu |belgilangan )?qator(?:lar)?ni (?:ko‘rsat|och)", "unhide (?:the |this |selected )?rows?", "покажи (?:эту |скрытые )?строк[уи]"),
            new("Rows shown.", "Qatorlar ko‘rsatildi.", "Строки показаны."),
            [X((a, _) => { a.Selection.EntireRow.Hidden = false; return Check(() => !SafeOn((object?)a.Selection.EntireRow.Hidden)); })]);

        yield return new("excel.hide_cols", ["ustunni yashir", "ustunlarni yashir", "hide column", "hide columns", "скрой столбец", "скрой столбцы"],
            P("(?:shu |belgilangan )?ustun(?:lar)?ni yashir", "hide (?:the |this |selected )?columns?", "скрой (?:этот |выделенные )?столб(?:ец|цы)"),
            new("Columns hidden.", "Ustunlar yashirildi.", "Столбцы скрыты."),
            [X((a, _) => { a.Selection.EntireColumn.Hidden = true; return Check(() => SafeOn((object?)a.Selection.EntireColumn.Hidden)); })]);

        yield return new("excel.unhide_cols", ["ustunni ko‘rsat", "ustunlarni ko‘rsat", "unhide column", "unhide columns", "покажи столбец", "покажи столбцы"],
            P("(?:shu |belgilangan )?ustun(?:lar)?ni (?:ko‘rsat|och)", "unhide (?:the |this |selected )?columns?", "покажи (?:этот |скрытые )?столб(?:ец|цы)"),
            new("Columns shown.", "Ustunlar ko‘rsatildi.", "Столбцы показаны."),
            [X((a, _) => { a.Selection.EntireColumn.Hidden = false; return Check(() => !SafeOn((object?)a.Selection.EntireColumn.Hidden)); })]);

        yield return new("excel.fill_down", ["pastga to‘ldir", "fill down", "заполни вниз"],
            P("pastga to‘ldir", "fill down", "заполни вниз"),
            new("Filled down.", "Pastga to‘ldirildi.", "Заполнено вниз."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                RequireSingleBoundedRange(sel);
                int rows = sel.Rows.Count;
                if (rows < 2) throw new ToolException("Select at least 2 rows.");
                sel.FillDown();
                return Check(() => Convert.ToString((object?)sel.Cells[rows, 1].Value2) == Convert.ToString((object?)sel.Cells[1, 1].Value2));
            })]) { Ask = OfficeAsk.Danger };

        yield return new("excel.fill_right", ["o‘ngga to‘ldir", "fill right", "заполни вправо"],
            P("o‘ngga to‘ldir", "fill right", "заполни вправо"),
            new("Filled right.", "O‘ngga to‘ldirildi.", "Заполнено вправо."),
            [X((a, _) =>
            {
                dynamic sel = a.Selection;
                RequireSingleBoundedRange(sel);
                int cols = sel.Columns.Count;
                if (cols < 2) throw new ToolException("Select at least 2 columns.");
                sel.FillRight();
                return Check(() => Convert.ToString((object?)sel.Cells[1, cols].Value2) == Convert.ToString((object?)sel.Cells[1, 1].Value2));
            })]) { Ask = OfficeAsk.Danger };

        yield return new("excel.insert_row", ["yangi qator qo‘sh", "qator qo‘sh", "insert row", "add row", "вставь строку", "добавь строку"],
            P("(?:yangi )?qator (?:qo‘sh|kirit)", "(?:insert|add) (?:a )?row", "(?:вставь|добавь) строку"),
            new("Inserted a row.", "Qator qo‘shildi.", "Строка добавлена."),
            [X((a, _) =>
            {
                dynamic ws = a.ActiveSheet;
                int before = ws.UsedRange.Rows.Count;
                a.Selection.EntireRow.Insert();
                return Check(() => (int)ws.UsedRange.Rows.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("excel.insert_col", ["yangi ustun qo‘sh", "ustun qo‘sh", "insert column", "add column", "вставь столбец", "добавь столбец"],
            P("(?:yangi )?ustun (?:qo‘sh|kirit)", "(?:insert|add) (?:a )?column", "(?:вставь|добавь) столбец"),
            new("Inserted a column.", "Ustun qo‘shildi.", "Столбец добавлен."),
            [X((a, _) =>
            {
                dynamic ws = a.ActiveSheet;
                int before = ws.UsedRange.Columns.Count;
                a.Selection.EntireColumn.Insert();
                return Check(() => (int)ws.UsedRange.Columns.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        // Kept last among non-sheet ops so SelfTest still has data for earlier checks.
        yield return new("excel.delete_col", ["ustunni o‘chir", "delete column", "удали столбец"],
            P("(?:shu |belgilangan )?ustunni o‘chir", "delete (?:the |this |selected )?column", "удали (?:этот )?столбец"),
            new("Deleted the column.", "Ustun o‘chirildi.", "Столбец удалён."),
            [X((a, _) =>
            {
                dynamic ws = a.ActiveSheet;
                int before = ws.UsedRange.Columns.Count;
                a.Selection.EntireColumn.Delete();
                return Check(() => (int)ws.UsedRange.Columns.Count < before);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("excel.clear_contents", ["kataklarni tozala", "ichini tozala", "clear contents", "clear cells", "очисти содержимое", "очисти ячейки"],
            P("(?:kataklar(?:ni| ichini)|tanlanganlarni) tozala", "clear (?:the )?(?:contents|cells)", "очисти (?:содержимое|ячейки)"),
            new("Cleared cell contents.", "Kataklar ichi tozalandi.", "Содержимое ячеек очищено."),
            [X((a, _) =>
            {
                a.Selection.ClearContents();
                return Check(() => Convert.ToInt32((object)a.Application.WorksheetFunction.CountA(a.Selection)) == 0);
            })]) { Ask = OfficeAsk.Danger };
    }
}
