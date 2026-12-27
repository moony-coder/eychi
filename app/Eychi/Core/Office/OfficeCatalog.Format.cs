namespace Eychi.Services;

public static partial class OfficeCatalog
{
    /// <summary>Safe against DBNull.Value returned by Excel for mixed selections.</summary>
    public static bool SafeOn(object? v) => v is not null and not DBNull && On(v);
    public static double? SafeDouble(object? v) => v is null or DBNull ? null : Convert.ToDouble(v);
    public static int? SafeInt(object? v) => v is null or DBNull ? null : Convert.ToInt32(v);

    private static int ColorBgr(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "black" or "qora" or "черный" or "чёрный" or "черным" or "чёрным" or "черного" or "чёрного" => 0,          // RGB(0, 0, 0)
        "red" or "qizil" or "красный" or "красным" or "красного" => 255,                                         // RGB(255, 0, 0)
        "green" or "yashil" or "зеленый" or "зелёный" or "зеленым" or "зелёным" or "зеленого" or "зелёного" => 32768, // RGB(0, 128, 0)
        "blue" or "ko‘k" or "синий" or "синим" or "синего" => 16711680,                                          // RGB(0, 0, 255)
        "yellow" or "sariq" or "желтый" or "жёлтый" or "желтым" or "жёлтым" or "желтого" or "жёлтого" => 65535,  // RGB(255, 255, 0)
        "white" or "oq" or "белый" or "белым" or "белого" => 16777215,                                           // RGB(255, 255, 255)
        _ => throw new ToolException($"Unknown color '{raw}'. Use red, blue, green, black, white, or yellow.")
    };

    // Word WdColorIndex: wdBlack=1, wdBlue=2, wdBrightGreen=4, wdRed=6, wdYellow=7, wdWhite=8
    private static int WordHighlightIndex(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "black" or "qora" or "черный" or "чёрный" or "черным" or "чёрным" => 1,
        "blue" or "ko‘k" or "синий" or "синим" => 2,
        "green" or "yashil" or "зеленый" or "зелёный" or "зеленым" or "зелёным" => 4,
        "red" or "qizil" or "красный" or "красным" => 6,
        "yellow" or "sariq" or "желтый" or "жёлтый" or "желтым" or "жёлтым" => 7,
        "white" or "oq" or "белый" or "белым" => 8,
        _ => throw new ToolException($"Unknown color '{raw}'. Use red, blue, green, black, white, or yellow.")
    };

