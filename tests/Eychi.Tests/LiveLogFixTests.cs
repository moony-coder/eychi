using System.Text.Json.Nodes;
using Eychi.Services;

// Cases taken from a real session log.
static class LiveLogFixTests
{
    public static void Run()
    {
        var none = new List<(string, string, string)>();
        var looked = new List<(string, string, string)> { ("look_screen", "{}", "OK") };
        var typed = new List<(string, string, string)> { ("type_text", "{}", "OK. Typed 5 characters.") };
        Check("promise with no action is doubted", DoneCheck.Check("Katta matnli testni yozishni boshlayman.", none) == DoneCheck.Doubt.Promised);
        Check("looking is not starting", DoneCheck.Check("Poyga boshlanishini kutaman.", looked) == DoneCheck.Doubt.Promised);
        Check("after a real action no doubt", DoneCheck.Check("Endi yozaman.", typed) == DoneCheck.Doubt.None);
        Check("plain answer is fine", DoneCheck.Check("Bu TypeRacer sayti.", none) == DoneCheck.Doubt.None);
        Check("screenshot only when asked", ActionChecks.WantsScreenshot("skrinshot ol") && ActionChecks.WantsScreenshot("take a screenshot") && !ActionChecks.WantsScreenshot("Yozishni boshla"));
        Check("browser title", ActionChecks.IsBrowserTitle("YouTube - Google Chrome") && !ActionChecks.IsBrowserTitle("Telegram"));
        Check("pointing words", ActionChecks.PointsAtSomething("Ana bu faylni udalit qil.") && !ActionChecks.PointsAtSomething("Google ni och."));
        Check("closing a site closes its tab only", FastPath.TryMatch("Youtube yop")?.Main.Tool == "close_tab");

        static System.Text.Json.JsonElement J(string s) => System.Text.Json.JsonDocument.Parse(s).RootElement;
        Check("a space can be typed", ActionChecks.TextToType(J("{\"text\":\" \"}")) == " ");
        bool refused = false; try { ActionChecks.TextToType(J("{\"text\":\"\"}")); } catch (ToolException) { refused = true; }
        Check("nothing is still refused", refused);

        JsonObject Body(string tool) => DeepSeek.Payload("s", [new JsonObject { ["role"] = "assistant", ["tool_calls"] = new JsonArray(new JsonObject { ["function"] = new JsonObject { ["name"] = tool } }) }], [], null, false);
        Check("small replies while controlling", (int)Body("look_screen")["max_tokens"]! == DeepSeek.ControlTokens);
        Check("full replies for documents", (int)Body("read_file")["max_tokens"]! == DeepSeek.MaxTokens);


        var skills = SkillRegistry.Standard();
        var query = skills.Match("Youtubeda Ronaldu Messiga qarshi deb yoz.")?.Calls[0].Args["query"];
        Check("'deb' is not searched: " + query, query == "Ronaldu Messiga qarshi");
        Check("asked to wait = waiting is fine", DoneCheck.Check("Siz boshlaysiz, men kutaman.", none, "Hozir o‘yinni o‘zim boshlayman.") == DoneCheck.Doubt.None);
        Check("asked to start = waiting is not enough", DoneCheck.Check("Poyga boshlanishini kutaman.", none, "Boshlagin boshlandi.") == DoneCheck.Doubt.Promised);
        foreach (var say in new[] { "2048 uyinin och google da", "2048 o‘yin noch.", "Googleʼning dini o‘yiniga kir.", "Type reyserga kir.", "Monkeytype och" })
            Check("game opens at once: " + say, FastPath.TryMatch(say)?.Main.Tool == "open_item" && skills.Match(say) == null);
        Check("game words inside a longer request go to the AI", FastPath.TryMatch("2048 o‘ynashni boshla") == null);
        Check("movement keys may repeat", ActionChecks.GameKeys("left down").Length == 2);
        bool no = false; try { ActionChecks.GameKeys("enter"); } catch (ToolException) { no = true; }
        Check("enter may not repeat", no);
        foreach (var say in new[] { "Bo‘ldi, chiqib ket, stop.", "Bo‘ldi.", "To‘xtab, to‘xtat.", "Stop, iltimos" })
            Check("stops at once: " + say, WakeWord.IsStop(say));
        foreach (var say in new[] { "Bo‘ldi, Youtubeni yop.", "Bo‘ldimi?", "chiqib ket", "iltimos" })
            Check("is not a stop: " + say, !WakeWord.IsStop(say));
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + "live log: " + name);
        if (!ok) Environment.ExitCode = 1;
    }
}
