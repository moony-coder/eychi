using System.Text.Json;
using Eychi.Services;

static class Stage42Tests
{
    public static void Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        bool Throws(Action a) { try { a(); return false; } catch (ToolException) { return true; } }
        OcrRow Row(int y, params string[] words) => new(words.Select((w, i) => new OcrWordBox(w, i * 100, y, 80, 20)).ToList());

        var rows = new[] { Row(200, "Look", "here"), Row(0, "Save", "as"), Row(400, "OK", "Cancel"), Row(600, "Save") };
        Check("ocr: whole words only", ScreenText.Find(rows, "OK").Count == 1);
        Check("ocr: every twin is reported", ScreenText.Find(rows, "save").Count == 2);
        Check("ocr: a phrase picks one, ignoring punctuation", ScreenText.Find(rows, "Save as...").Single().Words.Count == 2);
        Check("ocr: centre of one word in a row", ScreenText.Centre(ScreenText.Find(rows, "Cancel")[0].Words) == (140, 410));
        var text = ScreenText.Format(rows, 1001, 1001);
        Check("ocr: reading order with 0-1000 points", text.IndexOf("Save as") < text.IndexOf("Look") && text.Contains("\"Save as\" @90,10"));
        Check("ocr: query filters", !ScreenText.Format(rows, 1001, 1001, "cancel").Contains("Look"));
        Check("ocr: too little text is not enough", !ScreenText.Enough(rows.Take(2).ToList()));
        Check("ocr: card numbers are hidden", !ScreenText.Mask("card 8600 1234 5678 9012 ok").Contains("8600") && ScreenText.Mask("year 2026, 150000").Contains("150000"));

        Check("excel: cell names", LiveOfficeRules.Cell("c12") == (12, 3) && LiveOfficeRules.Cell("AA1") == (1, 27) && LiveOfficeRules.Name(12, 3) == "C12" && LiveOfficeRules.Name(1, 27) == "AA1");
        Check("excel: bad cell refused", Throws(() => LiveOfficeRules.Cell("A0")) && Throws(() => LiveOfficeRules.Cell("A1:B2")));
        object V(string json) => LiveOfficeRules.Value(JsonDocument.Parse(json).RootElement);
        Check("excel: numbers stay numbers", V("5") is 5.0);
        Check("excel: phone and leading zero stay text", (string)V("\"+998901234567\"") == "'+998901234567" && (string)V("\"007\"") == "'007");
        Check("excel: ordinary formula passes", (string)V("\"=SUM(B2:B9)\"") == "=SUM(B2:B9)");
        Check("excel: formulas that reach outside are refused", new[] { "=WEBSERVICE(A1)", "=HYPERLINK(\"x\")", "=cmd|' /c calc'!A1", "=[other.xlsx]S!A1" }.All(f => Throws(() => V(JsonSerializer.Serialize(f)))));
        Check("excel: too many cells refused", Throws(() => LiveOfficeRules.Grid(Enumerable.Repeat(JsonDocument.Parse("[1,2,3,4,5,6]").RootElement, 100).ToArray())));

        Check("groups: new tools", ToolGroups.Of("screen_text") == "screen" && ToolGroups.Of("office_write") == "office");
    }
}
