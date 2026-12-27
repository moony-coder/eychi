namespace Eychi.Services;

public static partial class OfficeCatalog
{
    private static IEnumerable<OfficeOp> PowerPointMore() => PptSlides().Concat(PptContent()).Concat(PptSlideshow());

    private static dynamic PptBodyShape(dynamic slide)
    {
        int count = slide.Shapes.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic sh = slide.Shapes[i];
            if (Convert.ToInt32((object)sh.Type) == 14) // msoPlaceholder = 14
            {
                int pt = Convert.ToInt32((object)sh.PlaceholderFormat.Type);
                if (pt is 2 or 7) return sh; // ppPlaceholderBody=2, ppPlaceholderObject=7
            }
        }
        throw new ToolException("This slide has no body text placeholder.");
    }

    private static dynamic PptNotesBody(dynamic slide)
    {
        dynamic shapes = slide.NotesPage.Shapes;
        int count = shapes.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic sh = shapes[i];
            if (Convert.ToInt32((object)sh.Type) == 14 && Convert.ToInt32((object)sh.PlaceholderFormat.Type) == 2) // msoPlaceholder=14, ppPlaceholderBody=2
                return sh;
        }
        throw new ToolException("Speaker notes placeholder was not found on this slide.");
    }

    private static int PptTransitionCode(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "fade" or "silliq" or "xira" or "плавное" or "затухание" => 1793, // ppEffectFade
        "push" or "surish" or "сдвиг" or "выдвижение" => 3853,           // ppEffectPushLeft
        "none" or "no" or "yo‘q" or "без" or "нет" => 0,                  // ppEffectNone
        _ => throw new ToolException($"Unknown transition '{raw}'. Use fade, push, or none.")
    };

    private static dynamic PptShowView(dynamic a)
    {
        if ((int)a.SlideShowWindows.Count == 0) throw new ToolException("No slideshow is running.");
        return a.SlideShowWindows[1].View;
    }

    private static IEnumerable<OfficeOp> PptSlides()
    {
        yield return new("ppt.dup_slide", ["slaydni nusxala", "slayddan nusxa", "duplicate slide", "дублируй слайд", "скопируй слайд"],
            P("(?:shu |bu )?slayd(?:ni nusxala|dan nusxa ol)", "duplicate (?:this |the )?slide", "(?:дублируй|скопируй) (?:этот )?слайд"),
            new("Duplicated the slide.", "Slayddan nusxa olindi.", "Слайд дублирован."),
            [S((a, _) =>
            {
                dynamic slides = a.ActivePresentation.Slides; int before = slides.Count;
                a.ActiveWindow.View.Slide.Duplicate();
                return Check(() => (int)slides.Count == before + 1);
            })]);

        yield return new("ppt.next_slide", ["keyingi slayd", "next slide", "следующий слайд"],
            P("keyingi slayd(?:ga o‘t)?", "(?:go to |switch to )?(?:the )?next slide", "(?:перейди на )?следующий слайд"),
            new("Moved to the next slide.", "Keyingi slaydga o‘tildi.", "Перешёл на следующий слайд."),
            [S((a, _) =>
            {
                int idx = a.ActiveWindow.View.Slide.SlideIndex, total = a.ActivePresentation.Slides.Count;
                if (idx >= total) throw new ToolException("Already on the last slide.");
                a.ActiveWindow.View.GotoSlide(idx + 1);
                return Check(() => (int)a.ActiveWindow.View.Slide.SlideIndex == idx + 1);
            })]);

        yield return new("ppt.prev_slide", ["oldingi slayd", "previous slide", "prev slide", "предыдущий слайд"],
            P("oldingi slayd(?:ga o‘t)?", "(?:go to |switch to )?(?:the )?(?:previous|prev) slide", "(?:перейди на )?предыдущий слайд"),
            new("Moved to the previous slide.", "Oldingi slaydga o‘tildi.", "Перешёл на предыдущий слайд."),
            [S((a, _) =>
            {
                int idx = a.ActiveWindow.View.Slide.SlideIndex;
                if (idx <= 1) throw new ToolException("Already on the first slide.");
                a.ActiveWindow.View.GotoSlide(idx - 1);
                return Check(() => (int)a.ActiveWindow.View.Slide.SlideIndex == idx - 1);
            })]);

        yield return new("ppt.goto_slide", ["slaydga o‘t", "go to slide", "перейди к слайду", "перейди на слайд"],
            P(@"(?<n>\d{1,3})[- ]?slaydga o‘t", @"go to slide (?<n>\d{1,3})", @"перейди (?:к|на) слайд(?:у)? (?<n>\d{1,3})"),
            new("Moved to the slide.", "Kerakli slaydga o‘tildi.", "Перешёл к слайду."),
            [S((a, x) =>
            {
                int n = x.Int("n", 1, 1000), total = a.ActivePresentation.Slides.Count;
                if (n > total) throw new ToolException($"There are only {total} slide(s).");
                a.ActiveWindow.View.GotoSlide(n);
                return Check(() => (int)a.ActiveWindow.View.Slide.SlideIndex == n);
            })]) { Sample = new() { ["n"] = "1" } };

        yield return new("ppt.move_slide_up", ["slaydni yuqoriga", "slaydni tepaga", "move slide up", "подними слайд", "перемести слайд вверх"],
            P("slaydni (?:yuqoriga|tepaga)(?: sur| ko‘chir)?", "move (?:this |the )?slide up", "(?:подними слайд|перемести слайд вверх)"),
            new("Moved the slide up.", "Slayd yuqoriga surildi.", "Слайд перемещён вверх."),
            [S((a, _) =>
            {
                dynamic s = a.ActiveWindow.View.Slide; int idx = s.SlideIndex;
                if (idx <= 1) throw new ToolException("Already the first slide.");
                s.MoveTo(idx - 1);
                return Check(() => (int)s.SlideIndex == idx - 1);
            })]);

        yield return new("ppt.move_slide_down", ["slaydni pastga", "move slide down", "опусти слайд", "перемести слайд вниз"],
            P("slaydni pastga(?: sur| tushir| ko‘chir)?", "move (?:this |the )?slide down", "(?:опусти слайд|перемести слайд вниз)"),
            new("Moved the slide down.", "Slayd pastga surildi.", "Слайд перемещён вниз."),
            [S((a, _) =>
            {
                dynamic s = a.ActiveWindow.View.Slide; int idx = s.SlideIndex, total = a.ActivePresentation.Slides.Count;
                if (idx >= total) throw new ToolException("Already the last slide.");
                s.MoveTo(idx + 1);
                return Check(() => (int)s.SlideIndex == idx + 1);
            })]);

        yield return new("ppt.layout", ["slayd maketi", "slide layout", "макет слайда"],
            P(@"slayd maketini (?<layout>sarlavha va matn|ikki ustun|bo‘sh|sarlavha) qil", @"(?:set )?slide layout(?: to)? (?<layout>title and text|two columns|title|blank)", @"макет слайда (?<layout>заголовок и текст|две колонки|титульный|пустой)"),
            new("Slide layout updated.", "Slayd maketi o‘zgartirildi.", "Макет слайда изменён."),
            [S((a, x) =>
            {
                int layout = x.Text("layout").ToLowerInvariant() switch
                {
                    "title" or "sarlavha" or "титульный" => 1,                           // ppLayoutTitle
                    "title and text" or "sarlavha va matn" or "заголовок и текст" => 2,  // ppLayoutText
                    "two columns" or "ikki ustun" or "две колонки" => 3,                 // ppLayoutTwoColumnText
                    "blank" or "bo‘sh" or "пустой" => 12,                                // ppLayoutBlank
                    _ => throw new ToolException("Use title, title and text, two columns, or blank.")
                };
                dynamic s = a.ActiveWindow.View.Slide;
                s.Layout = layout;
                return Check(() => Convert.ToInt32((object)s.Layout) == layout);
            })]) { Sample = new() { ["layout"] = "title and text" } };

        yield return new("ppt.hide_slide", ["slaydni yashir", "hide slide", "скрой слайд"],
            P("(?:shu |bu )?slaydni yashir", "hide (?:this |the )?slide", "скрой (?:этот )?слайд"),
            new("Slide is hidden.", "Slayd yashirildi.", "Слайд скрыт."),
            [S((a, _) => { dynamic t = a.ActiveWindow.View.Slide.SlideShowTransition; t.Hidden = -1; return Check(() => On((object)t.Hidden)); })]);

        yield return new("ppt.unhide_slide", ["slaydni ko‘rsat", "unhide slide", "покажи слайд"],
            P("(?:shu |bu )?slaydni (?:ko‘rsat|och)", "unhide (?:this |the )?slide", "покажи (?:этот |скрытый )?слайд"),
            new("Slide is visible again.", "Slayd qayta ko‘rsatildi.", "Слайд снова виден."),
            [S((a, _) => { dynamic t = a.ActiveWindow.View.Slide.SlideShowTransition; t.Hidden = 0; return Check(() => !On((object)t.Hidden)); })]);

        yield return new("ppt.which_slide", ["qaysi slayd", "which slide", "what slide", "какой слайд"],
            P("qaysi slayd(?: ochiq)?", "(?:which|what) slide (?:is this|is open)", "какой слайд(?: открыт)?"),
            new("", "", ""),
            [S((a, _) => (int)a.SlideShowWindows.Count > 0
                ? $"{(int)a.SlideShowWindows[1].View.CurrentShowPosition} / {(int)a.ActivePresentation.Slides.Count}"
                : $"{(int)a.ActiveWindow.View.Slide.SlideIndex} / {(int)a.ActivePresentation.Slides.Count}")]);
    }

    private static IEnumerable<OfficeOp> PptContent()
    {
        yield return new("ppt.body_text", ["slayd matni", "slide body", "body text", "текст слайда"],
            P(@"slayd matniga (?<text>.+?) (?:deb )?yoz", @"(?:set )?(?:the )?(?:slide )?body(?: text)?(?: to)? (?<text>.+)", @"текст слайда (?<text>.+)"),
            new("Slide body text updated.", "Slayd matni yozildi.", "Текст слайда обновлён."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic tr = PptBodyShape(a.ActiveWindow.View.Slide).TextFrame.TextRange;
                tr.Text = text;
                return Check(() => (string)tr.Text == text);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Body sample" } };

        yield return new("ppt.add_bullet", ["slaydga band qo‘sh", "add bullet", "add bullet line", "добавь пункт"],
            P(@"slaydga band qo‘sh:? (?<text>.+)", @"add (?:a )?bullet(?: line)?:? (?<text>.+)", @"добавь пункт:? (?<text>.+)"),
            new("Added a bullet line.", "Yangi band qo‘shildi.", "Пункт добавлен."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic tr = PptBodyShape(a.ActiveWindow.View.Slide).TextFrame.TextRange;
                string before = (string)tr.Text;
                if (before.Length == 0) tr.Text = text; else tr.InsertAfter("\r" + text);
                tr.ParagraphFormat.Bullet.Type = 1; // ppBulletUnnumbered = 1
                return Check(() => ((string)tr.Text).Contains(text, StringComparison.Ordinal));
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Bullet sample" } };

        yield return new("ppt.add_textbox", ["matn qutisi qo‘sh", "add text box", "add textbox", "добавь текстовое поле", "добавь надпись"],
            P(@"matn qutisi(?:ni)? qo‘sh:? (?<text>.+)", @"add (?:a )?text ?box:? (?<text>.+)", @"добавь (?:текстовое поле|надпись):? (?<text>.+)"),
            new("Added a text box.", "Matn qutisi qo‘shildi.", "Текстовое поле добавлено."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic shapes = a.ActiveWindow.View.Slide.Shapes;
                int before = shapes.Count;
                dynamic tb = shapes.AddTextbox(1, 100, 150, 400, 80); // msoTextOrientationHorizontal = 1
                tb.TextFrame.TextRange.Text = text;
                return Check(() => (int)shapes.Count == before + 1 && ((string)tb.TextFrame.TextRange.Text).Contains(text, StringComparison.Ordinal));
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Note box" } };

        yield return new("ppt.notes_write", ["eslatma yoz", "spiker eslatma", "speaker notes", "set notes", "заметки докладчика"],
            P(@"(?:spiker )?eslatmasiga (?<text>.+?) (?:deb )?yoz", @"(?:set|write) (?:speaker )?notes(?: to)?:? (?<text>.+)", @"заметки (?:докладчика )?(?:напиши |):? ?(?<text>.+)"),
            new("Speaker notes updated.", "Spiker eslatmasi yozildi.", "Заметки докладчика обновлены."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic tr = PptNotesBody(a.ActiveWindow.View.Slide).TextFrame.TextRange;
                tr.Text = text;
                return Check(() => (string)tr.Text == text);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Speaker note" } };

        yield return new("ppt.notes_read", ["eslatmani o‘qi", "read notes", "read speaker notes", "прочитай заметки"],
            P("(?:spiker )?eslatmani o‘qi", "read (?:the )?(?:speaker )?notes", "прочитай заметки(?: докладчика)?"),
            new("", "", ""),
            [S((a, _) =>
            {
                string t = ((string)PptNotesBody(a.ActiveWindow.View.Slide).TextFrame.TextRange.Text).Trim();
                return t.Length == 0 ? "(empty)" : Arg.Cut(t, 400);
            })]);

        yield return new("ppt.bg_color", ["slayd foni", "slayd fonini", "fon rangini", "background color", "slide background", "цвет фона", "фон слайда"],
            P($"(?:slayd )?fon(?:ini|i| rangini) {ColorsRx}(?: rang(?:ga)?)? qil", $"(?:set )?(?:the )?(?:slide )?background(?: color)?(?: to)? {ColorsRx}", $"(?:сделай |поставь )?(?:цвет фона|фон слайда) {ColorsRx}"),
            new("Slide background color changed.", "Slayd foni rangi o‘zgartirildi.", "Цвет фона слайда изменён."),
            [S((a, x) =>
            {
                int bgr = ColorBgr(x.Text("color"));
                dynamic s = a.ActiveWindow.View.Slide;
                s.FollowMasterBackground = 0; // msoFalse = 0
                dynamic fill = s.Background.Fill;
                fill.Visible = -1;
                fill.Solid();
                fill.ForeColor.RGB = bgr;
                return Check(() => Convert.ToInt32((object)fill.ForeColor.RGB) == bgr);
            })]) { Sample = new() { ["color"] = "blue" } };

        yield return new("ppt.transition", ["o‘tish effekti", "slide transition", "transition fade", "transition push", "transition none", "переход слайда"],
            P(@"(?:slayd )?o‘tish(?: effektini)? (?<effect>silliq|surish|yo‘q)(?: qil)?", @"(?:set )?(?:slide )?transition(?: to)? (?<effect>fade|push|none)", @"переход(?: слайда)? (?<effect>плавное|сдвиг|без|нет)"),
            new("Slide transition applied.", "Slayd o‘tish effekti qo‘llandi.", "Переход слайда применён."),
            [S((a, x) =>
            {
                int eff = PptTransitionCode(x.Text("effect"));
                dynamic tr = a.ActiveWindow.View.Slide.SlideShowTransition;
                tr.EntryEffect = eff;
                return Check(() => Convert.ToInt32((object)tr.EntryEffect) == eff);
            })]) { Sample = new() { ["effect"] = "fade" } };

        yield return new("ppt.transition_all", ["hamma slaydga o‘tish", "transition for all", "transition all slides", "переход для всех"],
            P(@"hamma slaydga (?<effect>silliq|surish|yo‘q) o‘tish(?: qil)?", @"(?:set )?transition (?<effect>fade|push|none) (?:for|on) all(?: slides)?", @"переход (?<effect>плавное|сдвиг|без|нет) для всех слайдов"),
            new("Transition applied to all slides.", "Barcha slaydlarga o‘tish effekti qo‘llandi.", "Переход применён ко всем слайдам."),
            [S((a, x) =>
            {
                int eff = PptTransitionCode(x.Text("effect"));
                dynamic slides = a.ActivePresentation.Slides;
                int count = slides.Count;
                for (int i = 1; i <= count; i++) slides[i].SlideShowTransition.EntryEffect = eff;
                return Check(() =>
                {
                    for (int i = 1; i <= count; i++)
                        if (Convert.ToInt32((object)slides[i].SlideShowTransition.EntryEffect) != eff) return false;
                    return true;
                });
            })]) { Sample = new() { ["effect"] = "fade" } };

        yield return new("ppt.slide_numbers_on", ["slayd raqamlarini yoq", "slide numbers on", "show slide numbers", "включи номера слайдов", "покажи номера слайдов"],
            P("slayd raqamlarini (?:yoq|ko‘rsat)", "(?:turn on|show) slide numbers|slide numbers on", "(?:включи|покажи) номера слайдов"),
            new("Slide numbers turned on.", "Slayd raqamlari yoqildi.", "Номера слайдов включены."),
            [S((a, _) => { dynamic sn = a.ActiveWindow.View.Slide.HeadersFooters.SlideNumber; sn.Visible = -1; return Check(() => On((object)sn.Visible)); })]);

        yield return new("ppt.slide_numbers_off", ["slayd raqamlarini o‘chir", "slide numbers off", "hide slide numbers", "выключи номера слайдов", "скрой номера слайдов"],
            P("slayd raqamlarini (?:o‘chir|yashir)", "(?:turn off|hide) slide numbers|slide numbers off", "(?:выключи|скрой) номера слайдов"),
            new("Slide numbers turned off.", "Slayd raqamlari o‘chirildi.", "Номера слайдов выключены."),
            [S((a, _) => { dynamic sn = a.ActiveWindow.View.Slide.HeadersFooters.SlideNumber; sn.Visible = 0; return Check(() => !On((object)sn.Visible)); })]);

        yield return new("ppt.footer_text", ["slayd pastki matni", "slide footer", "подвал слайда", "футер слайда"],
            P(@"slayd pastki matniga (?<text>.+?) (?:deb )?yoz", @"(?:set )?slide footer(?: text)?(?: to)? (?<text>.+)", @"(?:подвал|футер) слайда (?<text>.+)"),
            new("Slide footer updated.", "Slayd pastki matni yozildi.", "Подвал слайда обновлён."),
            [S((a, x) =>
            {
                var text = x.Text("text");
                dynamic f = a.ActiveWindow.View.Slide.HeadersFooters.Footer;
                f.Visible = -1;
                f.Text = text;
                return Check(() => On((object)f.Visible) && (string)f.Text == text);
            })]) { Ask = OfficeAsk.Yes, Sample = new() { ["text"] = "Slide footer" } };
    }

    private static IEnumerable<OfficeOp> PptSlideshow()
    {
        yield return new("ppt.show_start", ["slayd-shouni boshla", "taqdimotni boshidan boshla", "start slideshow", "slideshow from beginning", "начни слайд-шоу", "показ слайдов сначала"],
            P("(?:slayd-?shouni|taqdimotni) boshidan boshla", "(?:start (?:the )?)?slide ?show(?: from (?:the )?beginning)?", "(?:начни|запусти) (?:слайд-шоу|показ слайдов)(?: сначала)?"),
            new("Started the slideshow from the beginning.", "Slayd-shou boshidan boshlandi.", "Слайд-шоу запущено сначала."),
            [S((a, _) =>
            {
                dynamic ss = a.ActivePresentation.SlideShowSettings;
                ss.RangeType = 1; // ppShowAll = 1
                ss.Run();
                return Check(() => (int)a.SlideShowWindows.Count > 0);
            })]) { InSelfTest = false };

        yield return new("ppt.show_from_here", ["shu slayddan boshla", "from this slide", "current slide show", "с текущего слайда"],
            P("(?:slayd-?shouni )?shu slayddan boshla", "(?:start (?:the )?)?slide ?show from (?:this|the current) slide", "(?:начни|запусти) (?:слайд-шоу|показ слайдов) с текущего слайда"),
            new("Started the slideshow from this slide.", "Slayd-shou shu slayddan boshlandi.", "Слайд-шоу запущено с текущего слайда."),
            [S((a, _) =>
            {
                int idx = a.ActiveWindow.View.Slide.SlideIndex, total = a.ActivePresentation.Slides.Count;
                dynamic ss = a.ActivePresentation.SlideShowSettings;
                ss.RangeType = 2; // ppShowSlideRange = 2
                ss.StartingSlide = idx;
                ss.EndingSlide = total;
                ss.Run();
                return Check(() => (int)a.SlideShowWindows.Count > 0);
            })]) { InSelfTest = false };

        yield return new("ppt.show_next", ["slayd-shouda keyingi", "slideshow next", "next in slideshow", "следующий в слайд-шоу"],
            P("slayd-?shouda keyingi(?: slayd)?", "(?:slide ?show next|next (?:slide )?in (?:the )?slide ?show)", "следующий(?: слайд)? в слайд-шоу"),
            new("Advanced the slideshow.", "Keyingi slaydga o‘tildi.", "Следующий слайд в показе."),
            [S((a, _) =>
            {
                dynamic v = PptShowView(a); int before = v.CurrentShowPosition;
                v.Next();
                return Check(() => (int)a.SlideShowWindows.Count == 0 || (int)v.CurrentShowPosition > before);
            })]) { InSelfTest = false };

        yield return new("ppt.show_prev", ["slayd-shouda oldingi", "slideshow previous", "previous in slideshow", "предыдущий в слайд-шоу"],
            P("slayd-?shouda oldingi(?: slayd)?", "(?:slide ?show previous|previous (?:slide )?in (?:the )?slide ?show)", "предыдущий(?: слайд)? в слайд-шоу"),
            new("Went back in the slideshow.", "Oldingi slaydga qaytildi.", "Предыдущий слайд в показе."),
            [S((a, _) =>
            {
                dynamic v = PptShowView(a); int before = v.CurrentShowPosition;
                if (before <= 1) throw new ToolException("Already on the first slide.");
                v.Previous();
                return Check(() => (int)v.CurrentShowPosition < before);
            })]) { InSelfTest = false };

        yield return new("ppt.show_black", ["qora ekran", "black screen", "чёрный экран", "черный экран"],
            P("(?:slayd-?shouda )?qora ekran", "(?:slide ?show )?black screen", "(?:в слайд-шоу )?ч[её]рный экран"),
            new("Slideshow set to black screen.", "Qora ekran yoqildi.", "Включён чёрный экран."),
            [S((a, _) =>
            {
                dynamic v = PptShowView(a);
                v.State = 3; // ppSlideShowBlackScreen = 3
                return Check(() => Convert.ToInt32((object)v.State) == 3);
            })]) { InSelfTest = false };

        yield return new("ppt.show_end", ["slayd-shouni tugat", "slayd-shouni to‘xtat", "end slideshow", "stop slideshow", "заверши слайд-шоу", "останови показ"],
            P("(?:slayd-?shouni|taqdimot namoyishini) (?:tugat|to‘xtat|yop)", "(?:end|stop|exit) (?:the )?slide ?show", "(?:заверши|останови|закрой) (?:слайд-шоу|показ слайдов)"),
            new("Ended the slideshow.", "Slayd-shou tugatildi.", "Слайд-шоу завершено."),
            [S((a, _) =>
            {
                PptShowView(a).Exit();
                return Check(() => (int)a.SlideShowWindows.Count == 0);
            })]) { InSelfTest = false };
    }
}