    private static string ToCase(string s, string mode) => mode switch
    {
        "upper" => s.ToUpperInvariant(),
        "lower" => s.ToLowerInvariant(),
        _ => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower(System.Globalization.CultureInfo.CurrentCulture))
    };

    private static object ChangeFontSize(dynamic f, int delta)
    {
        var raw = SafeDouble((object?)f.Size);
        if (raw is not { } b || b < 1 || b > 1000)
            throw new ToolException("Select text with a single font size first.");
        if (delta > 0 && b >= 400) throw new ToolException("Font is already at maximum size.");
        if (delta < 0 && b <= 1) throw new ToolException("Font is already at minimum size.");
        f.Size = Math.Clamp(b + delta, 1, 400);
        return Check(() => SafeDouble((object?)f.Size) is { } now && (delta > 0 ? now > b : now < b));
    }

    private static Func<bool> ExcelChangeCase(dynamic a, string mode)
    {
        dynamic sel = a.Selection;
        if ((int)sel.Areas.Count != 1) throw new ToolException("Select a single contiguous range first.");
        double count = Convert.ToDouble((object)sel.Cells.CountLarge);
        if (count > LiveOfficeRules.MaxCells) throw new ToolException($"Select at most {LiveOfficeRules.MaxCells} cells.");
        int n = (int)count;
        var changed = new List<(dynamic Cell, string Expected)>();
        for (int i = 1; i <= n; i++)
        {
            dynamic cell = sel.Cells[i];
            if ((bool)cell.HasFormula) continue;
            object? val = cell.Value2;
            if (val is string s && s.Length > 0)
            {
                if (s[0] is '=' or '+' or '-' or '@') continue; // keep text that Excel would re-parse as a formula/number
                string next = ToCase(s, mode);
                cell.Value2 = next;
                changed.Add((cell, next));
            }
        }
        if (changed.Count == 0) throw new ToolException("Select cells that contain plain text (not formulas or numbers).");
        return Check(() => changed.All(p => Convert.ToString((object?)p.Cell.Value2) == p.Expected));
    }

    private const string ColorsRx = "(?<color>qizil|ko‘k|yashil|qora|oq|sariq|red|blue|green|black|white|yellow|красный|синий|зел[её]ный|ч[её]рный|белый|ж[её]лтый|красным|синим|зел[её]ным|ч[её]рным|белым|ж[её]лтым)";

    private static IEnumerable<OfficeOp> FormatMore()
    {
        yield return new("format.italic", ["kursiv", "qiya qil", "make it italic", "text italic", "курсив"],
            P("(?:matnni )?(?:kursiv|qiya)(?: qil)?", "(?:make (?:it |the text )?)?italic(?:ize)?", "(?:сделай )?курсив(?:ом)?"),
            new("The selection is italic.", "Belgilangan matn kursiv qilindi.", "Выделенное стало курсивом."),
            [
                W((a, _) => { a.Selection.Font.Italic = -1; return Check(() => SafeOn((object?)a.Selection.Font.Italic)); }),
                X((a, _) => { a.Selection.Font.Italic = true; return Check(() => SafeOn((object?)a.Selection.Font.Italic)); }),
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Italic = -1; return Check(() => SafeOn((object?)f.Italic)); }),
            ]);

        yield return new("format.underline", ["tagiga chiz", "make it underline", "underlined", "underline text", "подчеркн", "подчёркн"],
            P("(?:matnni )?tagiga chiz(?:iq)?(?: qo‘y| qil)?", "(?:make (?:it |the text )?)?underlin(?:e|ed)", "(?:сделай )?подч[её]ркнут(?:ым)?|подчеркни(?: текст)?"),
            new("The selection is underlined.", "Belgilangan matn tagiga chizildi.", "Выделенное подчёркнуто."),
            [
                W((a, _) => { a.Selection.Font.Underline = 1; return Check(() => SafeInt((object?)a.Selection.Font.Underline) == 1); }), // wdUnderlineSingle = 1
                X((a, _) => { a.Selection.Font.Underline = 2; return Check(() => SafeInt((object?)a.Selection.Font.Underline) == 2); }), // xlUnderlineStyleSingle = 2
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Underline = -1; return Check(() => SafeOn((object?)f.Underline)); }),
            ]);

        yield return new("format.strikethrough", ["ustidan chiz", "strikethrough", "strike through", "зачеркн", "зачёркн"],
            P("(?:matnni )?ustidan chiz(?:iq)?(?: qo‘y| qil)?", "(?:make (?:it |the text )?)?strike ?through", "(?:сделай )?зач[её]ркнут(?:ым)?|зачеркни(?: текст)?"),
            new("The selection has strikethrough.", "Belgilangan matn ustidan chizildi.", "Выделенное зачёркнуто."),
            [
                W((a, _) => { a.Selection.Font.StrikeThrough = -1; return Check(() => SafeOn((object?)a.Selection.Font.StrikeThrough)); }),
                X((a, _) => { a.Selection.Font.Strikethrough = true; return Check(() => SafeOn((object?)a.Selection.Font.Strikethrough)); }),
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange2.Font; f.Strike = 1; return Check(() => SafeInt((object?)f.Strike) == 1); }), // msoSingleStrike = 1
            ]);

        yield return new("format.font_bigger", ["shriftni kattalashtir", "shriftni kattaroq", "bigger font", "larger font", "increase font", "увеличь шрифт", "шрифт больше"],
            P("shrift(?:ni| o‘lchamini)? (?:kattalashtir|kattaroq qil|oshir)", "(?:make (?:the )?font (?:bigger|larger)|increase (?:the )?font(?: size)?|bigger font)", "(?:увеличь шрифт|сделай шрифт (?:по)?больше|шрифт больше)"),
            new("The font is bigger.", "Shrift kattalashtirildi.", "Шрифт увеличен."),
            [
                W((a, _) => ChangeFontSize(a.Selection.Font, +2)),
                X((a, _) => ChangeFontSize(a.Selection.Font, +2)),
                S((a, _) => ChangeFontSize(a.ActiveWindow.Selection.TextRange.Font, +2)),
            ]);

        yield return new("format.font_smaller", ["shriftni kichraytir", "shriftni kichikroq", "smaller font", "decrease font", "уменьши шрифт", "шрифт меньше"],
            P("shrift(?:ni| o‘lchamini)? (?:kichraytir|kichikroq qil|kamaytir|pasaytir)", "(?:make (?:the )?font smaller|decrease (?:the )?font(?: size)?|smaller font)", "(?:уменьши шрифт|сделай шрифт (?:по)?меньше|шрифт меньше)"),
            new("The font is smaller.", "Shrift kichraytirildi.", "Шрифт уменьшен."),
            [
                W((a, _) => ChangeFontSize(a.Selection.Font, -2)),
                X((a, _) => ChangeFontSize(a.Selection.Font, -2)),
                S((a, _) => ChangeFontSize(a.ActiveWindow.Selection.TextRange.Font, -2)),
            ]);

        yield return new("format.font_name", ["shrift nomi", "shrift turini", "set font to", "change font to", "font family", "поменяй шрифт", "смени шрифт", "поставь шрифт"],
            P(@"shrift(?: turi| nomi)?ni (?<font>[a-zA-Z][a-zA-Z0-9 ]*?) (?:ga )?qil", @"(?:set|change) (?:the )?font(?: name| family)? to (?<font>[a-zA-Z][a-zA-Z0-9 ]*)", @"(?:поменяй|смени|поставь) шрифт(?: на)? (?<font>[a-zA-Z][a-zA-Z0-9 ]*)"),
            new("The font name is changed.", "Shrift turi o‘zgartirildi.", "Шрифт изменён."),
            [
                W((a, x) => { var n = x.Text("font"); dynamic f = a.Selection.Font; f.Name = n; return Check(() => string.Equals(((string)f.Name).Trim(), n, StringComparison.OrdinalIgnoreCase)); }),
                X((a, x) => { var n = x.Text("font"); dynamic f = a.Selection.Font; f.Name = n; return Check(() => string.Equals(((string)f.Name).Trim(), n, StringComparison.OrdinalIgnoreCase)); }),
                S((a, x) => { var n = x.Text("font"); dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Name = n; return Check(() => string.Equals(((string)f.Name).Trim(), n, StringComparison.OrdinalIgnoreCase)); }),
            ]) { Sample = new() { ["font"] = "Arial" } };

        yield return new("format.color", ["matn rangi", "shrift rangi", "matnni qizil", "matnni ko‘k", "matnni yashil", "matnni qora", "matnni oq", "matnni sariq", "text color", "font color", "color red", "color blue", "color green", "color black", "color white", "color yellow", "цвет текста", "цвет шрифта", "текст красн", "текст син", "текст зел", "текст черн", "текст чёрн", "текст бел", "текст желт", "текст жёлт"],
            P($"(?:matn(?:ni| rangini)?|shrift rangini) {ColorsRx}(?: rang(?:ga)?)? qil", $"(?:(?:set|change) (?:the )?(?:text|font) color(?: to)?|make (?:the )?text) {ColorsRx}", $"(?:сделай )?(?:цвет (?:текста|шрифта)|текст) {ColorsRx}"),
            new("The font color is changed.", "Matn rangi o‘zgartirildi.", "Цвет текста изменён."),
            [
                W((a, x) => { int c = ColorBgr(x.Text("color")); dynamic f = a.Selection.Font; f.Color = c; return Check(() => Convert.ToInt32((object)f.Color) == c); }),
                X((a, x) => { int c = ColorBgr(x.Text("color")); dynamic f = a.Selection.Font; f.Color = c; return Check(() => Convert.ToInt32((object)f.Color) == c); }),
                S((a, x) => { int c = ColorBgr(x.Text("color")); dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Color.RGB = c; return Check(() => Convert.ToInt32((object)f.Color.RGB) == c); }),
            ]) { Sample = new() { ["color"] = "red" } };

        yield return new("format.highlight", ["ajratib ko‘rsat", "katakni bo‘ya", "rang bilan belgi", "highlight in", "highlight it", "highlight text", "highlight the", "fill cell", "cell fill", "fill color", "выдели цветом", "залей ячейку", "заливка ячейки"],
            P($"(?:matnni |katakni )?{ColorsRx}(?: rang(?: bilan)?)? (?:ajratib ko‘rsat|bo‘ya|rangga bo‘ya)", $"(?:highlight(?: (?:it|the text))?(?: in)?|fill (?:the )?cell(?: with)?) {ColorsRx}", $"(?:выдели(?: текст)?|залей ячейку)(?: цветом)? {ColorsRx}"),
            new("The highlight or fill color is applied.", "Ajratish yoki bo‘yash rangi qo‘llandi.", "Выделение или заливка применена."),
            [
                W((a, x) => { int c = WordHighlightIndex(x.Text("color")); a.Selection.Range.HighlightColorIndex = c; return Check(() => Convert.ToInt32((object)a.Selection.Range.HighlightColorIndex) == c); }),
                X((a, x) => { int c = ColorBgr(x.Text("color")); a.Selection.Interior.Color = c; return Check(() => Convert.ToInt32((object)a.Selection.Interior.Color) == c); }),
                S((a, x) => { int c = ColorBgr(x.Text("color")); dynamic h = a.ActiveWindow.Selection.TextRange2.Font.Highlight; h.RGB = c; return Check(() => Convert.ToInt32((object)h.RGB) == c); }),
            ]) { Sample = new() { ["color"] = "yellow" } };

        yield return new("format.align_left", ["chapga tekisla", "align left", "выровняй по левому"],
            P("(?:matnni )?chapga tekisla", "align (?:it |text )?left", "(?:выровняй )?по левому краю"),
            new("Aligned left.", "Chapga tekislandi.", "Выровнено по левому краю."),
            [
                W((a, _) => { a.Selection.ParagraphFormat.Alignment = 0; return Check(() => Convert.ToInt32((object)a.Selection.ParagraphFormat.Alignment) == 0); }), // wdAlignParagraphLeft
                X((a, _) => { a.Selection.HorizontalAlignment = -4131; return Check(() => Convert.ToInt32((object)a.Selection.HorizontalAlignment) == -4131); }), // xlHAlignLeft
                S((a, _) => { dynamic p = a.ActiveWindow.Selection.TextRange.ParagraphFormat; p.Alignment = 1; return Check(() => Convert.ToInt32((object)p.Alignment) == 1); }), // ppAlignLeft
            ]);

        yield return new("format.align_center", ["markazga tekisla", "align center", "center align", "center text", "по центру"],
            P("(?:matnni )?markazga(?: tekisla)?", "(?:align (?:it |text )?center|center (?:align|the text|text))", "(?:выровняй )?по центру"),
            new("Aligned center.", "Markazga tekislandi.", "Выровнено по центру."),
            [
                W((a, _) => { a.Selection.ParagraphFormat.Alignment = 1; return Check(() => Convert.ToInt32((object)a.Selection.ParagraphFormat.Alignment) == 1); }), // wdAlignParagraphCenter
                X((a, _) => { a.Selection.HorizontalAlignment = -4108; return Check(() => Convert.ToInt32((object)a.Selection.HorizontalAlignment) == -4108); }), // xlHAlignCenter
                S((a, _) => { dynamic p = a.ActiveWindow.Selection.TextRange.ParagraphFormat; p.Alignment = 2; return Check(() => Convert.ToInt32((object)p.Alignment) == 2); }), // ppAlignCenter
            ]);

        yield return new("format.align_right", ["o‘ngga tekisla", "align right", "выровняй по правому"],
            P("(?:matnni )?o‘ngga tekisla", "align (?:it |text )?right", "(?:выровняй )?по правому краю"),
            new("Aligned right.", "O‘ngga tekislandi.", "Выровнено по правому краю."),
            [
                W((a, _) => { a.Selection.ParagraphFormat.Alignment = 2; return Check(() => Convert.ToInt32((object)a.Selection.ParagraphFormat.Alignment) == 2); }), // wdAlignParagraphRight
                X((a, _) => { a.Selection.HorizontalAlignment = -4152; return Check(() => Convert.ToInt32((object)a.Selection.HorizontalAlignment) == -4152); }), // xlHAlignRight
                S((a, _) => { dynamic p = a.ActiveWindow.Selection.TextRange.ParagraphFormat; p.Alignment = 3; return Check(() => Convert.ToInt32((object)p.Alignment) == 3); }), // ppAlignRight
            ]);

        yield return new("format.align_justify", ["ikki tomonga tekisla", "kenglik bo‘yicha tekisla", "justify text", "align justify", "по ширине"],
            P("(?:matnni )?(?:ikki tomonga|kenglik bo‘yicha) tekisla", "(?:justify (?:the )?(?:text|paragraph)|align justify)", "(?:выровняй )?по ширине"),
            new("Text is justified.", "Matn kenglik bo‘yicha tekislandi.", "Выровнено по ширине."),
            [
                W((a, _) => { a.Selection.ParagraphFormat.Alignment = 3; return Check(() => Convert.ToInt32((object)a.Selection.ParagraphFormat.Alignment) == 3); }), // wdAlignParagraphJustify
                X((a, _) => { a.Selection.HorizontalAlignment = -4130; return Check(() => Convert.ToInt32((object)a.Selection.HorizontalAlignment) == -4130); }), // xlHAlignJustify
                S((a, _) => { dynamic p = a.ActiveWindow.Selection.TextRange.ParagraphFormat; p.Alignment = 4; return Check(() => Convert.ToInt32((object)p.Alignment) == 4); }), // ppAlignJustify
            ]);

        yield return new("format.uppercase", ["katta harf", "bosh harf bilan", "uppercase", "upper case", "all caps", "заглавными", "верхний регистр"],
            P("(?:matnni )?(?:katta|bosh) harf(?:lar)?(?: bilan|ga o‘tkaz| qil)", "(?:make (?:it |the text )?)?(?:upper ?case|all caps)", "(?:сделай )?(?:заглавными|верхний регистр)"),
            new("Changed to uppercase.", "Katta harflarga o‘tkazildi.", "Переведено в верхний регистр."),
            [
                W((a, _) => { if ((int)a.Selection.End == (int)a.Selection.Start) throw new ToolException("Select some text first."); dynamic r = a.Selection.Range; r.Case = 1; return Check(() => SafeInt((object?)r.Case) == 1); }), // wdUpperCase = 1
                X((a, _) => ExcelChangeCase(a, "upper")),
                S((a, _) => { dynamic r = a.ActiveWindow.Selection.TextRange; var before = (string)r.Text; if (before.Length == 0) throw new ToolException("Select some text first."); var exp = before.ToUpperInvariant(); r.ChangeCase(3); return Check(() => (string)r.Text == exp); }), // ppCaseUpper = 3
            ]);

        yield return new("format.lowercase", ["kichik harf", "lowercase", "lower case", "строчными", "нижний регистр"],
            P("(?:matnni )?kichik harf(?:lar)?(?: bilan|ga o‘tkaz| qil)", "(?:make (?:it |the text )?)?lower ?case", "(?:сделай )?(?:строчными|нижний регистр)"),
            new("Changed to lowercase.", "Kichik harflarga o‘tkazildi.", "Переведено в нижний регистр."),
            [
                W((a, _) => { if ((int)a.Selection.End == (int)a.Selection.Start) throw new ToolException("Select some text first."); dynamic r = a.Selection.Range; r.Case = 0; return Check(() => SafeInt((object?)r.Case) == 0); }), // wdLowerCase = 0
                X((a, _) => ExcelChangeCase(a, "lower")),
                S((a, _) => { dynamic r = a.ActiveWindow.Selection.TextRange; var before = (string)r.Text; if (before.Length == 0) throw new ToolException("Select some text first."); var exp = before.ToLowerInvariant(); r.ChangeCase(2); return Check(() => (string)r.Text == exp); }), // ppCaseLower = 2
            ]);

        yield return new("format.titlecase", ["sarlavha registri", "har so‘z bosh harf", "title case", "capitalize each word", "как в предложениях", "каждое слово с заглавной"],
            P("(?:matnni )?(?:sarlavha registri(?:ga o‘tkaz| qil)|har so‘zni bosh harf bilan yoz)", "(?:make (?:it |the text )?)?(?:title case|capitalize each word)", "(?:сделай )?(?:каждое слово с заглавной(?: буквы)?|регистр как в заголовке)"),
            new("Changed to title case.", "Har so‘z bosh harfga o‘tkazildi.", "Каждое слово теперь с заглавной."),
            [
                W((a, _) => { if ((int)a.Selection.End == (int)a.Selection.Start) throw new ToolException("Select some text first."); dynamic r = a.Selection.Range; r.Case = 2; return Check(() => SafeInt((object?)r.Case) == 2); }), // wdTitleWord = 2
                X((a, _) => ExcelChangeCase(a, "title")),
                S((a, _) => { dynamic r = a.ActiveWindow.Selection.TextRange; var before = (string)r.Text; if (before.Length == 0) throw new ToolException("Select some text first."); var exp = ToCase(before, "title"); r.ChangeCase(4); return Check(() => (string)r.Text == exp); }), // ppCaseTitle = 4
            ]);

        yield return new("format.superscript", ["yuqori indeks", "darajaga ko‘tar", "superscript", "надстрочный"],
            P("(?:matnni )?(?:yuqori indeks(?:ga o‘tkaz| qil)?|darajaga ko‘tar)", "(?:make (?:it |the text )?)?superscript", "(?:сделай )?надстрочн(?:ым|ый)(?: текст)?"),
            new("Applied superscript.", "Yuqori indeks qo‘llandi.", "Применён надстрочный индекс."),
            [
                W((a, _) => { a.Selection.Font.Superscript = -1; return Check(() => SafeOn((object?)a.Selection.Font.Superscript)); }),
                X((a, _) => { a.Selection.Font.Superscript = true; return Check(() => SafeOn((object?)a.Selection.Font.Superscript)); }),
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Superscript = -1; return Check(() => SafeOn((object?)f.Superscript)); }),
            ]);

        yield return new("format.subscript", ["pastki indeks", "subscript", "подстрочный"],
            P("(?:matnni )?pastki indeks(?:ga o‘tkaz| qil)?", "(?:make (?:it |the text )?)?subscript", "(?:сделай )?подстрочн(?:ым|ый)(?: текст)?"),
            new("Applied subscript.", "Pastki indeks qo‘llandi.", "Применён подстрочный индекс."),
            [
                W((a, _) => { a.Selection.Font.Subscript = -1; return Check(() => SafeOn((object?)a.Selection.Font.Subscript)); }),
                X((a, _) => { a.Selection.Font.Subscript = true; return Check(() => SafeOn((object?)a.Selection.Font.Subscript)); }),
                S((a, _) => { dynamic f = a.ActiveWindow.Selection.TextRange.Font; f.Subscript = -1; return Check(() => SafeOn((object?)f.Subscript)); }),
            ]);

        // Kept after formatting ops so SelfTest clears the formatting applied above.
        yield return new("format.clear", ["formatni o‘chir", "formatlashni o‘chir", "formatni tozala", "katak formatini", "clear formatting", "remove formatting", "clear cell formats", "clear formats", "очисти формат", "убери формат", "сбрось формат"],
            P("(?:matn |katak )?(?:formatni|formatini|formatlashni) (?:o‘chir|tozala|olib tashla)", "(?:clear|remove) (?:all )?(?:the )?(?:cell )?format(?:ting|s)", "(?:очисти|убери|сбрось) формат(?:ирование|ы ячеек)?"),
            new("Formatting is cleared.", "Formatlash o‘chirildi.", "Форматирование очищено."),
            [
                W((a, _) =>
                {
                    a.Selection.ClearFormatting();
                    return Check(() => !SafeOn((object?)a.Selection.Font.Bold) && !SafeOn((object?)a.Selection.Font.Italic)
                        && SafeInt((object?)a.Selection.Font.Underline) == 0 && !SafeOn((object?)a.Selection.Font.StrikeThrough));
                }),
                X((a, _) =>
                {
                    a.Selection.ClearFormats();
                    return Check(() => !SafeOn((object?)a.Selection.Font.Bold) && !SafeOn((object?)a.Selection.Font.Italic)
                        && !SafeOn((object?)a.Selection.Font.Strikethrough));
                }),
                S((a, _) =>
                {
                    dynamic f = a.ActiveWindow.Selection.TextRange.Font;
                    f.Bold = 0; f.Italic = 0; f.Underline = 0; f.Superscript = 0; f.Subscript = 0;
                    dynamic f2 = a.ActiveWindow.Selection.TextRange2.Font;
                    f2.Strike = 0;
                    return Check(() => !SafeOn((object?)f.Bold) && !SafeOn((object?)f.Italic) && !SafeOn((object?)f.Underline) && SafeInt((object?)f2.Strike) == 0);
                }),
            ]) { Ask = OfficeAsk.Danger };
    }
}
