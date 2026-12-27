namespace Eychi.Services;

public static partial class OfficeCatalog
{
    private static IEnumerable<OfficeOp> WordMore() => WordPage().Concat(WordTables()).Concat(WordReview());

    private static dynamic WordTable(dynamic a)
    {
        if (!On((object)a.Selection.Information(12))) // wdWithInTable = 12
            throw new ToolException("Put the cursor inside a table first.");
        return a.Selection.Tables[1];
    }

    private static int CountText(string hay, string needle)
    {
        int count = 0, i = 0;
        while (needle.Length > 0 && (i = hay.IndexOf(needle, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        { count++; i += needle.Length; }
        return count;
    }

    private static object WordStyle(dynamic a, int styleId)
    {
        a.Selection.Range.Style = styleId;
        return Check(() => (string)a.Selection.Range.Style.NameLocal == (string)a.ActiveDocument.Styles[styleId].NameLocal);
    }

    private static object WordMargins(dynamic a, double top, double bottom, double left, double right)
    {
        dynamic ps = a.ActiveDocument.PageSetup;
        ps.TopMargin = top; ps.BottomMargin = bottom; ps.LeftMargin = left; ps.RightMargin = right;
        return Check(() => Math.Abs(Convert.ToDouble((object)ps.TopMargin) - top) < 1.0
            && Math.Abs(Convert.ToDouble((object)ps.BottomMargin) - bottom) < 1.0
            && Math.Abs(Convert.ToDouble((object)ps.LeftMargin) - left) < 1.0
            && Math.Abs(Convert.ToDouble((object)ps.RightMargin) - right) < 1.0);
    }

    private static IEnumerable<OfficeOp> WordPage()
    {
        yield return new("word.heading2", ["2-sarlavha", "heading 2", "заголовок 2"],
            P("(?:buni )?2-?sarlavha qil", "(?:make (?:it |this )?(?:a )?)?heading 2", "(?:сделай )?заголовок 2"),
            new("The line is now Heading 2.", "Qator 2-darajali sarlavha qilindi.", "Строка стала заголовком 2."),
            [W((a, _) => WordStyle(a, -3))]); // wdStyleHeading2 = -3

        yield return new("word.heading3", ["3-sarlavha", "heading 3", "заголовок 3"],
            P("(?:buni )?3-?sarlavha qil", "(?:make (?:it |this )?(?:a )?)?heading 3", "(?:сделай )?заголовок 3"),
            new("The line is now Heading 3.", "Qator 3-darajali sarlavha qilindi.", "Строка стала заголовком 3."),
            [W((a, _) => WordStyle(a, -4))]); // wdStyleHeading3 = -4

        yield return new("word.style_normal", ["oddiy matn", "normal text", "normal style", "обычный текст", "стиль обычный"],
            P("(?:buni )?oddiy matn(?: uslubi)?(?:ga o‘tkaz| qil)", "(?:make (?:it |this )?)?normal (?:text|style)", "(?:сделай )?(?:обычный текст|стиль обычный)"),
            new("Applied Normal style.", "Oddiy matn uslubi qo‘llandi.", "Применён стиль «Обычный»."),
            [W((a, _) => WordStyle(a, -1))]); // wdStyleNormal = -1

        yield return new("word.style_title", ["hujjat sarlavhasi", "title style", "стиль названия", "стиль заголовок"],
            P("(?:buni )?hujjat sarlavhasi(?: uslubi)?(?:ga o‘tkaz| qil)", "(?:apply |make (?:it |this )?)?title style", "(?:примени )?стиль (?:названия|заголовок)"),
            new("Applied Title style.", "Sarlavha uslubi qo‘llandi.", "Применён стиль «Название»."),
            [W((a, _) => WordStyle(a, -63))]); // wdStyleTitle = -63

        yield return new("word.bullets", ["belgili ro‘yxat", "nuqtali ro‘yxat", "bullet list", "bulleted list", "маркированный список"],
            P("(?:belgili|nuqtali) ro‘yxat(?: qil|ga aylantir)", "(?:make (?:it |a )?)?bullet(?:ed)? list", "(?:сделай )?маркированный список"),
            new("Applied bullet list.", "Belgili ro‘yxat qo‘llandi.", "Применён маркированный список."),
            [W((a, _) =>
            {
                dynamic lf = a.Selection.Range.ListFormat;
                if (Convert.ToInt32((object)lf.ListType) != 2) lf.ApplyBulletDefault(); // wdListBullet = 2
                return Check(() => Convert.ToInt32((object)a.Selection.Range.ListFormat.ListType) == 2);
            })]);

        yield return new("word.numbered", ["raqamli ro‘yxat", "numbered list", "нумерованный список"],
            P("raqamli ro‘yxat(?: qil|ga aylantir)", "(?:make (?:it |a )?)?numbered list", "(?:сделай )?нумерованный список"),
            new("Applied numbered list.", "Raqamli ro‘yxat qo‘llandi.", "Применён нумерованный список."),
            [W((a, _) =>
            {
                dynamic lf = a.Selection.Range.ListFormat;
                if (Convert.ToInt32((object)lf.ListType) != 3) lf.ApplyNumberDefault(); // wdListSimpleNumbering = 3
                return Check(() => Convert.ToInt32((object)a.Selection.Range.ListFormat.ListType) == 3);
            })]);

        yield return new("word.indent", ["abzasni sur", "indent paragraph", "increase indent", "увеличь отступ", "сделай отступ"],
            P("abzasni (?:o‘ngga )?sur", "(?:indent(?: (?:the |this )?paragraph)?|increase indent)", "(?:увеличь|сделай) отступ(?: абзаца)?"),
            new("Paragraph indented.", "Abzas surildi.", "Отступ увеличен."),
            [W((a, _) =>
            {
                dynamic pf = a.Selection.ParagraphFormat;
                double before = Convert.ToDouble((object)pf.LeftIndent);
                a.Selection.Paragraphs.Indent();
                return Check(() => Convert.ToDouble((object)a.Selection.ParagraphFormat.LeftIndent) > before);
            })]);

        yield return new("word.outdent", ["abzasni qaytar", "outdent paragraph", "decrease indent", "уменьши отступ", "убери отступ"],
            P("abzasni (?:chapga )?qaytar", "(?:outdent(?: (?:the |this )?paragraph)?|decrease indent)", "(?:уменьши|убери) отступ(?: абзаца)?"),
            new("Paragraph outdented.", "Abzas qaytarildi.", "Отступ уменьшен."),
            [W((a, _) =>
            {
                dynamic pf = a.Selection.ParagraphFormat;
                double before = Convert.ToDouble((object)pf.LeftIndent);
                if (before <= 0) throw new ToolException("Paragraph is already at zero indent.");
                a.Selection.Paragraphs.Outdent();
                return Check(() => Convert.ToDouble((object)a.Selection.ParagraphFormat.LeftIndent) < before);
            })]);

        yield return new("word.line_spacing", ["qator oralig‘i", "line spacing", "межстрочный интервал", "интервал между строк"],
            P(@"qator oralig‘i(?:ni)? (?<spacing>1[.,]5|1|2) ?(?:ga )?qil", @"(?:set )?line spacing (?:to )?(?<spacing>1[.,]5|1|2)", @"(?:поставь |сделай )?(?:межстрочный интервал|интервал между строками) (?<spacing>1[.,]5|1|2)"),
            new("Line spacing is updated.", "Qator oralig‘i o‘zgartirildi.", "Межстрочный интервал изменён."),
            [W((a, x) =>
            {
                var sp = x.Text("spacing").Replace(',', '.');
                int rule = sp switch { "1" => 0, "1.5" => 1, "2" => 2, _ => throw new ToolException("Line spacing must be 1, 1.5, or 2.") }; // wdLineSpaceSingle/1pt5/Double
                dynamic pf = a.Selection.ParagraphFormat;
                pf.LineSpacingRule = rule;
                return Check(() => Convert.ToInt32((object)pf.LineSpacingRule) == rule);
            })]) { Sample = new() { ["spacing"] = "1.5" } };

        yield return new("word.space_before", ["oldidan oralig‘", "oldidan bo‘sh joy", "space before", "интервал перед", "отступ сверху"],
            P(@"abzas oldidan (?:bo‘sh joy |oralig‘i )?(?<pt>\d{1,3}) ?(?:punkt|pt)? ?(?:ga )?qil", @"(?:set )?space before (?:to )?(?<pt>\d{1,3})(?: ?pt)?", @"(?:интервал перед абзацем|отступ сверху) (?<pt>\d{1,3})(?: ?пт)?"),
            new("Space before paragraph is set.", "Abzas oldidagi oraliq o‘zgartirildi.", "Интервал перед абзацем изменён."),
            [W((a, x) =>
            {
                int pt = x.Int("pt", 0, 200);
                dynamic pf = a.Selection.ParagraphFormat;
                pf.SpaceBefore = pt;
                return Check(() => Math.Abs(Convert.ToDouble((object)pf.SpaceBefore) - pt) < 0.5);
            })]) { Sample = new() { ["pt"] = "12" } };

        yield return new("word.space_after", ["keyin oralig‘", "keyin bo‘sh joy", "space after", "интервал после", "отступ снизу"],
            P(@"abzasdan keyin (?:bo‘sh joy |oralig‘i )?(?<pt>\d{1,3}) ?(?:punkt|pt)? ?(?:ga )?qil", @"(?:set )?space after (?:to )?(?<pt>\d{1,3})(?: ?pt)?", @"(?:интервал после абзаца|отступ снизу) (?<pt>\d{1,3})(?: ?пт)?"),
            new("Space after paragraph is set.", "Abzasdan keyingi oraliq o‘zgartirildi.", "Интервал после абзаца изменён."),
            [W((a, x) =>
            {
                int pt = x.Int("pt", 0, 200);
                dynamic pf = a.Selection.ParagraphFormat;
                pf.SpaceAfter = pt;
                return Check(() => Math.Abs(Convert.ToDouble((object)pf.SpaceAfter) - pt) < 0.5);
            })]) { Sample = new() { ["pt"] = "12" } };

        yield return new("word.page_break", ["sahifa uzilishi", "yangi sahifa boshla", "page break", "разрыв страницы"],
            P("(?:sahifa uzilishi qo‘sh|yangi sahifa boshla)", "(?:insert |add )?(?:a )?page break", "(?:вставь |добавь )?разрыв страницы"),
            new("Inserted a page break.", "Sahifa uzilishi qo‘shildi.", "Вставлен разрыв страницы."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                d.Repaginate();
                int before = d.ComputeStatistics(2); // wdStatisticPages = 2
                dynamic r = a.Selection.Range; r.Collapse(0); r.InsertBreak(7); // wdCollapseEnd = 0, wdPageBreak = 7
                return Check(() => { d.Repaginate(); return (int)d.ComputeStatistics(2) == before + 1; });
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.landscape", ["albom ko‘rinishi", "yotiq sahifa", "landscape orientation", "page landscape", "альбомная ориентация"],
            P("(?:albom ko‘rinishi(?:ga o‘tkaz| qil)|yotiq sahifa qil)", "(?:set |switch to |make (?:the )?)?(?:page )?landscape(?: orientation)?", "(?:сделай |поставь )?альбомн(?:ую|ая) ориентаци[юя]"),
            new("Page orientation is landscape.", "Sahifa albom ko‘rinishiga o‘tkazildi.", "Установлена альбомная ориентация."),
            [W((a, _) => { dynamic ps = a.ActiveDocument.PageSetup; ps.Orientation = 1; return Check(() => Convert.ToInt32((object)ps.Orientation) == 1); })]); // wdOrientLandscape = 1

        yield return new("word.portrait", ["kitob ko‘rinishi", "tik sahifa", "portrait orientation", "page portrait", "книжная ориентация"],
            P("(?:kitob ko‘rinishi(?:ga o‘tkaz| qil)|tik sahifa qil)", "(?:set |switch to |make (?:the )?)?(?:page )?portrait(?: orientation)?", "(?:сделай |поставь )?книжн(?:ую|ая) ориентаци[юя]"),
            new("Page orientation is portrait.", "Sahifa kitob ko‘rinishiga o‘tkazildi.", "Установлена книжная ориентация."),
            [W((a, _) => { dynamic ps = a.ActiveDocument.PageSetup; ps.Orientation = 0; return Check(() => Convert.ToInt32((object)ps.Orientation) == 0); })]); // wdOrientPortrait = 0

        yield return new("word.margins_normal", ["oddiy hoshiya", "normal margins", "обычные поля"],
            P("oddiy hoshiyalar(?: qil)?", "(?:set )?normal margins", "(?:поставь |сделай )?обычные поля"),
            new("Margins set to normal (1 inch).", "Hoshiyalar oddiy qilib qo‘yildi.", "Установлены обычные поля."),
            [W((a, _) => WordMargins(a, 72, 72, 72, 72))]);

        yield return new("word.margins_narrow", ["tor hoshiya", "narrow margins", "узкие поля"],
            P("tor hoshiyalar(?: qil)?", "(?:set )?narrow margins", "(?:поставь |сделай )?узкие поля"),
            new("Margins set to narrow (0.5 inch).", "Hoshiyalar tor qilib qo‘yildi.", "Установлены узкие поля."),
            [W((a, _) => WordMargins(a, 36, 36, 36, 36))]);

        yield return new("word.margins_wide", ["keng hoshiya", "wide margins", "широкие поля"],
            P("keng hoshiyalar(?: qil)?", "(?:set )?wide margins", "(?:поставь |сделай )?широкие поля"),
            new("Margins set to wide.", "Hoshiyalar keng qilib qo‘yildi.", "Установлены широкие поля."),
            [W((a, _) => WordMargins(a, 72, 72, 144, 144))]);

        yield return new("word.paper_a4", ["a4 qog‘oz", "a4 format", "a4 size", "paper a4", "формат а4", "формат a4", "бумага а4", "бумага a4"],
            P("(?:qog‘ozni |sahifani )?a4 (?:format(?:ga|ida)?|qog‘oz)(?: qil)?", "(?:set |change )?(?:paper|page)(?: size)?(?: to)? a4", "(?:поставь |сделай )?(?:формат|бумага) [aа]4"),
            new("Paper size is set to A4.", "Qog‘oz o‘lchami A4 qilindi.", "Установлен формат бумаги A4."),
            [W((a, _) => { dynamic ps = a.ActiveDocument.PageSetup; ps.PaperSize = 7; return Check(() => Convert.ToInt32((object)ps.PaperSize) == 7); })]); // wdPaperA4 = 7

        yield return new("word.columns", ["ikki ustun", "bir ustun", "2 ustun", "1 ustun", "2 columns", "1 column", "two columns", "one column", "2 колонки", "1 колонка", "две колонки", "одна колонка"],
            P(@"(?<n>1|2|bir|ikki) ?ustun(?:li|ga| qil|li qil)", @"(?:set |make (?:it )?)?(?<n>1|2|one|two) columns?", @"(?:сделай |поставь )?(?<n>1|2|одн[ау]|две) колонк[уиа]?"),
            new("Column layout updated.", "Ustunlar soni o‘zgartirildi.", "Число колонок изменено."),
            [W((a, x) =>
            {
                int n = x.Text("n").ToLowerInvariant() switch { "1" or "bir" or "one" or "одна" or "одну" => 1, "2" or "ikki" or "two" or "две" => 2, _ => throw new ToolException("Use 1 or 2 columns.") };
                dynamic cols = a.ActiveDocument.PageSetup.TextColumns;
                cols.SetCount(n);
                return Check(() => Convert.ToInt32((object)cols.Count) == n);
            })]) { Sample = new() { ["n"] = "2" } };

        yield return new("word.page_numbers", ["sahifa raqam", "page numbers", "page number", "номера страниц", "нумерация страниц"],
            P("sahifa raqam(?:larini|ini) qo‘sh", "(?:insert |add )?page numbers?", "(?:вставь |добавь )?(?:номера страниц|нумерацию страниц)"),
            new("Page numbers added.", "Sahifa raqamlari qo‘shildi.", "Номера страниц добавлены."),
            [W((a, _) =>
            {
                dynamic pn = a.ActiveDocument.Sections[1].Footers[1].PageNumbers; // wdHeaderFooterPrimary = 1
                int before = pn.Count;
                pn.Add(2, true); // wdAlignPageNumberRight = 2, FirstPage = true
                return Check(() => (int)a.ActiveDocument.Sections[1].Footers[1].PageNumbers.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.header_text", ["yuqori kolontitul", "header text", "set header", "верхний колонтитул"],
            P(@"yuqori kolontitul(?:ga)? (?<text>.+?) (?:deb )?yoz", @"(?:set )?(?:the )?(?:header text|header)(?: to)? (?<text>.+)", @"верхний колонтитул (?<text>.+)"),
            new("Header text is set.", "Yuqori kolontitul yozildi.", "Верхний колонтитул установлен."),
            [W((a, x) =>
            {
                var t = x.Text("text");
                dynamic r = a.ActiveDocument.Sections[1].Headers[1].Range; // wdHeaderFooterPrimary = 1
                r.Text = t;
                return Check(() => ((string)r.Text).Contains(t, StringComparison.Ordinal));
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Eychi header" } };

        yield return new("word.footer_text", ["pastki kolontitul", "footer text", "set footer", "document footer", "нижний колонтитул"],
            P(@"(?:hujjat )?pastki kolontitul(?:ga)? (?<text>.+?) (?:deb )?yoz", @"(?:set )?(?:the )?(?:document footer|footer text|footer)(?: to)? (?<text>.+)", @"нижний колонтитул (?<text>.+)"),
            new("Footer text is set.", "Pastki kolontitul yozildi.", "Нижний колонтитул установлен."),
            [W((a, x) =>
            {
                var t = x.Text("text");
                dynamic r = a.ActiveDocument.Sections[1].Footers[1].Range; // wdHeaderFooterPrimary = 1
                r.Text = t;
                return Check(() => ((string)r.Text).Contains(t, StringComparison.Ordinal));
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Eychi footer" } };

        yield return new("word.toc_insert", ["mundarija qo‘sh", "mundarija yarat", "table of contents", "вставь оглавление", "добавь оглавление"],
            P("mundarija (?:qo‘sh|yarat)", "(?:insert |add )?(?:a )?table of contents", "(?:вставь |добавь )?оглавление"),
            new("Table of contents inserted.", "Mundarija qo‘shildi.", "Оглавление добавлено."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument; int before = d.TablesOfContents.Count;
                dynamic r = a.Selection.Range; r.Collapse(0);
                d.TablesOfContents.Add(r, true, 1, 3); // UseHeadingStyles=true, Upper=1, Lower=3
                return Check(() => (int)d.TablesOfContents.Count == before + 1);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.toc_update", ["mundarijani yangila", "update table of contents", "обнови оглавление"],
            P("mundarijani yangila", "update (?:the )?table of contents", "обнови оглавление"),
            new("Table of contents updated.", "Mundarija yangilandi.", "Оглавление обновлено."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                if ((int)d.TablesOfContents.Count == 0) throw new ToolException("No table of contents found.");
                d.TablesOfContents[1].Update();
                return null;
            })]);
    }

    private static IEnumerable<OfficeOp> WordTables()
    {
        yield return new("word.table_add_row_above", ["tepasiga qator", "row above", "строку сверху", "строку выше"],
            P("(?:jadval )?tepasiga qator qo‘sh", "(?:add|insert) (?:a )?row above", "(?:добавь|вставь) строку (?:сверху|выше)"),
            new("Added a row above.", "Tepaga qator qo‘shildi.", "Строка добавлена сверху."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Rows.Count;
                a.Selection.InsertRowsAbove();
                return Check(() => (int)t.Rows.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.table_add_row_below", ["pastiga qator", "row below", "строку снизу", "строку ниже"],
            P("(?:jadval )?pastiga qator qo‘sh", "(?:add|insert) (?:a )?row below", "(?:добавь|вставь) строку (?:снизу|ниже)"),
            new("Added a row below.", "Pastga qator qo‘shildi.", "Строка добавлена снизу."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Rows.Count;
                a.Selection.InsertRowsBelow();
                return Check(() => (int)t.Rows.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.table_add_col_left", ["chapiga ustun", "column left", "столбец слева"],
            P("(?:jadval )?chapiga ustun qo‘sh", "(?:add|insert) (?:a )?column(?: to the)? left", "(?:добавь|вставь) столбец слева"),
            new("Added a column to the left.", "Chapga ustun qo‘shildi.", "Столбец добавлен слева."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Columns.Count;
                a.Selection.InsertColumns();
                return Check(() => (int)t.Columns.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.table_add_col_right", ["o‘ngiga ustun", "column right", "столбец справа"],
            P("(?:jadval )?o‘ngiga ustun qo‘sh", "(?:add|insert) (?:a )?column(?: to the)? right", "(?:добавь|вставь) столбец справа"),
            new("Added a column to the right.", "O‘ngga ustun qo‘shildi.", "Столбец добавлен справа."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Columns.Count;
                a.Selection.InsertColumnsRight();
                return Check(() => (int)t.Columns.Count > before);
            })]) { Ask = OfficeAsk.Yes };

        yield return new("word.table_delete_row", ["jadval qatorini o‘chir", "jadvaldagi qatorni o‘chir", "delete table row", "удали строку таблицы", "удали строку в таблице"],
            P("jadval(?:dagi)? qator(?:i)?ni o‘chir", "delete (?:the |this )?table row", "удали строку (?:в )?таблиц[ые]"),
            new("Deleted the table row.", "Jadval qatori o‘chirildi.", "Строка таблицы удалена."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Rows.Count;
                a.Selection.Rows.Delete();
                return Check(() => !On((object)a.Selection.Information(12)) || (int)t.Rows.Count < before);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.table_delete_col", ["jadval ustunini o‘chir", "jadvaldagi ustunni o‘chir", "delete table column", "удали столбец таблицы", "удали столбец в таблице"],
            P("jadval(?:dagi)? ustun(?:i)?ni o‘chir", "delete (?:the |this )?table column", "удали столбец (?:в )?таблиц[ые]"),
            new("Deleted the table column.", "Jadval ustuni o‘chirildi.", "Столбец таблицы удалён."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a); int before = t.Columns.Count;
                a.Selection.Columns.Delete();
                return Check(() => !On((object)a.Selection.Information(12)) || (int)t.Columns.Count < before);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.table_delete", ["jadvalni o‘chir", "delete table", "delete this table", "удали таблицу"],
            P("(?:shu |bu )?jadvalni o‘chir", "delete (?:the |this )?table", "удали (?:эту )?таблицу"),
            new("Deleted the table.", "Jadval o‘chirildi.", "Таблица удалена."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument; int before = d.Tables.Count;
                WordTable(a).Delete();
                return Check(() => (int)d.Tables.Count == before - 1);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.table_autofit", ["jadvalni moslashtir", "autofit table", "автоподбор таблицы"],
            P("jadvalni (?:mazmuniga )?moslashtir", "autofit (?:the |this )?table", "автоподбор (?:ширины )?таблицы"),
            new("Table autofitted to content.", "Jadval mazmuniga moslashtirildi.", "Выполнен автоподбор таблицы."),
            [W((a, _) => { WordTable(a).AutoFitBehavior(1); return null; })]); // wdAutoFitContent = 1

        yield return new("word.table_borders_on", ["jadval chegaralarini yoq", "table borders on", "включи границы таблицы", "покажи границы таблицы"],
            P("jadval chegaralarini (?:yoq|ko‘rsat)", "(?:turn )?table borders on|show table borders", "(?:включи|покажи) границы таблицы"),
            new("Table borders turned on.", "Jadval chegaralari yoqildi.", "Границы таблицы включены."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a);
                t.Borders.Enable = 1; // wdLineStyleSingle = 1
                return Check(() => { int v = Convert.ToInt32((object)t.Borders.Enable); return v != 0 && v != 9999999; });
            })]);

        yield return new("word.table_borders_off", ["jadval chegaralarini o‘chir", "table borders off", "убери границы таблицы", "выключи границы таблицы"],
            P("jadval chegaralarini (?:o‘chir|yashir)", "(?:turn )?table borders off|hide table borders", "(?:убери|выключи|скрой) границы таблицы"),
            new("Table borders turned off.", "Jadval chegaralari o‘chirildi.", "Границы таблицы убраны."),
            [W((a, _) =>
            {
                dynamic t = WordTable(a);
                t.Borders.Enable = 0;
                return Check(() => Convert.ToInt32((object)t.Borders.Enable) == 0);
            })]);

        yield return new("word.table_bold_header", ["sarlavha qatorini qalin", "bold header row", "жирная строка заголовка", "заголовок таблицы жирным"],
            P("(?:jadval )?sarlavha qatorini qalin qil", "(?:make )?(?:the )?(?:bold )?header row(?: bold)?", "(?:сделай )?(?:жирн(?:ую|ая) строк[уа] заголовка|заголовок таблицы жирным)"),
            new("Table header row is bold.", "Jadval sarlavha qatori qalin qilindi.", "Строка заголовка таблицы стала жирной."),
            [W((a, _) =>
            {
                dynamic r = WordTable(a).Rows[1];
                r.Range.Font.Bold = -1;
                r.HeadingFormat = -1;
                return Check(() => On((object)r.Range.Font.Bold) && On((object)r.HeadingFormat));
            })]);

        yield return new("format.merge_cells", ["kataklarni birlashtir", "merge cells", "merge selected cells", "объедини ячейки"],
            P("(?:belgilangan |jadval )?kataklar(?:ni)? birlashtir", "merge (?:the |selected |table )?cells", "объедини (?:выделенные )?ячейки(?: таблицы)?"),
            new("Merged the selected cells.", "Belgilangan kataklar birlashtirildi.", "Выделенные ячейки объединены."),
            [
                W((a, _) =>
                {
                    if (!On((object)a.Selection.Information(12))) throw new ToolException("Select table cells first.");
                    int before = a.Selection.Cells.Count;
                    if (before < 2) throw new ToolException("Select at least 2 cells to merge.");
                    a.Selection.Cells.Merge();
                    return Check(() => (int)a.Selection.Cells.Count < before);
                }),
                X((a, _) =>
                {
                    dynamic sel = a.Selection;
                    if ((int)sel.Areas.Count != 1) throw new ToolException("Select a single contiguous range to merge.");
                    if (Convert.ToDouble((object)sel.Cells.CountLarge) < 2) throw new ToolException("Select at least 2 cells to merge.");
                    if (Convert.ToDouble((object)a.Application.WorksheetFunction.CountA(sel)) > 1)
                        throw new ToolException("More than one selected cell has data; merging would discard the other values. Clear them first.");
                    sel.Merge();
                    return Check(() => SafeOn((object?)a.Selection.MergeCells));
                }),
            ]) { Ask = OfficeAsk.Danger };
    }

    private static IEnumerable<OfficeOp> WordReview()
    {
        yield return new("word.find", ["so‘zini top", "find word", "найди слово"],
            P(@"(?<text>.+?) so‘zini top", @"find (?:the )?word (?<text>.+)", @"найди слово (?<text>.+)"),
            new("Found and selected the word.", "So‘z topildi va belgilandi.", "Слово найдено и выделено."),
            [W((a, x) =>
            {
                var text = x.Text("text");
                dynamic f = a.Selection.Find;
                f.ClearFormatting();
                f.MatchCase = false; f.MatchWholeWord = false; f.MatchWildcards = false; f.MatchSoundsLike = false; f.MatchAllWordForms = false;
                f.Text = text;
                f.Forward = true;
                f.Wrap = 1; // wdFindContinue = 1
                if (!(bool)f.Execute()) throw new ToolException($"'{text}' was not found.");
                return Check(() => ((string)a.Selection.Text).Trim().Equals(text, StringComparison.OrdinalIgnoreCase));
            })]) { Sample = new() { ["text"] = "test" } };

        yield return new("word.replace_all", ["o‘rniga almashtir", "hamma joyda almashtir", "replace all", "замени все", "замени всё"],
            P(@"(?<find>.+?) o‘rniga (?<replace>.+?) (?:deb )?almashtir", @"replace all (?<find>.+?) with (?<replace>.+)", @"замени вс[её] (?<find>.+?) на (?<replace>.+)"),
            new("Replaced all occurrences.", "Barcha mos kelgan joylar almashtirildi.", "Все совпадения заменены."),
            [W((a, x) =>
            {
                var find = x.Text("find"); var to = x.Text("replace");
                dynamic d = a.ActiveDocument;
                string before = (string)d.Content.Text;
                if (CountText(before, find) == 0) throw new ToolException($"'{find}' was not found.");
                dynamic f = d.Content.Find;
                f.ClearFormatting();
                f.Replacement.ClearFormatting();
                // Execute(FindText, MatchCase, MatchWholeWord, MatchWildcards, MatchSoundsLike, MatchAllWordForms, Forward, Wrap, Format, ReplaceWith, Replace)
                f.Execute(find, false, false, false, false, false, true, 1, false, to, 2); // wdFindContinue=1, wdReplaceAll=2
                return Check(() => { string after = (string)d.Content.Text; return after != before && after.Contains(to, StringComparison.Ordinal); });
            })]) { Ask = OfficeAsk.Danger, Sample = new() { ["find"] = "Eychi", ["replace"] = "Sample" } };

        yield return new("word.select_all", ["hammasini tanla", "hammasini belgila", "select all", "выдели всё", "выдели все", "выбрать всё", "выбрать все"],
            P("(?:hammasini|barchasini) (?:tanla|belgila)", "select all(?: text)?", "(?:выдели|выбери) вс[её]"),
            new("Selected the whole document.", "Butun hujjat belgilandi.", "Выделен весь документ."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                d.Content.Select();
                return Check(() => (int)a.Selection.End >= (int)d.Content.End - 1);
            })]);

        yield return new("word.select_paragraph", ["abzasni tanla", "abzasni belgila", "select paragraph", "выдели абзац"],
            P("(?:shu |bu )?abzasni (?:tanla|belgila)", "select (?:the |this )?paragraph", "выдели (?:этот )?абзац"),
            new("Selected the paragraph.", "Abzas belgilandi.", "Абзац выделен."),
            [W((a, _) =>
            {
                a.Selection.Paragraphs[1].Range.Select();
                return Check(() => (int)a.Selection.End > (int)a.Selection.Start);
            })]);

        yield return new("word.goto_start", ["hujjat boshiga", "boshiga o‘t", "go to start", "start of document", "в начало документа"],
            P("(?:hujjat )?boshiga (?:o‘t|qayt)", "go to (?:the )?(?:start|beginning)(?: of (?:the )?document)?", "(?:перейди )?в начало документа"),
            new("Moved to the start of the document.", "Hujjat boshiga o‘tildi.", "Курсор в начале документа."),
            [W((a, _) => { a.Selection.HomeKey(6, 0); return Check(() => (int)a.Selection.Start == 0); })]); // wdStory=6, wdMove=0

        yield return new("word.goto_end", ["hujjat oxiriga", "oxiriga o‘t", "go to end", "end of document", "в конец документа"],
            P("(?:hujjat )?oxiriga (?:o‘t|bor)", "go to (?:the )?end(?: of (?:the )?document)?", "(?:перейди )?в конец документа"),
            new("Moved to the end of the document.", "Hujjat oxiriga o‘tildi.", "Курсор в конце документа."),
            [W((a, _) =>
            {
                a.Selection.EndKey(6, 0); // wdStory=6, wdMove=0
                return Check(() => (int)a.Selection.End >= (int)a.ActiveDocument.Content.End - 1);
            })]);

        yield return new("word.goto_page", ["sahifaga o‘t", "go to page", "перейди на страницу"],
            P(@"(?<page>\d{1,4})[- ]?sahifaga o‘t", @"go to page (?<page>\d{1,4})", @"перейди на страницу (?<page>\d{1,4})"),
            new("Moved to the requested page.", "Kerakli sahifaga o‘tildi.", "Перешёл на нужную страницу."),
            [W((a, x) =>
            {
                int page = x.Int("page", 1, 10000);
                dynamic d = a.ActiveDocument; d.Repaginate();
                int total = d.ComputeStatistics(2); // wdStatisticPages=2
                if (page > total) throw new ToolException($"This document only has {total} page(s).");
                a.Selection.GoTo(1, 1, page); // wdGoToPage=1, wdGoToAbsolute=1
                return Check(() => SafeInt((object?)a.Selection.Information(3)) == page); // wdActiveEndPageNumber=3
            })]) { Sample = new() { ["page"] = "1" } };

        yield return new("word.page_count", ["nechta sahifa", "page count", "how many pages", "сколько страниц"],
            P("(?:hujjatda )?nechta sahifa(?: bor)?", "(?:page count|how many pages(?: are there)?)", "сколько страниц(?: в документе)?"),
            new("", "", ""),
            [W((a, _) => { dynamic d = a.ActiveDocument; d.Repaginate(); return $"{(int)d.ComputeStatistics(2)}"; })]); // wdStatisticPages=2

        yield return new("word.char_count", ["nechta belgi", "character count", "how many characters", "сколько символов"],
            P("(?:hujjatda )?nechta belgi(?: bor)?", "(?:character count|how many characters(?: are there)?)", "сколько символов(?: в документе)?"),
            new("", "", ""),
            [W((a, _) => $"{(int)a.ActiveDocument.ComputeStatistics(3)}")]); // wdStatisticCharacters=3

        yield return new("word.spelling_count", ["imlo xato", "spelling error", "spelling mistakes", "орфографическ"],
            P("(?:nechta )?imlo xato(?:si|lar)?(?: bor)?", "(?:spelling error count|how many spelling (?:errors|mistakes))", "сколько орфографических ошибок"),
            new("", "", ""),
            [W((a, _) => $"{(int)a.ActiveDocument.SpellingErrors.Count}")]);

        yield return new("word.add_comment", ["izoh qo‘sh", "sharh qo‘sh", "add comment", "добавь комментарий"],
            P(@"(?:izoh|sharh) qo‘sh:? (?<text>.+)", @"add (?:a )?comment:? (?<text>.+)", @"добавь комментарий:? (?<text>.+)"),
            new("Added a comment.", "Izoh qo‘shildi.", "Комментарий добавлен."),
            [W((a, x) =>
            {
                var text = x.Text("text");
                dynamic d = a.ActiveDocument; int before = d.Comments.Count;
                d.Comments.Add(a.Selection.Range, text);
                return Check(() => (int)d.Comments.Count == before + 1);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Check this" } };

        yield return new("word.delete_all_comments", ["barcha izohlarni o‘chir", "hamma izohlarni o‘chir", "delete all comments", "удали все комментарии"],
            P("(?:barcha|hamma) izohlarni o‘chir", "delete all comments", "удали все комментарии"),
            new("Deleted all comments.", "Barcha izohlar o‘chirildi.", "Все комментарии удалены."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                if ((int)d.Comments.Count == 0) throw new ToolException("There are no comments to delete.");
                d.DeleteAllComments();
                return Check(() => (int)d.Comments.Count == 0);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.track_on", ["o‘zgarishlarni kuzatishni yoq", "track changes on", "turn on track changes", "включи отслеживание изменений"],
            P("o‘zgarishlarni kuzatishni yoq", "(?:turn on track changes|track changes on|enable track changes)", "включи отслеживание изменений"),
            new("Track changes is on.", "O‘zgarishlarni kuzatish yoqildi.", "Отслеживание изменений включено."),
            [W((a, _) => { dynamic d = a.ActiveDocument; d.TrackRevisions = true; return Check(() => On((object)d.TrackRevisions)); })]);

        yield return new("word.accept_all_changes", ["barcha o‘zgarishlarni qabul qil", "accept all changes", "прими все изменения"],
            P("(?:barcha|hamma) o‘zgarishlarni qabul qil", "accept all changes", "прими все изменения"),
            new("Accepted all tracked changes.", "Barcha o‘zgarishlar qabul qilindi.", "Все изменения приняты."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                if ((int)d.Revisions.Count == 0) throw new ToolException("There are no tracked changes to accept.");
                d.AcceptAllRevisions();
                return Check(() => (int)d.Revisions.Count == 0);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.reject_all_changes", ["barcha o‘zgarishlarni rad et", "reject all changes", "отклони все изменения"],
            P("(?:barcha|hamma) o‘zgarishlarni rad et", "reject all changes", "отклони все изменения"),
            new("Rejected all tracked changes.", "Barcha o‘zgarishlar rad etildi.", "Все изменения отклонены."),
            [W((a, _) =>
            {
                dynamic d = a.ActiveDocument;
                if ((int)d.Revisions.Count == 0) throw new ToolException("There are no tracked changes to reject.");
                d.RejectAllRevisions();
                return Check(() => (int)d.Revisions.Count == 0);
            })]) { Ask = OfficeAsk.Danger };

        yield return new("word.track_off", ["o‘zgarishlarni kuzatishni o‘chir", "track changes off", "turn off track changes", "выключи отслеживание изменений"],
            P("o‘zgarishlarni kuzatishni o‘chir", "(?:turn off track changes|track changes off|disable track changes)", "выключи отслеживание изменений"),
            new("Track changes is off.", "O‘zgarishlarni kuzatish o‘chirildi.", "Отслеживание изменений выключено."),
            [W((a, _) => { dynamic d = a.ActiveDocument; d.TrackRevisions = false; return Check(() => !On((object)d.TrackRevisions)); })]);

        yield return new("word.insert_date", ["bugungi sanani qo‘sh", "sanani qo‘sh", "insert date", "today‘s date", "вставь дату", "сегодняшнюю дату"],
            P("(?:bugungi )?sanani (?:qo‘sh|yoz)", "insert (?:today‘s |the )?date", "вставь (?:сегодняшнюю )?дату"),
            new("Inserted today's date.", "Bugungi sana qo‘shildi.", "Сегодняшняя дата вставлена."),
            [W((a, _) =>
            {
                dynamic r = a.Selection.Range; r.Collapse(0);
                var dt = DateTime.Now.ToString("yyyy-MM-dd");
                r.InsertAfter(dt);
                return Check(() => ((string)a.ActiveDocument.Content.Text).Contains(dt, StringComparison.Ordinal));
            })]) { Ask = OfficeAsk.Yes };
    }
}
