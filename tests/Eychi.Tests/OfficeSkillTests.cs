using Eychi.Models;
using Eychi.Services;

public static class OfficeSkillTests
{
    sealed class No : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(false); }
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };

    public static async Task Run()
    {
        var reg = SkillRegistry.Standard();
        string Ids(string say) => reg.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";
        Check(Ids("Wordga salom deb yoz") == "office.word_write:salom", "office: write in Word");
        Check(Ids("A1 ga 100 yoz") == "office.excel_cell:A1,100", "office: one Excel cell");
        Check(Ids("yangi slayd qo‘sh") == "ppt.new_slide:" && Ids("write a report about water") == "-", "office: a new slide; a whole report stays with the AI");
        Check(OfficeSkills.IsApp("test eychi [Compatibility Mode] - Word", "Word") && !OfficeSkills.IsApp("How to use Word - Google Chrome", "Word"), "office: only a real Word window");

        // every row: unique id, a sample for each argument, and its own phrases reach it
        var rows = OfficeCatalog.All().ToList();
        Check(rows.Select(o => o.Id).Distinct().Count() == rows.Count && rows.All(o => o.Keywords.Length > 0 && o.Apps.Length > 0), "catalog: ids are unique, every row has keywords");
        Check(rows.All(o => o.Phrases.All(p => System.Text.RegularExpressions.Regex.Matches(p.Pattern, @"\(\?<(\w+)>").All(m => o.Sample.ContainsKey(m.Groups[1].Value)))), "catalog: every argument has a sample");
        Check(Ids("qalin qil") == "format.bold:" && Ids("shrift 16 ga qil") == "format.font_size:16" && Ids("3 ga 4 jadval qo‘sh") == "word.insert_table:3,4"
              && Ids("pdf qil") == "file.export_pdf:" && Ids("slaydni o‘chir") == "ppt.delete_slide:", "catalog: phrases reach their rows");

        foreach (var ordinary in new[] { "talabalar jadvalini tuz", "davom et, baholarni qo‘sh", "save the document and email it", "сделай отчет по таблице из файла" })
            Check(!SkillRegistry.Standard().MightRoute(ordinary), $"catalog: keywords stay specific for '{ordinary}'");

        // one sentence per language for every row: add yours here
        var examples = new (string Id, string[] Say)[]
        {
            ("format.bold", ["qalin qil", "make it bold", "жирным"]),
            ("format.font_size", ["shrift 16 ga qil", "font size 16", "размер шрифта 16"]),
            ("file.save", ["hujjatni saqla", "save the workbook", "сохрани презентацию"]),
            ("file.export_pdf", ["pdf qil", "save as pdf", "сохрани в pdf"]),
            ("word.heading1", ["sarlavha qil", "heading 1", "заголовок 1"]),
            ("word.insert_table", ["3 ga 4 jadval qo‘sh", "insert a 3 by 4 table", "вставь таблицу 3 на 4"]),
            ("word.word_count", ["nechta so‘z", "word count", "сколько слов"]),
            ("excel.autofit", ["ustunlarni moslashtir", "autofit columns", "подгони ширину столбцов"]),
            ("excel.new_sheet", ["yangi list qo‘sh", "add a new sheet", "добавь новый лист"]),
            ("excel.delete_rows", ["qatorni o‘chir", "delete row", "удали строку"]),
            ("ppt.new_slide", ["yangi slayd qo‘sh", "new slide", "новый слайд"]),
            ("ppt.title", ["slayd sarlavhasiga Reja deb yoz", "slide title Plan", "заголовок слайда План"]),
            ("ppt.slide_count", ["nechta slayd", "how many slides", "сколько слайдов"]),
            ("ppt.delete_slide", ["slaydni o‘chir", "delete slide", "удали слайд"]),
            ("format.italic", ["kursiv qil", "make it italic", "сделай курсивом"]),
            ("format.underline", ["tagiga chiz", "underline", "подчеркни"]),
            ("format.strikethrough", ["ustidan chiz", "strikethrough", "зачеркни текст"]),
            ("format.font_bigger", ["shriftni kattalashtir", "bigger font", "увеличь шрифт"]),
            ("format.font_smaller", ["shriftni kichraytir", "smaller font", "уменьши шрифт"]),
            ("format.font_name", ["shrift turini Arial qil", "set font to Arial", "поставь шрифт Arial"]),
            ("format.color", ["matnni qizil rangga qil", "make text red", "цвет текста красный"]),
            ("format.highlight", ["matnni sariq rang bilan ajratib ko‘rsat", "highlight in yellow", "выдели текст жёлтым"]),
            ("format.align_left", ["chapga tekisla", "align left", "выровняй по левому краю"]),
            ("format.align_center", ["markazga tekisla", "align center", "выровняй по центру"]),
            ("format.align_right", ["o‘ngga tekisla", "align right", "выровняй по правому краю"]),
            ("format.align_justify", ["kenglik bo‘yicha tekisla", "justify text", "выровняй по ширине"]),
            ("format.uppercase", ["katta harflarga o‘tkaz", "uppercase", "верхний регистр"]),
            ("format.lowercase", ["kichik harflarga o‘tkaz", "lowercase", "нижний регистр"]),
            ("format.titlecase", ["sarlavha registriga o‘tkaz", "title case", "каждое слово с заглавной"]),
            ("format.superscript", ["yuqori indeks qil", "superscript", "сделай надстрочным"]),
            ("format.subscript", ["pastki indeks qil", "subscript", "сделай подстрочным"]),
            ("format.clear", ["formatni o‘chir", "clear formatting", "очисти форматирование"]),
            ("word.heading2", ["2-sarlavha qil", "heading 2", "заголовок 2"]),
            ("word.heading3", ["3-sarlavha qil", "heading 3", "заголовок 3"]),
            ("word.style_normal", ["oddiy matn qil", "normal text", "обычный текст"]),
            ("word.style_title", ["hujjat sarlavhasi qil", "title style", "стиль названия"]),
            ("word.bullets", ["belgili ro‘yxat qil", "bullet list", "маркированный список"]),
            ("word.numbered", ["raqamli ro‘yxat qil", "numbered list", "нумерованный список"]),
            ("word.indent", ["abzasni sur", "increase indent", "увеличь отступ"]),
            ("word.outdent", ["abzasni qaytar", "decrease indent", "уменьши отступ"]),
            ("word.line_spacing", ["qator oralig‘ini 1.5 ga qil", "line spacing 1.5", "межстрочный интервал 1.5"]),
            ("word.space_before", ["abzas oldidan 12 pt qil", "space before 12 pt", "интервал перед абзацем 12"]),
            ("word.space_after", ["abzasdan keyin 12 pt qil", "space after 12 pt", "интервал после абзаца 12"]),
            ("word.page_break", ["sahifa uzilishi qo‘sh", "insert page break", "вставь разрыв страницы"]),
            ("word.landscape", ["albom ko‘rinishi qil", "landscape orientation", "альбомная ориентация"]),
            ("word.portrait", ["kitob ko‘rinishi qil", "portrait orientation", "книжная ориентация"]),
            ("word.margins_normal", ["oddiy hoshiyalar qil", "normal margins", "обычные поля"]),
            ("word.margins_narrow", ["tor hoshiyalar qil", "narrow margins", "узкие поля"]),
            ("word.margins_wide", ["keng hoshiyalar qil", "wide margins", "широкие поля"]),
            ("word.paper_a4", ["a4 format qil", "paper size a4", "формат а4"]),
            ("word.columns", ["2 ustunli qil", "two columns", "две колонки"]),
            ("word.page_numbers", ["sahifa raqamlarini qo‘sh", "insert page numbers", "добавь номера страниц"]),
            ("word.header_text", ["yuqori kolontitulga Eychi deb yoz", "set header to Eychi", "верхний колонтитул Эйчи"]),
            ("word.footer_text", ["pastki kolontitulga Eychi deb yoz", "set footer to Eychi", "нижний колонтитул Эйчи"]),
            ("word.toc_insert", ["mundarija qo‘sh", "insert table of contents", "вставь оглавление"]),
            ("word.toc_update", ["mundarijani yangila", "update table of contents", "обнови оглавление"]),
            ("word.table_add_row_above", ["tepasiga qator qo‘sh", "add row above", "добавь строку сверху"]),
            ("word.table_add_row_below", ["pastiga qator qo‘sh", "add row below", "добавь строку снизу"]),
            ("word.table_add_col_left", ["chapiga ustun qo‘sh", "add column left", "добавь столбец слева"]),
            ("word.table_add_col_right", ["o‘ngiga ustun qo‘sh", "add column right", "добавь столбец справа"]),
            ("word.table_delete_row", ["jadval qatorini o‘chir", "delete table row", "удали строку таблицы"]),
            ("word.table_delete_col", ["jadval ustunini o‘chir", "delete table column", "удали столбец таблицы"]),
            ("word.table_delete", ["jadvalni o‘chir", "delete table", "удали таблицу"]),
            ("word.table_autofit", ["jadvalni moslashtir", "autofit table", "автоподбор таблицы"]),
            ("word.table_borders_on", ["jadval chegaralarini yoq", "table borders on", "включи границы таблицы"]),
            ("word.table_borders_off", ["jadval chegaralarini o‘chir", "table borders off", "убери границы таблицы"]),
            ("word.table_bold_header", ["jadval sarlavha qatorini qalin qil", "bold header row", "жирная строка заголовка"]),
            ("format.merge_cells", ["kataklarni birlashtir", "merge selected cells", "объедини ячейки"]),
            ("word.find", ["test so‘zini top", "find word test", "найди слово test"]),
            ("word.replace_all", ["salom o‘rniga xayr almashtir", "replace all Eychi with Test", "замени все Eychi на Test"]),
            ("word.select_all", ["hammasini tanla", "select all", "выдели всё"]),
            ("word.select_paragraph", ["abzasni tanla", "select paragraph", "выдели абзац"]),
            ("word.goto_start", ["hujjat boshiga o‘t", "go to start", "в начало документа"]),
            ("word.goto_end", ["hujjat oxiriga o‘t", "go to end", "в конец документа"]),
            ("word.goto_page", ["2-sahifaga o‘t", "go to page 2", "перейди на страницу 2"]),
            ("word.page_count", ["nechta sahifa", "page count", "сколько страниц"]),
            ("word.char_count", ["nechta belgi", "character count", "сколько символов"]),
            ("word.spelling_count", ["nechta imlo xatosi bor", "spelling error count", "сколько орфографических ошибок"]),
            ("word.add_comment", ["izoh qo‘sh tekshirib ko‘r", "add comment check this", "добавь комментарий проверь"]),
            ("word.delete_all_comments", ["barcha izohlarni o‘chir", "delete all comments", "удали все комментарии"]),
            ("word.track_on", ["o‘zgarishlarni kuzatishni yoq", "track changes on", "включи отслеживание изменений"]),
            ("word.accept_all_changes", ["barcha o‘zgarishlarni qabul qil", "accept all changes", "прими все изменения"]),
            ("word.reject_all_changes", ["barcha o‘zgarishlarni rad et", "reject all changes", "отклони все изменения"]),
            ("word.track_off", ["o‘zgarishlarni kuzatishni o‘chir", "track changes off", "выключи отслеживание изменений"]),
            ("word.insert_date", ["bugungi sanani qo‘sh", "insert today's date", "вставь сегодняшнюю дату"]),
            ("excel.rename_sheet", ["list nomini Hisobot deb o‘zgartir", "rename sheet to Report", "переименуй лист в Отчёт"]),
            ("excel.next_sheet", ["keyingi listga o‘t", "next sheet", "следующий лист"]),
            ("excel.prev_sheet", ["oldingi listga o‘t", "previous sheet", "предыдущий лист"]),
            ("excel.goto_sheet", ["Sheet2 listiga o‘t", "go to sheet Sheet2", "перейди на лист Sheet2"]),
            ("excel.dup_sheet", ["listni nusxala", "duplicate sheet", "дублируй лист"]),
            ("excel.delete_sheet", ["listni o‘chir", "delete sheet", "удали лист"]),
            ("excel.sheet_count", ["nechta list bor", "sheet count", "сколько листов"]),
            ("excel.which_sheet", ["qaysi list ochiq", "which sheet is open", "какой лист открыт"]),
            ("excel.recalculate", ["qayta hisobla", "recalculate", "пересчитай"]),
            ("excel.stat_sum", ["tanlanganlar yig‘indisi", "sum of selection", "сумма выделенного"]),
            ("excel.stat_avg", ["tanlanganlar o‘rtachasi", "average of selection", "среднее выделенного"]),
            ("excel.stat_min", ["tanlanganlar eng kichigi", "minimum of selection", "минимум выделенного"]),
            ("excel.stat_max", ["tanlanganlar eng kattasi", "maximum of selection", "максимум выделенного"]),
            ("excel.stat_count", ["nechta son bor", "count of selection", "сколько чисел выделено"]),
            ("excel.put_sum", ["ustun tagiga yig‘indi qo‘y", "put sum below column", "поставь сумму снизу"]),
            ("excel.put_avg", ["ustun tagiga o‘rtacha qo‘y", "put average below column", "поставь среднее снизу"]),
            ("excel.sort_asc", ["alifbo bo‘yicha sarala", "sort a to z", "отсортируй от а до я"]),
            ("excel.sort_desc", ["kamayish bo‘yicha sarala", "sort z to a", "отсортируй от я до а"]),
            ("excel.filter_on", ["filtrni yoq", "turn on filter", "включи фильтр"]),
            ("excel.filter_off", ["filtrni o‘chir", "turn off filter", "выключи фильтр"]),
            ("excel.freeze_top_row", ["yuqori qatorni qotir", "freeze top row", "закрепи верхнюю строку"]),
            ("excel.freeze_first_col", ["birinchi ustunni qotir", "freeze first column", "закрепи первый столбец"]),
            ("excel.unfreeze", ["qotirishni olib tashla", "unfreeze panes", "сними закрепление"]),
            ("excel.format_as_table", ["jadval sifatida formatla", "format as table", "оформи как таблицу"]),
            ("excel.chart", ["ustunli diagramma qo‘sh", "insert column chart", "вставь столбчатую диаграмму"]),
            ("excel.gridlines_off", ["setkani yashir", "hide gridlines", "скрой сетку"]),
            ("excel.gridlines_on", ["setkani ko‘rsat", "show gridlines", "покажи сетку"]),
            ("excel.zoom", ["masshtabni 150 foiz qil", "zoom 150 percent", "масштаб 150 процентов"]),
            ("excel.remove_duplicates", ["dublikatlarni o‘chir", "remove duplicates", "удали дубликаты"]),
            ("excel.select_range", ["A1 dan C10 gacha belgila", "select range A1 to C10", "выдели диапазон A1:C10"]),
            ("excel.go_to_cell", ["C10 katagiga o‘t", "go to cell C10", "перейди к ячейке C10"]),
            ("excel.wrap_text", ["matnni o‘rash", "wrap text", "включи перенос текста"]),
            ("excel.unmerge_cells", ["kataklarni ajrat", "unmerge cells", "разъедини ячейки"]),
            ("excel.borders_on", ["katak chegaralarini yoq", "add borders", "добавь границы ячеек"]),
            ("excel.borders_off", ["katak chegaralarini o‘chir", "remove borders", "убери границы ячеек"]),
            ("excel.number_format", ["pul formati qil", "currency format", "денежный формат"]),
            ("excel.decimals_more", ["kasr xonasini oshir", "more decimals", "увеличь разрядность"]),
            ("excel.decimals_less", ["kasr xonasini kamaytir", "fewer decimals", "уменьши разрядность"]),
            ("excel.col_width", ["ustun kengligini 20 qil", "column width 20", "ширина столбца 20"]),
            ("excel.row_height", ["qator balandligini 30 qil", "row height 30", "высота строки 30"]),
            ("excel.hide_rows", ["qatorni yashir", "hide row", "скрой строку"]),
            ("excel.unhide_rows", ["qatorni ko‘rsat", "unhide row", "покажи строку"]),
            ("excel.hide_cols", ["ustunni yashir", "hide column", "скрой столбец"]),
            ("excel.unhide_cols", ["ustunni ko‘rsat", "unhide column", "покажи столбец"]),
            ("excel.fill_down", ["pastga to‘ldir", "fill down", "заполни вниз"]),
            ("excel.fill_right", ["o‘ngga to‘ldir", "fill right", "заполни вправо"]),
            ("excel.insert_row", ["yangi qator qo‘sh", "insert row", "вставь строку"]),
            ("excel.insert_col", ["yangi ustun qo‘sh", "insert column", "вставь столбец"]),
            ("excel.delete_col", ["ustunni o‘chir", "delete column", "удали столбец"]),
            ("excel.clear_contents", ["kataklarni tozala", "clear contents", "очисти содержимое"]),
            ("ppt.dup_slide", ["slaydni nusxala", "duplicate slide", "дублируй слайд"]),
            ("ppt.next_slide", ["keyingi slaydga o‘t", "next slide", "следующий слайд"]),
            ("ppt.prev_slide", ["oldingi slaydga o‘t", "previous slide", "предыдущий слайд"]),
            ("ppt.goto_slide", ["3-slaydga o‘t", "go to slide 3", "перейди к слайду 3"]),
            ("ppt.move_slide_up", ["slaydni yuqoriga sur", "move slide up", "подними слайд"]),
            ("ppt.move_slide_down", ["slaydni pastga sur", "move slide down", "опусти слайд"]),
            ("ppt.layout", ["slayd maketini bo‘sh qil", "slide layout blank", "макет слайда пустой"]),
            ("ppt.hide_slide", ["slaydni yashir", "hide slide", "скрой слайд"]),
            ("ppt.unhide_slide", ["slaydni ko‘rsat", "unhide slide", "покажи слайд"]),
            ("ppt.which_slide", ["qaysi slayd ochiq", "which slide is open", "какой слайд открыт"]),
            ("ppt.body_text", ["slayd matniga Asosiy fikr deb yoz", "set slide body to Main point", "текст слайда Главная мысль"]),
            ("ppt.add_bullet", ["slaydga band qo‘sh Yangi fikr", "add bullet New point", "добавь пункт Новый пункт"]),
            ("ppt.add_textbox", ["matn qutisi qo‘sh Izoh", "add text box Note", "добавь текстовое поле Заметка"]),
            ("ppt.notes_write", ["eslatmasiga Sekinroq gapir deb yoz", "set speaker notes to Speak slowly", "заметки докладчика Говори медленнее"]),
            ("ppt.notes_read", ["eslatmani o‘qi", "read speaker notes", "прочитай заметки"]),
            ("ppt.bg_color", ["slayd fonini ko‘k rangga qil", "set background color to blue", "цвет фона синий"]),
            ("ppt.transition", ["slayd o‘tish effektini silliq qil", "set transition to fade", "переход слайда плавное"]),
            ("ppt.transition_all", ["hamma slaydga silliq o‘tish qil", "transition fade for all slides", "переход плавное для всех слайдов"]),
            ("ppt.slide_numbers_on", ["slayd raqamlarini yoq", "show slide numbers", "включи номера слайдов"]),
            ("ppt.slide_numbers_off", ["slayd raqamlarini o‘chir", "hide slide numbers", "выключи номера слайдов"]),
            ("ppt.footer_text", ["slayd pastki matniga Muallif deb yoz", "set slide footer to Author", "подвал слайда Автор"]),
            ("ppt.show_start", ["slayd-shouni boshidan boshla", "start slideshow from beginning", "начни слайд-шоу сначала"]),
            ("ppt.show_from_here", ["shu slayddan boshla", "start slideshow from this slide", "начни слайд-шоу с текущего слайда"]),
            ("ppt.show_next", ["slayd-shouda keyingi slayd", "slideshow next", "следующий в слайд-шоу"]),
            ("ppt.show_prev", ["slayd-shouda oldingi slayd", "slideshow previous", "предыдущий в слайд-шоу"]),
            ("ppt.show_black", ["qora ekran", "black screen", "чёрный экран"]),
            ("ppt.show_end", ["slayd-shouni tugat", "end slideshow", "заверши слайд-шоу"]),
            ("file.new", ["yangi hujjat och", "new document", "новый документ"]),
            ("file.print_dialog", ["chop etish oynasini och", "open print dialog", "открой окно печати"]),
            ("file.undo", ["ortga qaytar", "undo", "отмени последнее действие"]),
            ("file.zoom_in", ["hujjatni yaqinlashtir", "zoom in document", "увеличь масштаб документа"]),
            ("file.zoom_out", ["hujjatni uzoqlashtir", "zoom out document", "уменьши масштаб документа"]),
            ("file.close_saved", ["hujjatni yop", "close this file", "закрой документ"]),
            ("file.recent", ["oxirgi hujjatlar", "recent documents", "недавние документы"]),
            ("file.export_page_pdf", ["joriy sahifani pdf qil", "export current page to pdf", "сохрани текущую страницу в pdf"]),
            ("file.export_slide_png", ["slaydni png qil", "export slide as png", "сохрани слайд в png"]),
        };
        foreach (var row in rows)
            Check(examples.Any(e => e.Id == row.Id), $"catalog: '{row.Id}' has example sentences");
        foreach (var (id, says) in examples)
            foreach (var say in says)
                Check(Ids(say).Split(':')[0] == id, $"catalog: '{say}' is {id}");

        // the tool itself, against a pretend PowerPoint
        dynamic slides = new System.Dynamic.ExpandoObject();
        slides.Count = 2;
        slides.Add = (Action<int, int>)((_, _) => slides.Count = slides.Count + 1);
        dynamic pp = new System.Dynamic.ExpandoObject();
        pp.ActivePresentation = new System.Dynamic.ExpandoObject();
        pp.ActivePresentation.Slides = slides;
        var registry = new ToolRegistry();
        OfficeActions.Register(registry, (_, work, _) => Task.FromResult(work((object)pp)));
        async Task<string> Do(string json, IUserGate? gate = null)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return await ToolRunner.Run(registry.Find("office_do")!, doc.RootElement.Clone(), new ToolContext { Gate = gate ?? new Gate(), OutputFolder = Path.GetTempPath(), Ct = default });
        }
        Check((await Do("""{"app":"powerpoint","op":"ppt.new_slide"}""")).StartsWith("OK. VERIFIED") && (int)slides.Count == 3, "tool: a new slide, proven by the count");
        Check((await Do("""{"app":"powerpoint","op":"ppt.slide_count"}""")) == "OK. ANSWER 3", "tool: answers a question");
        Check((await Do("""{"app":"powerpoint","op":"ppt.delete_slide"}""", new No())).StartsWith("DENIED") && (int)slides.Count == 3, "tool: deleting asks first");
        Check((await Do("""{"app":"word","op":"ppt.new_slide"}""")).StartsWith("ERROR"), "tool: wrong program refused");

        var front = "Notes - Google Chrome"; var doc = ""; var calls = new List<string>(); var writeWorks = true;
        var tools = new ToolRegistry();
        void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
            tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                (a, _) => { calls.Add(name); return Task.FromResult(run(a)); }));
        Add("switch_window", _ => "OK. In front now: " + front + ".");
        Add("list_windows", _ => "1. " + front + "\n2. Document1 - Word");
        Add("office_write", a => { if (writeWorks && a.TryGetProperty("text", out var t)) doc += t.GetString(); return "OK."; });
        Add("office_read", _ => "OK. " + doc);
        Add("press_keys", _ => "OK.");
        Add("office_do", _ => "OK. VERIFIED by reading it back.");
        async Task<string?> Say(string say) => reg.Match(say) is { } p ? await SkillExecutor.Run(p, tools, Ctx(), (_, _) => Task.CompletedTask) : "NO MATCH";

        Check(await Say("wordga salom deb yoz") == null && !calls.Contains("office_write"), "office: nothing is written when Word is not in front");
        Check(await Say("qalin qil") == null && !calls.Contains("office_do"), "office: outside Office, bold is left to the old shortcut");
        front = "Document1 - Word";
        Check((await Say("wordga salom deb yoz"))!.Contains("yozildi"), "office: proven by reading back");
        writeWorks = false;
        Check((await Say("wordga boshqa gap deb yoz"))!.Contains("tasdiqlay olmadim"), "office: no proof, no 'done'");

        // Regression checks for core and catalog safety fixes
        front = "Notes - Google Chrome";
        calls.Clear();
        Check(await Say("select all") == null && !calls.Contains("switch_window") && !calls.Contains("office_do"), "office: single-app command never pulls Word forward over Chrome");
        Check(await Say("slayd-shouda keyingi slayd") == null && !calls.Contains("switch_window") && !calls.Contains("office_do"), "office: slideshow command does not run over Chrome");

        Check(OfficeSkills.IsSlideShow("PowerPoint Slide Show - [Demo.pptx]")
              && OfficeSkills.IsSlideShow("PowerPoint Presenter View - [Demo.pptx]")
              && OfficeSkills.IsSlideShow("Демонстрация PowerPoint - [Demo.pptx]")
              && OfficeSkills.IsSlideShow("Слайд-шоу PowerPoint - [Demo.pptx]")
              && !OfficeSkills.IsSlideShow("Demo.pptx - Google Chrome"), "office: slideshow window titles recognized");
        front = "PowerPoint Slide Show - [Demo.pptx]";
        calls.Clear();
        Check((await Say("slayd-shouda keyingi slayd")) != null && calls.Contains("office_do"), "office: slideshow next runs when slideshow is in front");
        calls.Clear();
        Check((await Say("black screen")) != null && calls.Contains("office_do"), "office: black screen runs when slideshow is in front");
        calls.Clear();
        Check((await Say("end slideshow")) != null && calls.Contains("office_do"), "office: end slideshow runs when slideshow is in front");

        // Excel Danger approval explicitly warns that Ctrl+Z cannot undo it
        ApprovalRequest? seenApproval = null;
        var captureGate = new CaptureGate(r => seenApproval = r);
        var dangerRes = await Do("""{"app":"excel","op":"excel.delete_rows"}""", captureGate);
        Check(seenApproval != null && seenApproval.Danger && seenApproval.Detail!.Contains("Ctrl+Z"), "tool: Excel Danger approval warns about Ctrl+Z");

        // SelfTest stops pounding a stuck Office app and reports skipped count
        int stuckCalls = 0;
        var stuckReg = new ToolRegistry();
        OfficeActions.Register(stuckReg, (app, work, _) =>
        {
            if (app == "word")
            {
                stuckCalls++;
                if (stuckCalls == 1) return Task.FromResult<object?>(new object()); // Open()
                if (stuckCalls == 2) throw new ToolException("Office did not answer in 15 s.");
                return Task.FromResult<object?>(null); // Close()
            }
            throw new ToolException("not running");
        }, [
            new OfficeOp("word.t1", ["t1"], [new("en", "t1")], new("", "", ""), [new("Word", (_, _) => null)]),
            new OfficeOp("word.t2", ["t2"], [new("en", "t2")], new("", "", ""), [new("Word", (_, _) => null)]),
            new OfficeOp("word.t3", ["t3"], [new("en", "t3")], new("", "", ""), [new("Word", (_, _) => null)]),
        ]);
        using (var stDoc = System.Text.Json.JsonDocument.Parse("""{"app":"word","op":"self_test"}"""))
        {
            var stOut = await ToolRunner.Run(stuckReg.Find("office_do")!, stDoc.RootElement.Clone(), Ctx());
            Check(stOut.Contains("1 failed, 2 skipped") && stuckCalls == 3, "tool: self_test stops on stuck app and reports skipped");
        }

        // Helpers: DBNull safety, reversed range normalization, numeric sorting, empty trailing rows in RemoveDuplicates
        Check(!OfficeCatalog.SafeOn(DBNull.Value) && OfficeCatalog.SafeOn(true) && OfficeCatalog.SafeOn(-1)
              && OfficeCatalog.SafeInt(DBNull.Value) == null && OfficeCatalog.SafeDouble(DBNull.Value) == null, "catalog: Safe* helpers handle DBNull without throwing");
        Check(OfficeCatalog.ExcelNormalizeRange("B3", "A1") == "A1:B3" && OfficeCatalog.ExcelNormalizeRange("a1", "a1048576") == "A1:A1048576", "excel: range normalizes order and supports 7-digit rows");
        Check(OfficeCatalog.ExcelSortedValues([2.0, 10.0, 100.0], true) && !OfficeCatalog.ExcelSortedValues([10.0, 2.0], true)
              && OfficeCatalog.ExcelSortedValues(["b", "a"], false), "excel: sort check compares numbers numerically");
        Check(OfficeCatalog.ExcelCountUniqueRows([["x", "1"], ["y", "2"], ["", ""], [null, null]]) == 2, "excel: unique row check ignores trailing empty rows");
    }

    sealed class CaptureGate(Action<ApprovalRequest> onAsk) : IUserGate
    {
        public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) { onAsk(r); return Task.FromResult(false); }
    }
}
