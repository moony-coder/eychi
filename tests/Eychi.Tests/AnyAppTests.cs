using Eychi.Services;

public static class AnyAppTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    /// <summary>A pretend app: the window is a list of snapshot lines; acting on a ref or pressing keys may change it.</summary>
    sealed class App
    {
        public List<string> Lines;
        public readonly List<string> Calls = new();
        public Func<string, string, List<string>?> On = (_, _) => null;
        public bool Quiet;
        public List<List<string>> Pages = new();
        public int Page;
        public string? Screen, RussianScreen;
        public List<List<string>>? Side;
        public int SidePage;
        public App(params string[] lines) => Lines = lines.ToList();
        public ToolRegistry Tools()
        {
            var t = new ToolRegistry();
            void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
                t.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                    (a, _) => { Calls.Add(name + " " + a.GetRawText()); return Task.FromResult(run(a)); }));
            Add("screen_snapshot", _ => "SNAPSHOT#1 window «App»:\n" + string.Join("\n", Lines));
            Add("act", a =>
            {
                var r = a.GetProperty("ref").GetString()!;
                if (a.GetProperty("action").GetString() == "type")
                    Lines = Lines.Select(l => l.StartsWith(r + " ") ? l + " =\"" + a.GetProperty("text").GetString() + "\"" : l).ToList();
                if (On("act", r) is { } next) Lines = next;
                return Quiet ? "OK. [no-change]" : "OK. Window changed.";
            });
            if (Pages.Count > 0)
                Add("scroll_view", a =>
                {
                    bool side = a.TryGetProperty("area", out var ar) && ar.GetInt32() == 1;
                    var pages = side ? Side! : Pages;
                    int from = side ? SidePage : Page, to = from;
                    if (a.TryGetProperty("percent", out var p)) to = (int)Math.Round(p.GetDouble() / 100 * (pages.Count - 1));
                    else to = a.GetProperty("direction").GetString() == "top" ? 0 : Math.Min(pages.Count - 1, from + 1);
                    if (side) SidePage = to; else Page = to;
                    Lines = pages[to];
                    return FormattableString.Invariant($"OK. Scrolled from {from * 100.0 / (pages.Count - 1):0.##} to {to * 100.0 / (pages.Count - 1):0.##}. Area {(side ? 2 : 1)} of {(Side == null ? 1 : 2)}.");
                });
            if (Screen != null || RussianScreen != null)
                Add("screen_text", a => a.TryGetProperty("click", out _) ? "OK. Clicked the words."
                    : "OK. Window:\n" + (a.GetProperty("lang").GetString() == "ru" ? RussianScreen : Screen));
            Add("highlight_control", _ => "OK.");
            Add("press_keys", a => { var k = a.GetProperty("keys").GetString()!; if (On("keys", k) is { } next) Lines = next; return "OK."; });
            return t;
        }
        public IEnumerable<string> Acts => Calls.Where(c => !c.StartsWith("screen_snapshot"));
    }

    static readonly SkillRegistry R = SkillRegistry.Standard();
    static string Ids(string say) => R.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id)) : "-";
    static Task<string?> Say(SkillRegistry r, string say, App app) =>
        r.Match(say) is { } plan
            ? SkillExecutor.Run(plan, app.Tools(), new ToolContext { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default }, (_, _) => Task.CompletedTask)
            : Task.FromResult<string?>("NO MATCH");
    static UiItem I(string name, string role = "button", bool on = true) => new("e1", role, name, "", on, false);

    public static async Task Run()
    {
        // matching
        MatchResult F(string said, params UiItem[] items) => ControlMatcher.Find(items, said);
        Check(F("saqlash", I("Save (Ctrl+S)"), I("Save as")).Items[0].Name == "Save (Ctrl+S)", "any app: Uzbek word finds the English button, shortcut hint ignored");
        Check(F("Сохранить", I("&Save")).Kind == MatchKind.One && F("settings", I("Sozlamalar")).Kind == MatchKind.One, "any app: Russian to English, English to Uzbek");
        Check(F("sozlamalarni", I("Settings")).Kind == MatchKind.One, "any app: Uzbek -ni ending");
        Check(F("delete", I("Delete"), I("Delete")).Kind == MatchKind.Several, "any app: twins are never guessed");
        Check(F("delet", I("Delete")).Kind == MatchKind.None, "any app: a misheard word never presses Delete");
        Check(F("close", I("Delete")).Kind == MatchKind.None, "any app: close is not delete");
        Check(F("propertis", I("Properties")).Kind == MatchKind.One, "any app: one wrong letter in a harmless name");
        Check(F("save", I("Save", on: false), I("Save")).Kind == MatchKind.One, "any app: a greyed twin is ignored");
        Check(ControlText.NameFromHints("", "btnSearch_2") == "search" && ControlText.NameFromHints("", "1043") == "" && ControlText.NameFromHints("Send file", "x") == "Send file", "any app: icon buttons get a name from hints");

        // wording
        Check(Ids("saqlash tugmasini bos") == "ui.click" && Ids("sozlamalarni bosing") == "ui.click" && Ids("click Export") == "ui.click" && Ids("нажми кнопку Сохранить") == "ui.click", "any app: click wording in three languages");
        Check(Ids("File menyusidan Print ni tanla") == "ui.menu" && Ids("choose Save As from the File menu") == "ui.menu", "any app: menu wording");
        Check(Ids("qidiruvga Ali deb yoz") == "ui.search" && Ids("shu yerda hisobot qidir") == "ui.search", "any app: search wording");
        Check(Ids("Ism maydoniga Ali yoz") == "ui.type", "any app: field wording");
        Check(Ids("saqlash tugmasini bos va yopish tugmasini bos") == "ui.click+ui.click", "any app: two clicks in one sentence");
        Check(!Ids("youtube’da ronaldo qidir").StartsWith("ui.") && !Ids("telegramda Ali ga salom yoz").StartsWith("ui."), "any app: specific skills still win");
        Check(Ids("salom deb yoz") != "ui.type" && Ids("Chrome’ni och") == "-", "any app: plain writing and opening are left alone");

        // click
        var app = new App("e1 [button] Save (Ctrl+S)", "e2 [button] Cancel");
        var said = await Say(R, "saqlash tugmasini bos", app);
        Check(said!.Contains("bosildi") && app.Acts.Single().Contains("\"e1\""), "any app: one snapshot, one click, no AI");

        app = new App("e1 [button] Save"); app.Quiet = true;
        said = await Say(R, "click Save", app);
        Check(said!.Contains("no change") && app.Acts.Count() == 1, "any app: a button that did nothing is not pressed twice");

        app = new App("e1 [button] Cancel");
        Check(await Say(R, "click Export", app) == null && !app.Acts.Any(), "any app: not found and untouched = the AI takes over");
        app = new App("e1 [button] Enter");
        Check(await Say(R, "enter tugmasini bos", app) == null && app.Calls.Count == 0, "any app: keyboard keys are not treated as buttons");

        var r = SkillRegistry.Standard();
        app = new App("e1 [button] Edit", "e2 [button] Edit", "e3 [button] Edit");
        said = await Say(r, "click Edit", app);
        Check(said!.Contains("Which one") && !app.Acts.Any(), "any app: look-alikes are listed, nothing pressed");
        said = await Say(r, "the second one", app);
        Check(app.Acts.Single().Contains("\"e2\""), "any app: 'the second one' presses the second");
        app.Calls.Clear();
        Check(await Say(r, "the second one", app) == null && !app.Acts.Any(), "any app: a choice works only once");

        r = SkillRegistry.Standard();
        app = new App("e1 [button] Edit", "e2 [button] Edit");
        await Say(r, "click Edit", app);
        app.Lines = ["e1 [button] Delete"];
        said = await Say(r, "the second one", app);
        Check(!app.Acts.Any() && said!.Contains("window changed"), "any app: a changed window is never clicked from memory");

        app = new App("e1 [button] Edit", "e2 [button] Edit");
        await Say(R, "click last Edit", app);
        Check(app.Acts.Single().Contains("\"e2\""), "any app: 'last' picks without asking");

        // menu
        app = new App("e1 [menu] File", "e2 [button] Other");
        app.On = (what, r2) => r2 == "e1" ? ["e1 [menu] File", "e5 [menu] Print"] : null;
        said = await Say(R, "choose Print from the File menu", app);
        Check(said!.Contains("Pressed") && app.Acts.Count() == 2, "any app: menu then item");
        app = new App("e1 [menu] File");
        said = await Say(R, "choose Print from the File menu", app);
        Check(said!.Contains("did not find") && app.Acts.Last().Contains("esc"), "any app: a missing item closes the menu and says so");

        // search routes
        app = new App("e1 [edit] Address and search bar", "e2 [edit] Search mail");
        said = await Say(R, "search here for invoice", app);
        Check(said!.Contains("Searched") && app.Acts.Single().Contains("\"e2\""), "any app: the app's search box, never the address bar");

        app = new App("e1 [button] Search");
        app.On = (what, r2) => r2 == "e1" ? ["e1 [button] Search", "e4 [edit] Type here *focused*"] : null;
        await Say(R, "search here for invoice", app);
        Check(app.Acts.Last().Contains("\"e4\""), "any app: route 2, the search button opens a box");

        app = new App("e1 [button] Home");
        app.On = (what, k) => k == "ctrl+f" ? ["e1 [button] Home", "e7 [edit] Find *focused*"] : null;
        await Say(R, "search here for invoice", app);
        Check(app.Acts.Last().Contains("\"e7\""), "any app: route 3, ctrl+f");

        app = new App("e1 [edit] Message *focused*");
        said = await Say(R, "search here for invoice", app);
        Check(!app.Acts.Any(c => c.StartsWith("act")) && said!.Contains("search box"), "any app: never types a search into a chat's message box");

        // scrolling
        App Paged(int at, params string[][] pages) { var x = new App(pages[at]) { Pages = pages.Select(p => p.ToList()).ToList(), Page = at }; return x; }
        app = Paged(0, ["e1 [item] Alpha"], ["e2 [item] Beta"], ["e3 [item] Gamma"]);
        said = await Say(R, "click Gamma", app);
        Check(said!.Contains("Pressed") && app.Page == 2, "any app: scrolls down until it is found");
        app = Paged(2, ["e1 [item] Alpha"], ["e2 [item] Beta"], ["e3 [item] Gamma"]);
        said = await Say(R, "click Alpha", app);
        Check(said!.Contains("Pressed") && app.Page == 0, "any app: looks from the top when it started lower");
        app = Paged(1, ["e1 [item] Alpha"], ["e2 [item] Beta"], ["e3 [item] Gamma"]);
        Check(await Say(R, "click Omega", app) == null && app.Page == 1, "any app: not found = the list is put back, the AI takes over");

        // the sidebar and the main list
        var win = new ScrollBox(0, 0, 1200, 800);
        Check(ScrollPick.Rank([new(0, 0, 320, 800), new(700, 100, 480, 500)], win)[0] == 1, "any app: a tall sidebar does not beat the content");
        Check(ScrollPick.Rank([new(320, 0, 880, 800), new(322, 2, 878, 798)], win).Count == 1, "any app: a list and its wrapper count once");
        app = Paged(0, ["e1 [item] Alpha"], ["e2 [item] Beta"]);
        app.Side = [["e1 [item] Alpha"], ["e9 [item] Network"]];
        said = await Say(R, "click Network", app);
        Check(said!.Contains("Pressed") && app.SidePage == 1, "any app: not in the main list = the sidebar is searched too");

        // never slow
        app = Paged(0, ["e1 [item] Same"], ["e1 [item] Same"], ["e1 [item] Same"], ["e1 [item] Same"], ["e1 [item] Same"], ["e1 [item] Same"]);
        await Say(R, "click Omega", app);
        Check(app.Calls.Count(c => c.Contains("\"down\"")) <= 3 && app.Page == 0, "any app: a list that shows nothing new is left at once");
        var budget = AnyAppSkills.ScrollBudgetMs; AnyAppSkills.ScrollBudgetMs = 0;
        app = Paged(0, ["e1 [item] Alpha"], ["e2 [item] Beta"]);
        Check(await Say(R, "click Beta", app) == null && !app.Calls.Any(c => c.StartsWith("scroll_view")), "any app: the time limit is obeyed");
        AnyAppSkills.ScrollBudgetMs = budget;

        // Russian screen
        app = new App() { Screen = "\"3KcnopT\" @100,100", RussianScreen = "\"Экспорт\" @100,100" };
        said = await Say(R, "click Export", app);
        Check(said!.Contains("Pressed") && app.Calls.Any(c => c.Contains("\"click\":") && c.Contains("\"lang\":\"ru\"")), "any app: a Russian app is read with the Russian reader");

        // screen text (apps with no controls)
        app = new App() { Screen = "\"Export\" @100,100\n\"Help\" @200,100" };
        said = await Say(R, "eksport tugmasini bos", app);
        Check(said == null || said.Contains("Export"), "any app: screen text route runs without error");
        said = await Say(R, "click Export", app);
        Check(said!.Contains("Pressed") && app.Calls.Any(c => c.StartsWith("screen_text") && c.Contains("\"click\":\"Export\"")), "any app: clicks the words when there are no controls");
        app = new App() { Screen = "\"How to Export your data\" @100,100" };
        Check(await Say(R, "click Export", app) == null, "any app: a word inside a sentence is not a button");
        app = new App() { Screen = "\"Export\" @100,100\n\"Export\" @500,500" };
        Check(await Say(R, "click Export", app) == null, "any app: the same words twice are not guessed");
        app = new App(Enumerable.Range(1, 9).Select(i => $"e{i} [button] B{i}").ToArray()) { Screen = "\"Export\" @100,100" };
        Check(await Say(R, "click Export", app) == null && !app.Calls.Any(c => c.StartsWith("screen_text")), "any app: a normal window is never clicked by screen text");

        // switches
        Check(Ids("Bluetooth tumblerini yoq") == "ui.toggle" && Ids("turn off the Night light switch") == "ui.toggle" && Ids("сними галочку Звук") == "ui.toggle" && Ids("Eslatma katagini o‘chir") == "ui.toggle", "any app: switch wording");
        app = new App("e1 [button] Night light =\"off\"");
        app.On = (what, r2) => ["e1 [button] Night light =\"on\""];
        said = await Say(R, "turn on the Night light switch", app);
        Check(said!.Contains("is on") && app.Acts.Count() == 1, "any app: switches on and proves it");
        said = await Say(R, "turn on the Night light switch", app);
        Check(said!.Contains("already") && app.Acts.Count() == 1, "any app: already on = not touched");
        app = new App("e1 [button] Night light");
        Check(await Say(R, "turn off the Night light switch", app) == null && !app.Acts.Any(), "any app: unknown state is never flipped");

        // where is it
        app = new App("e1 [button] Share");
        said = await Say(R, "where is the Share button", app);
        Check(said!.Contains("red frame") && app.Acts.Single().StartsWith("highlight_control"), "any app: shows, does not press");

        Check(F("menu", I("Menu")).Kind == MatchKind.One && F("Switch", I("Switch")).Kind == MatchKind.One, "any app: a button named like a filler word is still found");

        // fields
        app = new App("e1 [edit] First name", "e2 [edit] Email");
        said = await Say(R, "type Ali into the First name field", app);
        Check(said!.Contains("Filled") && app.Acts.Single().Contains("\"submit\":false"), "any app: fills the named field, no Enter");

        // Part 9: OCR numbered screenshot marks (Set-of-Mark)
        var ocrRows = new List<OcrRow>
        {
            new([new("File", 10, 10, 30, 16), new("Edit", 120, 10, 30, 16), new("Save", 230, 10, 36, 16), new("As", 272, 10, 18, 16)]),
            new([new("|", 350, 10, 4, 16), new("4000", 10, 50, 40, 16), new("1234", 55, 50, 40, 16), new("5678", 100, 50, 40, 16), new("9010", 145, 50, 40, 16)]),
            new([new("File", 12, 12, 28, 14)]) // duplicate overlapping center
        };
        var marks = ScreenText.BuildMarks(ocrRows);
        Check(marks.Count == 4, $"p9: horizontal gap splits toolbar, groups 'Save As', drops '|', deduplicates overlap (got {marks.Count})");
        Check(marks[0].Id == 1 && marks[0].Text == "File" && marks[1].Text == "Edit" && marks[2].Text == "Save As", "p9: mark numbering and labels in reading order");
        Check(!ScreenText.FormatMarks(marks).Contains("4000") && ScreenText.FormatMarks(marks).Contains("number hidden"), "p9 security: card-like numbers masked in mark legend");
        var set = new ScreenMarkSet(marks, 100, 200, 500, 300);
        var hit = ScreenText.ResolveMark(set, 3);
        Check(hit is { Text: "Save As" } && hit.Value.Px == 100 + 260 && hit.Value.Py == 200 + 18, "p9: ResolveMark converts mark ID to exact desktop pixels");
        Check(ScreenText.ResolveMark(set, 0) == null && ScreenText.ResolveMark(set, 99) == null && ScreenText.ResolveMark(null, 1) == null, "p9 negative: invalid/stale mark IDs rejected");

        // Part 14: hard cases (admin/elevated, loading screens, pop-up dialogs, duplicate button positions)
        Check(HardCases.AdminMessage("RegEdit").Contains("Administrator") && HardCases.AdminMessage("RegEdit").Contains("Do NOT retry"), "p14: admin message tells AI not to retry");
        Check(HardCases.HungMessage("Excel").Contains("not responding"), "p14: hung window message");
        Check(HardCases.IsLoadingSnapshot("App", [("text", "Yuklanmoqda..."), ("button", "Cancel")]) != null, "p14: detects Uzbek loading screen");
        Check(HardCases.IsLoadingSnapshot("App", [("text", "Please wait")]) != null, "p14: detects English loading screen");
        Check(HardCases.IsLoadingSnapshot("App", Enumerable.Range(1, 6).Select(i => ("button", "B" + i)).Append(("text", "Loading")).ToList()) == null, "p14 negative: normal busy window with many controls is not a loading screen");
        Check(HardCases.DescribePopup("#32770", "Confirm", [("button", "OK")]) != null, "p14: detects Win32 #32770 modal dialog");
        Check(HardCases.DescribePopup("Chrome_WidgetWin_1", "Save?", [("button", "Save"), ("button", "Don't Save"), ("button", "Cancel")]) != null, "p14: detects small Save/Cancel dialog");
        Check(HardCases.DescribePopup("Notepad", "Main", Enumerable.Range(1, 12).Select(i => ("button", i == 1 ? "Save" : i == 2 ? "Cancel" : "Tool" + i)).ToList()) == null, "p14 negative: full main window is not flagged as a pop-up");
        Check(HardCases.PositionHint(50, 50, 0, 0, 900, 900) == "top-left"
              && HardCases.PositionHint(450, 450, 0, 0, 900, 900) == "center"
              && HardCases.PositionHint(850, 850, 0, 0, 900, 900) == "bottom-right"
              && HardCases.PositionHint(50, 50, 0, 0, 0, 0) == "unknown", "p14: PositionHint labels screen regions accurately");
        var dupMsg = HardCases.DescribeDuplicates("Delete", [("Button", "Delete", "top-right"), ("Button", "Delete", "bottom-left")]);
        Check(dupMsg.Contains("#1 [Button] Delete (top-right)") && dupMsg.Contains("#2 [Button] Delete (bottom-left)") && dupMsg.Contains("Do NOT guess"), "p14: duplicate buttons report positions and refuse to guess");
    }
}
