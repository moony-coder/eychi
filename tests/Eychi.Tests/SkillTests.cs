using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Eychi.Models;
using Eychi.Services;

public static class SkillTests
{
    sealed class Gate : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
    sealed class Fake(string body) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    /// <summary>A pretend PC: every call is recorded; the window title changes after Enter only if the "site works".</summary>
    static (ToolRegistry Tools, List<string> Calls) Pc(bool siteWorks = true, bool windowOpen = true, string? broken = null)
    {
        var tools = new ToolRegistry(); var calls = new List<string>(); var typed = ""; var title = "YouTube - Google Chrome";
        void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
            tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                (a, _) => { calls.Add(name + " " + a.GetRawText()); return name == broken ? throw new ToolException("broken") : Task.FromResult(run(a)); }));
        Add("switch_window", _ => windowOpen ? "OK." : throw new ToolException("no window"));
        Add("open_item", _ => "OK."); Add("wait_for_window", _ => "OK."); Add("launch_app", _ => "OK.");
        Add("type_text", a => { typed = a.GetProperty("text").GetString()!; return "OK."; });
        Add("press_keys", a => { if (siteWorks && a.GetProperty("keys").GetString() == "enter") title = typed + " - YouTube - Google Chrome"; return "OK."; });
        Add("list_windows", _ => "1. " + title);
        Add("set_volume", _ => "OK. Changed and checked: volume 65%, muted=False.");
        Add("set_brightness", _ => "OK. Brightness changed from 40% to 60%.");
        return (tools, calls);
    }

    static ToolContext Ctx() => new() { Gate = new Gate(), OutputFolder = Path.GetTempPath(), Ct = default };
    static Task<string?> Exec(SkillRegistry r, string say, ToolRegistry tools, ToolContext? ctx = null) =>
        r.Match(say) is { } plan ? SkillExecutor.Run(plan, tools, ctx ?? Ctx(), (_, _) => Task.CompletedTask) : Task.FromResult<string?>("NO MATCH");

    public static async Task Run()
    {
        string[] meet = ["Meet"];
        Check(!BrowserSkills.IsSiteWindow("Meeting plan.docx - Word", meet) && !BrowserSkills.IsSiteWindow("Meet the team - Google Chrome", meet), "skills: a similar word is not the site");
        Check(BrowserSkills.IsSiteWindow("Google Meet - Google Chrome", meet) && BrowserSkills.IsSiteWindow("Inbox (3) - a@b.com - Gmail - Google Chrome", ["Gmail"]), "skills: the site's own window is found");
        var r = SkillRegistry.Standard();
        string Ids(string say) => r.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";

        Check(Ids("open youtube and then write ronaldo") == "youtube.search:ronaldo", "skills: open youtube and then write X");
        Check(Ids("Youtube’da Ronaldo qidir.") == "youtube.search:Ronaldo", "skills: Uzbek search keeps the user's spelling");
        Check(Ids("открой ютуб и напиши роналдо") == "youtube.search:роналдо", "skills: Russian");
        Check(Ids("search tom and jerry on youtube") == "youtube.search:tom and jerry", "skills: 'and' inside a title");
        Check(Ids("open youtube and write ronaldo and then like the video") == "-", "skills: a second command is never typed into the box");
        Check(Ids("increase brightness") == "brightness.change:up" && Ids("turn the volume down") == "volume.change:down", "skills: everyday wording needs no AI");
        Check(Ids("set volume to 30 percent") == "volume.change:30" && Ids("ovozni 40 foiz qil") == "volume.change:40", "skills: exact level");
        Check(Ids("increase volume and decrease brightness") == "volume.change:up+brightness.change:down", "skills: two commands");
        Check(Ids("open telegram and write hello to Ali") == "-", "skills: half-known commands go to the AI");

        var (tools, calls) = Pc();
        var said = await Exec(r, "open youtube and write ronaldo", tools);
        Check(said == "Typed “ronaldo” into YouTube search.", "skills: verified search says so");
        Check(calls.Any(c => c.StartsWith("type_text") && c.Contains("ronaldo")) && !calls.Any(c => c.Contains("search_query")), "skills: typed like a person, no search URL");
        Check(!calls.Any(c => c.StartsWith("open_item")), "skills: an open YouTube window is reused");

        (tools, calls) = Pc(siteWorks: false);
        said = await Exec(r, "open youtube and write ronaldo", tools);
        Check(said!.Contains("cannot confirm"), "skills: no proof = never says done");
        Check(calls.Any(c => c.StartsWith("press_keys") && c.Contains("\"/\"")), "skills: second way is tried");

        (tools, calls) = Pc(windowOpen: false, broken: "open_item");
        Check(await Exec(r, "youtube’da ronaldo qidir", tools) == null, "skills: nothing touched = the agent takes over");

        (tools, calls) = Pc(broken: "set_volume");
        Check(await Exec(r, "increase volume", tools) == null, "skills: a broken tool is not reported as done");

        (tools, _) = Pc();
        Check(await Exec(r, "increase volume", tools) == "Volume is now 65%.", "skills: the answer shows the real number");

        var ctx = Ctx();
        await Exec(r, "youtube’da ronaldo qidir", tools, ctx);
        Check(!ctx.ReadOutsideText, "skills: reading window titles for proof does not taint the conversation");

        var route = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "route", ["arguments"] = """{"lang":"en","steps":[{"skill":"volume.change","args":{"direction":"up"}}]}""" } }) } }) }.ToJsonString();
        var ai = new Fake(route);
        (tools, _) = Pc();
        var engine = new AgentEngine(tools, new Gate(), true, ai);
        TaskProgress? last = null;
        await foreach (var p in engine.RunAsync("the sound is too quiet, make it stronger", default)) last = p;
        Check(ai.Requests == 1 && last?.Kind == ProgressKind.Done && last.Detail.Contains("65%") == true, "skills: unknown wording = one small AI call, app writes the answer");
        Check(SkillRouter.Read(r, JsonNode.Parse("""{"tool_calls":[{"function":{"name":"route","arguments":"{\"lang\":\"en\",\"steps\":[{\"skill\":\"disk.format\"}]}"}}]}""") as JsonObject) == null, "skills: invented skill is refused");
        var payloadLen = SkillRouter.Payload(r, "x").ToJsonString().Length;
        Console.WriteLine($"INFO router payload length: {payloadLen}/2500");
        Check(payloadLen < 2500, "skills: the router request stays small");

        // ── Keyword matching, SkillRouter filtering, and Harmless look tools
        Check(!r.MightRoute("find my report") && !r.MightRoute("open the first one"), "skills: MightRoute is false for 'find my report' and 'open the first one'");
        Check(!r.MightRoute("opposite side of the position") && !r.MightRoute("my.command file"), "skills: keywords match only at word start and bounded TLDs");
        Check(r.MightRoute("check github.com") && r.MightRoute("open this site"), "skills: domain and word-start site keywords match");
        var routedJson = SkillRouter.Payload(r, "the sound is too quiet").ToJsonString();
        Check(routedJson.Contains("volume.change(") && routedJson.Contains("app.open(") && !routedJson.Contains("youtube.search(") && !routedJson.Contains("browser.zoom("),
            "skills: router sends only keyword-matched skills plus no-keyword skills");
        {
            var lookPc = new FakeBrowserPc();
            var lookRun = new SkillRun(lookPc.Tools, Ctx(), new Dictionary<string, string>());
            foreach (var t in new[] { "list_windows", "switch_window", "wait_for_window", "screen_snapshot" })
                await lookRun.Call(t, new { title = "YouTube" });
            Check(!lookRun.Touched, "skills: looking tools do not count as touching");
            var extraTools = new ToolRegistry();
            foreach (var t in new[] { "screen_text", "read_screen", "look_screen", "wait_for", "wait", "read_window_text" })
                extraTools.Add(new ToolDef(t, t, Arg.Schema("""{"type":"object","properties":{}}"""), _ => t, (_, _) => Task.FromResult("OK.")));
            var extraRun = new SkillRun(extraTools, Ctx(), new Dictionary<string, string>());
            foreach (var t in new[] { "screen_text", "read_screen", "look_screen", "wait_for", "wait", "read_window_text" })
                await extraRun.Call(t, new { });
            Check(!extraRun.Touched, "skills: Harmless includes screen_text, read_screen, look_screen, wait_for, wait, read_window_text");
        }

        await RunBatch1(r);
    }

    sealed class FakeBrowserPc
    {
        public ToolRegistry Tools { get; } = new();
        public List<string> Calls { get; } = new();
        public List<string> Windows { get; set; } = ["YouTube - Google Chrome"];
        public Func<string> Snapshot { get; set; } = () => "SNAPSHOT#1 window «YouTube - Google Chrome», 0 controls:";
        public Func<string, string>? OnAct { get; set; }
        public Func<string, string>? OnKeys { get; set; }
        public Func<string, string>? OnType { get; set; }
        public Func<string, string>? OnOpen { get; set; }
        public Func<string, string>? OnSwitch { get; set; }
        public string? Broken { get; set; }

        public FakeBrowserPc()
        {
            void Add(string name, Func<System.Text.Json.JsonElement, string> run) =>
                Tools.Add(new ToolDef(name, name, Arg.Schema("""{"type":"object","properties":{}}"""), _ => name,
                    (a, _) =>
                    {
                        Calls.Add(name + " " + a.GetRawText());
                        if (name == Broken) throw new ToolException("broken " + name);
                        return Task.FromResult(run(a));
                    }));

            Add("list_windows", _ => Windows.Count == 0 ? "No other windows are open." : string.Join("\n", Windows.Select((w, i) => $"{i + 1}. {w}")));
            Add("switch_window", a =>
            {
                var t = a.GetProperty("title").GetString() ?? "";
                if (OnSwitch != null) return OnSwitch(t);
                var hit = Windows.FirstOrDefault(w => w.Contains(t, StringComparison.OrdinalIgnoreCase));
                return hit != null ? $"OK. In front now: {hit}." : throw new ToolException("no window");
            });
            Add("open_item", a =>
            {
                var target = a.GetProperty("target").GetString() ?? "";
                return OnOpen != null ? OnOpen(target) : "OK. Opened.";
            });
            Add("wait_for_window", a =>
            {
                var t = a.GetProperty("title").GetString() ?? "";
                return Windows.Any(w => w.Contains(t, StringComparison.OrdinalIgnoreCase)) ? "OK." : throw new ToolException("timeout");
            });
            Add("screen_snapshot", _ => Snapshot());
            Add("act", a =>
            {
                var r = a.TryGetProperty("ref", out var rv) ? rv.GetString() ?? "" : "";
                return OnAct != null ? OnAct(r) : $"OK. Clicked {r}.";
            });
            Add("type_text", a =>
            {
                var text = a.GetProperty("text").GetString() ?? "";
                return OnType != null ? OnType(text) : "OK.";
            });
            Add("press_keys", a =>
            {
                var keys = a.GetProperty("keys").GetString() ?? "";
                return OnKeys != null ? OnKeys(keys) : "OK. Keys pressed.";
            });
        }
    }

    static async Task RunBatch1(SkillRegistry r)
    {
        string Ids(string say) => r.Match(say) is { } p ? string.Join("+", p.Calls.Select(c => c.Skill.Id + ":" + string.Join(",", c.Args.Values))) : "-";

        // ── Phrase matching in EN / UZ / RU
        Check(Ids("play the first video") == "youtube.play_result:first", "batch1: youtube.play_result en");
        Check(Ids("2-videoni och") == "youtube.play_result:2", "batch1: youtube.play_result uz");
        Check(Ids("включи третье видео") == "youtube.play_result:третье", "batch1: youtube.play_result ru");

        Check(Ids("pause the video") == "youtube.pause:" && Ids("videoni pauza qil") == "youtube.pause:" && Ids("останови видео") == "youtube.pause:", "batch1: youtube.pause en/uz/ru");
        Check(Ids("resume the video") == "youtube.play:" && Ids("youtube'dagi videoni davom ettir") == "youtube.play:" && Ids("продолжи видео") == "youtube.play:", "batch1: youtube.play en/uz/ru");
        Check(Ids("enter full screen") == "youtube.fullscreen:on" && Ids("exit full screen") == "youtube.fullscreen:off", "batch1: youtube.fullscreen en");
        Check(Ids("videoni to'liq ekranga o'tkaz") == "youtube.fullscreen:on" && Ids("to'liq ekrandan chiq") == "youtube.fullscreen:off", "batch1: youtube.fullscreen uz");
        Check(Ids("во весь экран на ютубе") == "youtube.fullscreen:on" && Ids("выйди из полноэкранного режима") == "youtube.fullscreen:off", "batch1: youtube.fullscreen ru");
        Check(Ids("mute the video") == "youtube.mute:on" && Ids("unmute youtube") == "youtube.mute:off", "batch1: youtube.mute en");
        Check(Ids("videoni ovozsiz qil") == "youtube.mute:on" && Ids("youtube'da ovozni yoq") == "youtube.mute:off", "batch1: youtube.mute uz");
        Check(Ids("выключи звук в видео") == "youtube.mute:on" && Ids("включи звук на ютубе") == "youtube.mute:off", "batch1: youtube.mute ru");
        Check(Ids("skip forward 20 seconds") == "youtube.skip:forward,20" && Ids("rewind 10 seconds") == "youtube.skip:back,10", "batch1: youtube.skip en");
        Check(Ids("15 soniya oldinga o'tkaz") == "youtube.skip:forward,15" && Ids("videoni orqaga o'tkaz") == "youtube.skip:back", "batch1: youtube.skip uz");
        Check(Ids("перемотай на 10 секунд назад") == "youtube.skip:back,10" && Ids("перемотай вперед") == "youtube.skip:forward", "batch1: youtube.skip ru");
        Check(Ids("set video speed to 1.5") == "youtube.speed:1.5" && Ids("slow down the video") == "youtube.speed:down", "batch1: youtube.speed en");
        Check(Ids("video tezligini 2x qil") == "youtube.speed:2" && Ids("videoni tezlashtir") == "youtube.speed:up", "batch1: youtube.speed uz");
        Check(Ids("скорость видео 1.25") == "youtube.speed:1.25" && Ids("обычная скорость видео") == "youtube.speed:1", "batch1: youtube.speed ru");

        Check(Ids("open github.com") == "browser.open_site:github.com" && Ids("go to wikipedia") == "browser.open_site:wikipedia", "batch1: browser.open_site en");
        Check(Ids("kun.uz saytini och") == "browser.open_site:kun.uz" && Ids("открой сайт github") == "browser.open_site:github", "batch1: browser.open_site uz/ru");
        Check(Ids("open google and search weather in tashkent") == "browser.google:weather in tashkent", "batch1: browser.google en");
        Check(Ids("google'da ob havo qidir") == "browser.google:ob havo" && Ids("загугли рецепт плова") == "browser.google:рецепт плова", "batch1: browser.google uz/ru");
        Check(Ids("new tab") == "browser.new_tab:" && Ids("yangi varaq och") == "browser.new_tab:" && Ids("открой новую вкладку") == "browser.new_tab:", "batch1: browser.new_tab en/uz/ru");
        Check(Ids("close this tab") == "browser.close_tab:" && Ids("varaqni yop") == "browser.close_tab:" && Ids("закрой вкладку") == "browser.close_tab:", "batch1: browser.close_tab en/uz/ru");
        Check(Ids("reopen closed tab") == "browser.reopen_tab:" && Ids("yopilgan tabni qayta och") == "browser.reopen_tab:" && Ids("восстанови закрытую вкладку") == "browser.reopen_tab:", "batch1: browser.reopen_tab en/uz/ru");
        Check(Ids("next tab") == "browser.next_tab:next" && Ids("oldingi varaqqa o't") == "browser.next_tab:prev" && Ids("следующая вкладка") == "browser.next_tab:next", "batch1: browser.next_tab en/uz/ru");
        Check(Ids("go back") == "browser.back:" && Ids("orqaga qayt") == "browser.back:" && Ids("вернись назад") == "browser.back:", "batch1: browser.back en/uz/ru");
        Check(Ids("go forward") == "browser.forward:" && Ids("oldinga o't") == "browser.forward:" && Ids("вперёд") == "browser.forward:", "batch1: browser.forward en/uz/ru");
        Check(Ids("reload the page") == "browser.reload:" && Ids("sahifani yangila") == "browser.reload:" && Ids("перезагрузи страницу") == "browser.reload:", "batch1: browser.reload en/uz/ru");
        Check(Ids("zoom in") == "browser.zoom:in" && Ids("sahifani uzoqlashtir") == "browser.zoom:out" && Ids("сбрось масштаб") == "browser.zoom:reset", "batch1: browser.zoom en/uz/ru");
        Check(Ids("find pricing on this page") == "browser.find_on_page:pricing", "batch1: browser.find_on_page en");
        Check(Ids("sahifada narx top") == "browser.find_on_page:narx" && Ids("найди на странице адрес") == "browser.find_on_page:адрес", "batch1: browser.find_on_page uz/ru");
        Check(Ids("save this page") == "browser.download_page:" && Ids("sahifani yuklab ol") == "browser.download_page:" && Ids("сохрани эту страницу") == "browser.download_page:", "batch1: browser.download_page en/uz/ru");

        // ── Longer / ordinary / ambiguous sentences must NOT match
        foreach (var bad in new[]
        {
            "davom ettir",
            "stop",
            "mute",
            "ovozni o'chir",
            "kattalashtir",
            "kichraytir",
            "please pause the recording before leaving",
            "play the first video and subscribe to the channel",
            "open youtube and write ronaldo and then like the video",
            "open google and search cats and then click the first link",
            "find cat and then delete it on this page",
            "go back to the kitchen and tell me what you think about this article",
            "zoom in on the corner of my photo inside photoshop please",
            "save this page into my secret notes and email it to Ali",
            "reload the gun in the game I am playing right now",
            "open my chrome browser because I want to check my homework later",
            "google chrome is running slowly today can you check why",
            "youtube is down right now please help me fix the internet",
            "find my report",
            "new tab is not working when I press the button on the top left"
        })
        {
            Check(Ids(bad) == "-", $"batch1: no match for '{bad}'");
        }

        // ── youtube.play_result: verified, no-proof, broken
        {
            var pc = new FakeBrowserPc
            {
                Windows = ["ronaldo - YouTube - Google Chrome"],
                Snapshot = () => "SNAPSHOT#1 window «ronaldo - YouTube - Google Chrome», 4 controls:\ne1 [link] Home\ne2 [link] 10:24\ne3 [link] Ronaldo Best Goals 2024\ne4 [link] Ronaldo Documentary"
            };
            pc.OnAct = rf => { if (rf == "e3") { pc.Windows = ["Ronaldo Best Goals 2024 - YouTube - Google Chrome"]; pc.Snapshot = () => "SNAPSHOT#2:\ne9 [button] Pause (k)"; } return $"OK. Clicked {rf}."; };
            var res = await Exec(r, "play the first video", pc.Tools);
            Check(res == "Playing “Ronaldo Best Goals 2024” on YouTube." && pc.Calls.Any(c => c.Contains("e3")), "batch1: youtube.play_result verified skips nav & duration");

            pc = new FakeBrowserPc
            {
                Windows = ["ronaldo - YouTube - Google Chrome"],
                Snapshot = () => "SNAPSHOT#1:\ne3 [link] Ronaldo Best Goals 2024"
            };
            res = await Exec(r, "play the first video", pc.Tools);
            Check(res!.Contains("cannot confirm"), "batch1: youtube.play_result no proof");

            pc = new FakeBrowserPc { Broken = "act", Windows = ["ronaldo - YouTube - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne3 [link] Ronaldo Best Goals 2024" };
            res = await Exec(r, "play the first video", pc.Tools);
            Check(res == null, "batch1: youtube.play_result broken act");
        }

        // ── youtube.pause / youtube.play
        {
            bool playing = true;
            var pc = new FakeBrowserPc { Snapshot = () => playing ? "SNAPSHOT#1:\ne5 [button] Pause (k)" : "SNAPSHOT#1:\ne5 [button] Play (k)" };
            pc.OnAct = _ => { playing = !playing; return "OK."; };
            Check(await Exec(r, "pause the video", pc.Tools) == "YouTube video paused.", "batch1: youtube.pause verified");
            Check(await Exec(r, "pause the video", pc.Tools) == "YouTube video is already paused.", "batch1: youtube.pause already paused");
            Check(await Exec(r, "resume the video", pc.Tools) == "YouTube video resumed.", "batch1: youtube.play verified");

            pc = new FakeBrowserPc { Snapshot = () => "SNAPSHOT#1:\ne5 [button] Pause (k)" };
            Check((await Exec(r, "pause the video", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.pause no proof");
            pc = new FakeBrowserPc { Snapshot = () => "SNAPSHOT#1:\ne5 [button] Play (k)" };
            Check((await Exec(r, "resume the video", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.play no proof");

            pc = new FakeBrowserPc { Broken = "switch_window" };
            Check(await Exec(r, "pause the video", pc.Tools) == null, "batch1: youtube.pause broken before touching = agent takes over");
            pc = new FakeBrowserPc { Broken = "act", Snapshot = () => "SNAPSHOT#1:\ne5 [button] Play (k)" };
            Check(await Exec(r, "resume the video", pc.Tools) == null, "batch1: youtube.play broken act");
        }

        // ── youtube.fullscreen
        {
            bool full = false;
            var pc = new FakeBrowserPc { Snapshot = () => full ? "SNAPSHOT#1:\ne6 [button] Exit full screen (f)" : "SNAPSHOT#1:\ne6 [button] Full screen (f)" };
            pc.OnAct = _ => { full = !full; return "OK."; };
            Check(await Exec(r, "enter full screen", pc.Tools) == "YouTube is now in full screen.", "batch1: youtube.fullscreen on verified");
            Check(await Exec(r, "exit full screen", pc.Tools) == "Exited YouTube full screen.", "batch1: youtube.fullscreen off verified");

            pc = new FakeBrowserPc { Snapshot = () => "SNAPSHOT#1:\ne6 [button] Full screen (f)" };
            Check((await Exec(r, "enter full screen", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.fullscreen no proof");
            pc = new FakeBrowserPc { Broken = "screen_snapshot" };
            Check(await Exec(r, "enter full screen", pc.Tools) == null, "batch1: youtube.fullscreen broken snapshot = not started");
        }

        // ── youtube.mute
        {
            bool muted = false;
            var pc = new FakeBrowserPc { Snapshot = () => muted ? "SNAPSHOT#1:\ne7 [button] Unmute (m)" : "SNAPSHOT#1:\ne7 [button] Mute (m)" };
            pc.OnAct = _ => { muted = !muted; return "OK."; };
            Check(await Exec(r, "mute the video", pc.Tools) == "YouTube video muted.", "batch1: youtube.mute on verified");
            Check(await Exec(r, "unmute youtube", pc.Tools) == "YouTube video unmuted.", "batch1: youtube.mute off verified");

            pc = new FakeBrowserPc { Snapshot = () => "SNAPSHOT#1:\ne7 [button] Mute (m)" };
            Check((await Exec(r, "mute the video", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.mute no proof");
            pc = new FakeBrowserPc { Broken = "act", Snapshot = () => "SNAPSHOT#1:\ne7 [button] Mute (m)" };
            Check(await Exec(r, "mute the video", pc.Tools) == null, "batch1: youtube.mute broken act");
        }

        // ── youtube.skip
        {
            int sec = 60;
            var pc = new FakeBrowserPc { Snapshot = () => $"SNAPSHOT#1:\ne8 [text] {sec / 60}:{sec % 60:D2} / 10:00" };
            pc.OnKeys = k => { if (k.Contains("l")) sec += 10; if (k.Contains("j")) sec -= 10; return "OK."; };
            Check(await Exec(r, "skip forward 10 seconds", pc.Tools) == "Skipped forward to 1:10 on YouTube.", "batch1: youtube.skip verified");
            Check(await Exec(r, "rewind 10 seconds", pc.Tools) == "Skipped back to 1:00 on YouTube.", "batch1: youtube.skip back verified");

            pc = new FakeBrowserPc { Snapshot = () => "SNAPSHOT#1:\ne8 [text] No timestamp" };
            Check((await Exec(r, "skip forward 10 seconds", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.skip no proof");
            pc = new FakeBrowserPc { Broken = "press_keys" };
            Check(await Exec(r, "skip forward 10 seconds", pc.Tools) == null, "batch1: youtube.skip broken keys");
        }

        // ── youtube.speed
        {
            string stage = "closed"; string rate = "Normal";
            var pc = new FakeBrowserPc
            {
                Snapshot = () => stage switch
                {
                    "closed" => "SNAPSHOT#1:\ne1 [button] Settings",
                    "menu" => $"SNAPSHOT#1:\ne2 [menu] Playback speed {rate}",
                    _ => "SNAPSHOT#1:\ne3 [menu] Normal\ne4 [menu] 1.25\ne5 [menu] 1.5\ne6 [menu] 2"
                }
            };
            pc.OnAct = rf =>
            {
                if (rf == "e1") stage = "menu";
                else if (rf == "e2") stage = "rates";
                else if (rf == "e5") { rate = "1.5"; stage = "menu"; }
                return "OK.";
            };
            Check(await Exec(r, "set video speed to 1.5", pc.Tools) == "YouTube playback speed is now 1.5x.", "batch1: youtube.speed verified");

            stage = "closed"; rate = "Normal";
            pc.OnAct = rf =>
            {
                if (rf == "e1") stage = "menu";
                else if (rf == "e2") stage = "rates";
                else if (rf == "e5") { rate = "Normal"; stage = "closed"; }
                return "OK.";
            };
            Check((await Exec(r, "set video speed to 1.5", pc.Tools))!.Contains("cannot confirm"), "batch1: youtube.speed no proof");

            pc = new FakeBrowserPc { Broken = "screen_snapshot" };
            Check(await Exec(r, "set video speed to 1.5", pc.Tools) == null, "batch1: youtube.speed broken snapshot");
        }

        // ── browser.open_site
        {
            var pc = new FakeBrowserPc { Windows = ["New Tab - Google Chrome"] };
            pc.OnOpen = u => { if (u == "https://github.com") pc.Windows = ["GitHub - Google Chrome"]; return "OK."; };
            Check(await Exec(r, "open github.com", pc.Tools) == "github.com is open.", "batch1: browser.open_site verified");

            pc = new FakeBrowserPc { Windows = ["New Tab - Google Chrome"] };
            Check((await Exec(r, "open github.com", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.open_site no proof");

            pc = new FakeBrowserPc { Broken = "open_item", Windows = ["New Tab - Google Chrome"] };
            Check(await Exec(r, "open github.com", pc.Tools) == null, "batch1: browser.open_site broken open_item");

            // Ensure browser suffix "Google Chrome" is NOT mistaken for Google homepage!
            pc = new FakeBrowserPc { Windows = ["GitHub - Google Chrome"] };
            pc.OnOpen = u => { pc.Calls.Add("OPENED:" + u); return "OK."; };
            await Exec(r, "open google", pc.Tools);
            Check(pc.Calls.Any(c => c.Contains("OPENED:https://www.google.com")), "batch1: browser.open_site google ignores Chrome suffix");

            pc = new FakeBrowserPc { Windows = ["New Tab - Google Chrome"] };
            Check(BrowserSkills.ResolveSite("localhost") == null && BrowserSkills.ResolveSite("127.0.0.1") == null && BrowserSkills.ResolveSite("192.168.1.1") == null, "batch1: browser.open_site rejects local hosts");
        }

        // ── browser.google (typed, never ?q= URL)
        {
            string typed = "";
            var pc = new FakeBrowserPc { Windows = ["Google - Google Chrome"] };
            pc.OnType = t => { typed = t; return "OK."; };
            pc.OnKeys = k => { if (k == "enter") pc.Windows = [typed + " - Google Search - Google Chrome"]; return "OK."; };
            Check(await Exec(r, "open google and search cats", pc.Tools) == "Searched Google for “cats”.", "batch1: browser.google verified");
            Check(!pc.Calls.Any(c => c.Contains("?q=")) && !pc.Calls.Any(c => c.StartsWith("open_item")), "batch1: browser.google typed, reuses Google window");

            pc = new FakeBrowserPc { Windows = ["Google - Google Chrome"] };
            Check((await Exec(r, "open google and search cats", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.google no proof");

            pc = new FakeBrowserPc { Broken = "open_item", Windows = ["GitHub - Google Chrome"] };
            Check(await Exec(r, "open google and search cats", pc.Tools) == null, "batch1: browser.google broken open_item");
        }

        // ── browser.new_tab / close_tab / reopen_tab / next_tab
        {
            int tabs = 2;
            var pc = new FakeBrowserPc
            {
                Windows = ["Docs - Google Chrome"],
                Snapshot = () => string.Join("\n", ["SNAPSHOT#1:", .. Enumerable.Range(1, tabs).Select(i => $"e{i} [tab] Tab {i}")])
            };
            pc.OnKeys = k =>
            {
                if (k == "ctrl+t") { tabs++; pc.Windows = ["New Tab - Google Chrome"]; }
                else if (k == "ctrl+w") { tabs--; pc.Windows = ["Tab 1 - Google Chrome"]; }
                else if (k == "ctrl+shift+t") { tabs++; pc.Windows = ["Restored - Google Chrome"]; }
                else if (k == "ctrl+tab") { pc.Windows = ["Tab 2 - Google Chrome"]; }
                return "OK.";
            };
            Check(await Exec(r, "new tab", pc.Tools) == "Opened a new tab.", "batch1: browser.new_tab verified");
            Check(await Exec(r, "close this tab", pc.Tools) == "Tab closed.", "batch1: browser.close_tab verified");
            Check(await Exec(r, "reopen closed tab", pc.Tools) == "Reopened tab “Restored”.", "batch1: browser.reopen_tab verified");
            Check(await Exec(r, "next tab", pc.Tools) == "Switched to “Tab 2”.", "batch1: browser.next_tab verified");

            pc = new FakeBrowserPc { Windows = ["Docs - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne1 [tab] Docs\ne2 [tab] Mail" };
            Check((await Exec(r, "new tab", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.new_tab no proof");
            Check((await Exec(r, "close this tab", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.close_tab no proof");
            Check((await Exec(r, "reopen closed tab", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.reopen_tab no proof");
            Check((await Exec(r, "next tab", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.next_tab no proof");

            pc = new FakeBrowserPc { Windows = [] };
            Check(await Exec(r, "new tab", pc.Tools) == null && await Exec(r, "close this tab", pc.Tools) == null, "batch1: tab skills no browser = agent takes over");

            pc = new FakeBrowserPc { Broken = "press_keys", Windows = ["Docs - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne1 [tab] Docs\ne2 [tab] Mail" };
            Check(await Exec(r, "new tab", pc.Tools) == null, "batch1: browser.new_tab broken keys");
            Check(await Exec(r, "close this tab", pc.Tools) == null, "batch1: browser.close_tab broken keys");
            Check(await Exec(r, "reopen closed tab", pc.Tools) == null, "batch1: browser.reopen_tab broken keys");
            Check(await Exec(r, "next tab", pc.Tools) == null, "batch1: browser.next_tab broken keys");
        }

        // ── browser.back / forward / reload
        {
            var pc = new FakeBrowserPc
            {
                Windows = ["Page B - Google Chrome"],
                Snapshot = () => "SNAPSHOT#1:\ne1 [button] Back\ne2 [button] Forward\ne3 [button] Reload"
            };
            pc.OnAct = rf =>
            {
                if (rf == "e1") pc.Windows = ["Page A - Google Chrome"];
                if (rf == "e2") pc.Windows = ["Page C - Google Chrome"];
                return rf == "e3" ? "OK. Clicked e3. New: e3 [button] Stop." : $"OK. Clicked {rf}.";
            };
            Check(await Exec(r, "go back", pc.Tools) == "Went back to “Page A”.", "batch1: browser.back verified");
            Check(await Exec(r, "go forward", pc.Tools) == "Went forward to “Page C”.", "batch1: browser.forward verified");
            Check(await Exec(r, "reload the page", pc.Tools) == "Page reloaded.", "batch1: browser.reload verified");

            pc = new FakeBrowserPc { Windows = ["Page B - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne1 [button] Back\ne2 [button] Forward\ne3 [button] Reload" };
            Check((await Exec(r, "go back", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.back no proof");
            Check((await Exec(r, "go forward", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.forward no proof");
            Check((await Exec(r, "reload the page", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.reload no proof");

            pc = new FakeBrowserPc { Broken = "act", Windows = ["Page B - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne1 [button] Back\ne2 [button] Forward\ne3 [button] Reload" };
            Check(await Exec(r, "go back", pc.Tools) == null, "batch1: browser.back broken act");
            Check(await Exec(r, "go forward", pc.Tools) == null, "batch1: browser.forward broken act");
            Check(await Exec(r, "reload the page", pc.Tools) == null, "batch1: browser.reload broken act");
        }

        // ── browser.zoom
        {
            int pct = 100; bool menuOpen = false;
            var pc = new FakeBrowserPc
            {
                Windows = ["Docs - Google Chrome"],
                Snapshot = () => menuOpen
                    ? $"SNAPSHOT#1:\ne1 [text] Zoom\ne2 [button] Zoom out\ne3 [text] {pct}%\ne4 [button] Zoom in"
                    : $"SNAPSHOT#1:\ne9 [button] Customize and control Google Chrome" + (pct != 100 ? $"\ne10 [button] Zoom: {pct}%" : "")
            };
            pc.OnAct = rf =>
            {
                if (rf is "e9" or "e10") menuOpen = true;
                if (rf == "e4") pct += 25;
                if (rf == "e2") pct -= 25;
                return "OK.";
            };
            pc.OnKeys = k => { if (k == "esc") menuOpen = false; if (k == "ctrl+0") pct = 100; return "OK."; };
            Check(await Exec(r, "zoom in", pc.Tools) == "Zoom is now 125%.", "batch1: browser.zoom in verified");
            Check(await Exec(r, "zoom out", pc.Tools) == "Zoom is now 100%.", "batch1: browser.zoom out verified");
            pct = 125;
            Check(await Exec(r, "reset zoom", pc.Tools) == "Zoom reset to 100%.", "batch1: browser.zoom reset verified");

            pct = 100; menuOpen = false;
            pc.OnAct = rf => { if (rf == "e9") menuOpen = true; return "OK."; };
            Check((await Exec(r, "zoom in", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.zoom in no proof");

            pc = new FakeBrowserPc { Broken = "press_keys", Windows = ["Docs - Google Chrome"], Snapshot = () => "SNAPSHOT#1:\ne10 [button] Zoom: 125%" };
            Check(await Exec(r, "reset zoom", pc.Tools) == null, "batch1: browser.zoom reset broken keys");
        }

        // ── browser.find_on_page
        {
            bool open = false; string found = "";
            var pc = new FakeBrowserPc
            {
                Windows = ["Docs - Google Chrome"],
                Snapshot = () => open
                    ? $"SNAPSHOT#1:\ne2 [edit] Find =\"{found}\"\ne3 [text] {(found.Length > 0 ? "1 of 3" : "")}"
                    : "SNAPSHOT#1:\ne1 [edit] Address and search bar"
            };
            pc.OnKeys = k => { if (k == "ctrl+f") open = true; return "OK."; };
            pc.OnAct = rf => { if (rf == "e2") found = "pricing"; return "OK."; };
            Check(await Exec(r, "find pricing on this page", pc.Tools) == "Found “pricing” on the page (1/3).", "batch1: browser.find_on_page verified");

            open = false; found = "";
            pc.OnKeys = _ => "OK.";
            Check((await Exec(r, "find pricing on this page", pc.Tools))!.Contains("could not find the search box"), "batch1: browser.find_on_page no box = unverified");

            open = true; found = "";
            pc.OnAct = _ => "OK.";
            Check((await Exec(r, "find pricing on this page", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.find_on_page no proof");

            pc = new FakeBrowserPc { Broken = "press_keys", Windows = ["Docs - Google Chrome"] };
            Check(await Exec(r, "find pricing on this page", pc.Tools) == null, "batch1: browser.find_on_page broken keys");
        }

        // ── browser.download_page
        {
            var pc = new FakeBrowserPc { Windows = ["Article - Google Chrome"] };
            pc.OnKeys = k => { if (k == "ctrl+s") pc.Windows = ["Save As", "Article - Google Chrome"]; return "OK."; };
            Check(await Exec(r, "save this page", pc.Tools) == "Opened the Save dialog for this page.", "batch1: browser.download_page verified");

            pc = new FakeBrowserPc { Windows = ["Article - Google Chrome"] };
            Check((await Exec(r, "save this page", pc.Tools))!.Contains("cannot confirm"), "batch1: browser.download_page no proof");

            pc = new FakeBrowserPc { Broken = "press_keys", Windows = ["Article - Google Chrome"] };
            Check(await Exec(r, "save this page", pc.Tools) == null, "batch1: browser.download_page broken keys");
        }
    }
}
