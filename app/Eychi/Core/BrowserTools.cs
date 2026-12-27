using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// Controls web pages in Eychi's own Chrome/Edge window through DevTools: real page elements, no screenshots, no coordinates from the AI.
/// The work is done by <see cref="BrowserSession"/> (ideas from browser-use, see docs/THIRD-PARTY.md); this file only describes the tools to the AI
/// and keeps the approval rules in one place.
///
/// How the AI uses it: web_page_open shows the page as a list of numbered controls. Every action (click, type, key, upload) answers what happened
/// and, if the page changed, shows the new list at once, so a task is "open, type, click, click" and not "... read, ... read".
/// </summary>
public static class BrowserTools
{
    private static BrowserSession? _session;
    /// <summary>The one browser session of the app. Tests replace it with a session on a fake browser.</summary>
    public static BrowserSession Session { get => _session ??= new BrowserSession(_host = new ChromeHost()); set => _session = value; }
    private static ChromeHost? _host;

    /// <summary>Called when Eychi quits, so its browser does not stay running.</summary>
    public static void Shutdown()
    {
        if (_session is { } s) try { Task.Run(s.CloseAsync).Wait(3000); } catch (AggregateException) { }
        _host?.CloseLaunched();
    }

    /// <summary>Eychi's own browser control port and link-local (cloud metadata) addresses. School network addresses stay allowed.</summary>
    public static bool IsForbiddenPage(Uri u)
    {
        var host = u.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            if (b.Length == 4 && b[0] == 169 && b[1] == 254 || ip.IsIPv6LinkLocal) return true;
            return u.Port == ChromeHost.Port && (System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any));
        }
        return u.Port == ChromeHost.Port && (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal));
    }

    private static Task Grant(ToolContext c) => c.AskOnce("web", new ApprovalRequest("Eychi brauzerni boshqarmoqchi", "Sahifalarni ochadi, o‘qiydi va bosadi."));

    private static long Id(JsonElement a)
    {
        long id = a.Int("id", 0, 0, int.MaxValue);
        if (id <= 0) throw new ToolException("Missing 'id': give the number from the page list, for example 1400 for [1400].");
        return id;
    }

    private static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";

    public static void Register(ToolRegistry r)
    {
        // Page text is written by strangers: everything that carries it back is wrapped as untrusted data.
        void Add(string name, string desc, string schema, string label, Func<JsonElement, ToolContext, CancellationToken, Task<string>> run, bool pageText = true) =>
            r.Add(new ToolDef(name, desc, Arg.Schema(schema), a => label, async (a, c) =>
            {
                await Grant(c);
                var text = await Session.Run(c, ct => run(a, c, ct));
                return pageText ? FileTools.Untrusted("web page", text) : text;
            }));

        const string IdOnly = """{"type":"object","properties":{"id":{"type":"integer","description":"the number in [ ] from the page list"}},"required":["id"]}""";

        Add("web_page_open",
            "Open a web address in Eychi's browser and show the page: a list of its controls (links, buttons, fields), each with a number [id], plus headings and text. " +
            "For a Google search use https://www.google.com/search?q=..., for videos https://www.youtube.com/results?search_query=...",
            """{"type":"object","properties":{"url":{"type":"string"},"max_chars":{"type":"integer","description":"size of the page list, default 3000, up to 8000"}},"required":["url"]}""",
            "Sahifa ochilmoqda", async (a, c, ct) =>
            {
                var u = a.Str("url", true, 2000).Trim();
                if (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) throw new ToolException("Only http and https addresses.");
                if (!Uri.TryCreate(u, UriKind.Absolute, out var page)) throw new ToolException("That is not a valid web address.");
                if (IsForbiddenPage(page)) throw new ToolException("Eychi does not open that address.");
                c.Log?.Write("browser", "open " + Host(u));
                return await Session.Open(u, a.Int("max_chars", BrowserSession.DefaultMax, 500, BrowserSession.LargestMax), ct);
            });

        Add("web_page_read",
            "Look at the open page again: its controls with numbers [id], headings and text. New items since your last look are marked with *. " +
            "You rarely need this: open / click / type / key already show the new page when it changed. Use max_chars (up to 8000) for a long page, or web_page_text to read an article or a table.",
            """{"type":"object","properties":{"max_chars":{"type":"integer","description":"default 3000, up to 8000"}}}""",
            "Sahifa o‘qilmoqda", (a, c, ct) => Session.Read(a.Int("max_chars", BrowserSession.DefaultMax, 500, BrowserSession.LargestMax), ct));

        Add("web_page_tabs", "List the browser tabs, or switch to one by its number.",
            """{"type":"object","properties":{"index":{"type":"integer","description":"0 or empty = list"}}}""",
            "Tablar", (a, c, ct) => Session.Tabs(a.Int("index", 0, 0, 100), ct));

        Add("web_page_site_tools",
            "Tools the current website itself provides (WebMCP). No name = list them; name + args (a JSON string) = run one. Prefer them to clicking when they fit, then read the page to verify.",
            """{"type":"object","properties":{"name":{"type":"string"},"args":{"type":"string"}}}""",
            "Sayt vositalari", async (a, c, ct) =>
            {
                var name = a.Str("name", false, 200); var args = a.Str("args", false, 20000);
                if (args.Length == 0) args = "{}";
                // the website decides what its tool really does, so every run is confirmed
                if (name.Length > 0) await c.Ask(new ApprovalRequest("Run a website tool", name, args, Danger: true));
                return await Session.SiteTools(name, args, ct);
            });

        Add("web_page_wait", "Wait until the page shows this text. Use it to confirm that a web action worked.",
            """{"type":"object","properties":{"text":{"type":"string"},"seconds":{"type":"integer"}},"required":["text"]}""",
            "Tekshirilmoqda", (a, c, ct) => Session.WaitText(a.Str("text", true, 300), a.Int("seconds", 10, 1, 30), ct), pageText: false);

        r.Add(new ToolDef("web_site_profile",
            "Notes on how a website works (where things are, what needs sign-in). Read it before working on a site; save short notes after learning something.",
            Arg.Schema("""{"type":"object","properties":{"host":{"type":"string"},"notes":{"type":"string","description":"empty = read"}},"required":["host"]}"""),
            a => "Sayt profili", async (a, c) =>
            {
                var path = Path.Combine(Paths.DataFolder, "site-profiles.json");
                Dictionary<string, string> all = [];
                if (File.Exists(path)) try { all = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []; } catch (System.Text.Json.JsonException e) { Diagnostics.Damaged(path, e); }
                var host = a.Str("host", true, 200).Trim().ToLowerInvariant(); var notes = a.Str("notes", false, 1500);
                if (notes.Length == 0) return all.TryGetValue(host, out var saved) ? FileTools.Untrusted("saved site notes", saved) : "OK. No notes for this site.";
                await c.Ask(new ApprovalRequest("Save website notes", host, notes, Danger: true));
                all[host] = notes;
                AppSettings.WriteAtomic(path, System.Text.Json.JsonSerializer.Serialize(all));
                return "OK. Saved.";
            }));

        Add("web_page_click",
            "Click the control with this number from the page list. It scrolls to it first and tells you if something covers it (a popup: close that first). " +
            "Answers what happened (navigated / page changed / no change) and shows the new page list when it changed. Never use an old number after the page changed.",
            IdOnly, "Bosilmoqda", async (a, c, ct) =>
            {
                long id = Id(a);
                c.Log?.Write("browser", $"click [{id}]");
                return await Session.Click(id, BrowserSession.DefaultMax, ct);
            });

        Add("web_page_type",
            "Put text into the field with this number (replaces what is there). Also works for a dropdown (give the option's text) and a date field (2026-12-31). " +
            "enter=true presses Enter afterwards, to search or submit. Never for passwords, card numbers or one-time codes.",
            """{"type":"object","properties":{"id":{"type":"integer"},"text":{"type":"string"},"enter":{"type":"boolean","description":"press Enter after typing"}},"required":["id","text"]}""",
            "Matn yozilmoqda", async (a, c, ct) =>
            {
                long id = Id(a);
                var text = a.Str("text", false, 20000);
                c.Log?.Write("browser", $"type [{id}] {text.Length} chars"); // what is typed is never logged
                return await Session.Type(id, text, a.Bool("enter"), BrowserSession.DefaultMax, ct);
            });

        Add("web_page_key",
            "Press a key on the page: Enter, Escape, Tab, ArrowDown, Backspace, ctrl+a, shift+Tab, a single letter... " +
            "ScrollDown / ScrollUp move through a long page (or to load more), Back / Forward / Reload use the browser history. Shows the new page list when it changed.",
            """{"type":"object","properties":{"keys":{"type":"string"}},"required":["keys"]}""",
            "Tugma bosilmoqda", (a, c, ct) => Session.Press(a.Str("keys", true, 40), BrowserSession.DefaultMax, ct));

        Add("web_page_text",
            "Read the page as plain text, a part at a time (tables come out as rows with tabs). For articles, long lists, grade tables. " +
            "The answer says how to get the next part.",
            """{"type":"object","properties":{"offset":{"type":"integer","description":"start character, default 0"},"max_chars":{"type":"integer","description":"default 8000, up to 30000"}}}""",
            "Sahifa matni o‘qilmoqda", (a, c, ct) => Session.PageText(a.Int("offset", 0, 0, int.MaxValue), a.Int("max_chars", 8000, 1000, 30000), ct));

        Add("web_page_upload",
            "Attach a file from the user's computer to the file field with this number (listed as `file`, sometimes (hidden)). The user is asked first. Then click the site's own Send/Save button if the task needs it.",
            """{"type":"object","properties":{"id":{"type":"integer"},"path":{"type":"string","description":"full path or a name in Documents/Desktop/Downloads"}},"required":["id","path"]}""",
            "Fayl yuklanmoqda", async (a, c, ct) =>
            {
                long id = Id(a);
                c.Log?.Write("browser", $"upload [{id}] {Path.GetFileName(a.Str("path", true, 500))}");
                return await Session.Upload(id, a.Str("path", true, 500), BrowserSession.DefaultMax, ct);
            });

        Add("web_page_guide",
            "Teach mode: outline the control with this number in red and wait until the user clicks it themselves. One call per step.",
            IdOnly, "Ko‘rsatilmoqda", async (a, c, ct) =>
            {
                var done = await Session.Guide(Id(a), ct);
                c.Pointed = true;
                await Task.Delay(1500, ct);
                return done;
            }, pageText: false);
    }
}
