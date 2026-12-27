using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>One open tab of the browser.</summary>
public sealed record PageTarget(string Id, string Url, string Title, string WsUrl);

/// <summary>Where the browser lives: lists its tabs and opens a DevTools connection to one. The real one starts Chrome/Edge; tests use a fake.</summary>
public interface IBrowserHost
{
    Task<IReadOnlyList<PageTarget>> Pages(CancellationToken ct);
    Task<ICdp> Open(PageTarget page, CancellationToken ct);
}

/// <summary>
/// Everything the web_page_* tools do, on real page elements: no screenshots, no coordinates from the AI.
///
/// The ideas come from browser-use (MIT, see docs/THIRD-PARTY.md):
///  - the page is listed from Chrome's accessibility tree, each control with Chrome's own node id, so an old number can never hit a different button;
///  - before a click the target is scrolled into view and checked (detached / disabled / hidden / covered by a popup) with a precise reason;
///  - typing knows native selects, date fields, autocompletes (the last character goes in as a key press) and says what the field really shows;
///  - after an action the tool waits for the page to be quiet (DOM, network), never a fixed sleep, and says "navigated" / "page changed" / "no change".
/// Eychi's own rules stay: approval before risky buttons and forms, never type passwords, page text is untrusted data.
/// </summary>
public sealed class BrowserSession(IBrowserHost host)
{
    public static readonly Regex Risky = new(@"\b(send|submit|pay|buy|order|delete|remove|confirm|publish|post|share|purchase|checkout)\b|yubor|jo.?nat|to.?lash|o.?chir|tasdiq|ulash|sotib|купить|подел|отправ|оплат|удал", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Button names that act on the outside world and cannot be taken back: asked even in "full" mode.</summary>
    public static readonly Regex Consequential = new(@"\b(send|pay|buy|order|purchase|checkout|publish|post|share|delete)\b|yubor|jo.?nat|to.?lash|sotib|ulash|o.?chir|отправ|оплат|купить|подел|удал", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public const int DefaultMax = 3000, LargestMax = 8000;
    private const int MaxFrames = 6;

    private readonly IBrowserHost _host = host;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _net = new();
    private readonly Dictionary<string, double> _inflight = new();
    private readonly List<string> _dialogs = new();
    private readonly List<string> _downloads = new();
    private readonly Dictionary<string, string> _downloadNames = new();
    private ICdp? _cdp;
    private string? _targetId;
    private double _lastNet;
    private bool _overlayOn;
    private string? _navError;
    private Dictionary<long, (string Role, string Name)> _last = new();
    private string? _lastDoc;

    /// <summary>The task that is running a browser tool right now (so a page dialog can ask the person). Null between tools.</summary>
    public ToolContext? Ctx { get; private set; }

    private static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    // ---------------------------------------------------------------- running a tool

    /// <summary>Runs one browser tool: one at a time, with the task's context available for approvals.</summary>
    public async Task<string> Run(ToolContext c, Func<CancellationToken, Task<string>> body)
    {
        await _gate.WaitAsync(c.Ct);
        Ctx = c;
        try { return await body(c.Ct); }
        catch (CdpException e) when (e.Message.StartsWith("Target closed", StringComparison.Ordinal))
        {
            DropConnection();
            throw new ToolException("The browser page was closed. Call web_page_open (or web_page_read) to continue.");
        }
        finally { Ctx = null; _gate.Release(); }
    }

    // ---------------------------------------------------------------- connection

    private void DropConnection() { try { _cdp?.Dispose(); } catch { } _cdp = null; }

    /// <summary>Closes the CDP browser gracefully via Browser.close when supported, then drops the socket.</summary>
    public async Task CloseAsync()
    {
        try { if (_cdp is { Connected: true } live) await live.Call("Browser.close", timeoutMs: 2500); } catch { }
        DropConnection();
    }

    private async Task<ICdp> Cdp(CancellationToken ct)
    {
        if (_cdp is { Connected: true } live) return live;
        var pages = await _host.Pages(ct);
        var page = pages.FirstOrDefault(p => p.Id == _targetId) ?? pages.FirstOrDefault() ?? throw new ToolException("The browser has no open page.");
        await Attach(page, ct);
        return _cdp!;
    }

    private async Task Attach(PageTarget page, CancellationToken ct)
    {
        DropConnection();
        var c = await _host.Open(page, ct);
        c.Event += OnEvent;
        _cdp = c; _targetId = page.Id; _last = new(); _overlayOn = false;
        lock (_net) { _inflight.Clear(); _lastNet = 0; }
        await c.Call("Page.enable", ct: ct);
        await c.Call("Network.enable", ct: ct);
        await c.Call("DOM.enable", ct: ct);
        // Enable download lifecycle events cleanly when supported (fake/older CDP hosts may ignore).
        try { await c.Call("Browser.setDownloadBehavior", new { behavior = "allow", downloadPath = Paths.Downloads, eventsEnabled = true }, ct, 2000); } catch (ToolException) { }
    }

    private async Task<HashSet<string>> TabIds(CancellationToken ct)
    {
        try { return (await _host.Pages(ct)).Select(p => p.Id).ToHashSet(); }
        catch (ToolException) { return new(); }
    }

    /// <summary>A click can open a page in a new tab, or close the tab it is on. Follow it, so the next look is at the right page.</summary>
    private async Task<string?> FollowTabs(HashSet<string> known, CancellationToken ct)
    {
        IReadOnlyList<PageTarget> pages;
        try { pages = await _host.Pages(ct); } catch (ToolException) { return null; }
        var fresh = pages.FirstOrDefault(p => !known.Contains(p.Id) && p.Id != _targetId);
        if (fresh != null && known.Count > 0)
        {
            await Attach(fresh, ct);
            await WaitLoaded(null, ct, 12000);
            return "opened in a new tab";
        }
        if (_targetId != null && pages.Count > 0 && pages.All(p => p.Id != _targetId))
        {
            await Attach(pages[0], ct);
            return "that tab closed, now on the other tab";
        }
        return null;
    }

    // ---------------------------------------------------------------- browser events

    private void OnEvent(string method, JsonElement p)
    {
        switch (method)
        {
            case "Network.requestWillBeSent":
                {
                    var type = p.TryGetProperty("type", out var t) ? t.GetString() : null;
                    if (type is "EventSource" or "WebSocket" or "Ping" or "CSPViolationReport") return; // never "finish": they must not keep the page "busy"
                    if (p.TryGetProperty("requestId", out var id) && id.GetString() is { } rid)
                        lock (_net) { _inflight[rid] = _lastNet = Now(); }
                    break;
                }
            case "Network.loadingFinished":
            case "Network.loadingFailed":
                if (p.TryGetProperty("requestId", out var fid) && fid.GetString() is { } fr)
                    lock (_net) { _inflight.Remove(fr); _lastNet = Now(); }
                break;
            case "Page.frameNavigated":
                if (p.TryGetProperty("frame", out var fm) && !fm.TryGetProperty("parentId", out _)) lock (_net) _inflight.Clear(); // requests of the old document
                break;
            case "Page.loadEventFired":
                lock (_net) { _lastNet = Now(); }
                break;
            case "Page.javascriptDialogOpening":
                _ = HandleDialog(p.Clone());
                break;
            case "Browser.downloadWillBegin":
            case "Page.downloadWillBegin":
                {
                    var guid = p.TryGetProperty("guid", out var g) ? g.GetString() : null;
                    var file = p.TryGetProperty("suggestedFilename", out var fn) ? fn.GetString() : null;
                    if (!string.IsNullOrEmpty(guid)) lock (_downloads) _downloadNames[guid] = string.IsNullOrWhiteSpace(file) ? "file" : Path.GetFileName(file);
                    break;
                }
            case "Browser.downloadProgress":
            case "Page.downloadProgress":
                {
                    var state = p.TryGetProperty("state", out var st) ? st.GetString() : null;
                    if (state is not ("completed" or "canceled")) break;
                    var guid = p.TryGetProperty("guid", out var g) ? g.GetString() : null;
                    lock (_downloads)
                    {
                        var name = guid != null && _downloadNames.Remove(guid, out var n) ? n : "file";
                        _downloads.Add($"[download {state}] {AxSnapshot.Quote(AxSnapshot.Clip(name, 120))}" + (state == "completed" ? " (Downloads)" : ""));
                    }
                    break;
                }
        }
    }

    /// <summary>alert and "leave this page?" are accepted. confirm() ("Save changes?") goes through the person's approval rules like any other action.
    /// A prompt() wants free text: it is dismissed, and the AI is told. A dialog blocks the page, so something must answer it.</summary>
    private async Task HandleDialog(JsonElement p)
    {
        var type = p.TryGetProperty("type", out var t) ? t.GetString() ?? "alert" : "alert";
        var msg = p.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
        bool accept;
        try
        {
            if (type is "alert" or "beforeunload") accept = true;
            else if (type == "confirm" && Ctx is { } c)
            {
                await c.Ask(new ApprovalRequest("Sahifa tasdiq so‘ramoqda", Arg.Cut(msg, 200), null, Risky.IsMatch(msg) || RiskWords.Text(msg), Consequential.IsMatch(msg)));
                accept = true;
            }
            else accept = false;
        }
        catch (Exception) { accept = false; }
        lock (_dialogs) _dialogs.Add($"[dialog {type}] {AxSnapshot.Quote(AxSnapshot.Clip(msg, 300))} ({(accept ? "accepted" : "dismissed" + (type == "prompt" ? ": it wants free text, ask the user" : ""))})");
        try { if (_cdp != null) await _cdp.Call("Page.handleJavaScriptDialog", new { accept }, timeoutMs: 5000); }
        catch (ToolException e) { Diagnostics.Swallowed("browser dialog not answered, the page may stay blocked", e); }
    }

    private string FlushDialogs()
    {
        var parts = new List<string>();
        lock (_dialogs) { if (_dialogs.Count > 0) { parts.AddRange(_dialogs); _dialogs.Clear(); } }
        lock (_downloads) { if (_downloads.Count > 0) { parts.AddRange(_downloads); _downloads.Clear(); } }
        return parts.Count == 0 ? "" : " " + string.Join(" ", parts);
    }

    // ---------------------------------------------------------------- talking to the page

    private async Task<JsonElement> Eval(string expression, CancellationToken ct, int timeoutMs = 15000)
    {
        var c = await Cdp(ct);
        var r = await c.Call("Runtime.evaluate", new { expression, returnByValue = true, awaitPromise = true, userGesture = true }, ct, timeoutMs);
        if (r.TryGetProperty("exceptionDetails", out var ex)) throw new CdpException(ExceptionText(ex));
        return r.TryGetProperty("result", out var res) && res.TryGetProperty("value", out var v) ? v : default;
    }

    private static string ExceptionText(JsonElement ex)
    {
        var d = ex.TryGetProperty("exception", out var e) && e.TryGetProperty("description", out var ds) ? ds.GetString() : null;
        d ??= ex.TryGetProperty("text", out var t) ? t.GetString() : "script error";
        d = (d ?? "script error").Split("\n    at ")[0];
        return d.StartsWith("Error: ", StringComparison.Ordinal) ? d[7..] : d;
    }

    private async Task<JsonElement> OnNode(long id, string function, object? argument, CancellationToken ct, int timeoutMs = 15000)
    {
        var c = await Cdp(ct);
        JsonElement obj;
        try { obj = (await c.Call("DOM.resolveNode", new { backendNodeId = id }, ct)).GetProperty("object"); }
        catch (CdpException e) when (e.Code == -32000 || e.Message.Contains("No node", StringComparison.Ordinal) || e.Message.Contains("Could not find node", StringComparison.Ordinal))
        {
            throw new ToolException("Node unavailable: that element is gone from the page.");
        }
        if (!obj.TryGetProperty("objectId", out var oid) || oid.GetString() is not { } objectId) throw new ToolException("Node unavailable: that element is gone from the page.");
        try
        {
            var r = await c.Call("Runtime.callFunctionOn", new
            {
                objectId, functionDeclaration = function,
                arguments = new object[] { argument is null ? new { } : new { value = argument } },
                returnByValue = true, awaitPromise = true, userGesture = true
            }, ct, timeoutMs);
            if (r.TryGetProperty("exceptionDetails", out var ex)) throw new CdpException(ExceptionText(ex));
            return r.TryGetProperty("result", out var res) && res.TryGetProperty("value", out var v) ? v : default;
        }
        finally { _ = Release(c, objectId); }
    }

    private static async Task Release(ICdp c, string objectId) { try { await c.Call("Runtime.releaseObject", new { objectId }, timeoutMs: 3000); } catch (ToolException) { } }

    // ---------------------------------------------------------------- waiting: "quiet" instead of sleeping

    private sealed record Probe(string Ready, string Url, string Title, string Doc, int N, int I, double Idle, bool Files);

    private async Task<Probe> ProbePage(CancellationToken ct)
    {
        var v = await Eval(BrowserJs.Probe, ct, 5000);
        return new Probe(v.GetProperty("ready").GetString() ?? "", v.GetProperty("url").GetString() ?? "", v.GetProperty("title").GetString() ?? "",
            v.GetProperty("doc").GetString() ?? "", v.GetProperty("n").GetInt32(), v.GetProperty("i").GetInt32(), v.GetProperty("idle").GetDouble(), v.GetProperty("files").GetBoolean());
    }

    private async Task<Probe?> TryProbe(CancellationToken ct)
    {
        try { return await ProbePage(ct); } catch (ToolException) { return null; }
    }

    private bool NetBusy(int quietMs)
    {
        lock (_net)
        {
            var now = Now();
            if (_inflight.Values.Any(t => now - t < 1500)) return true; // older than 1.5 s = long poll / analytics, ignore
            return _lastNet > 0 && now - _lastNet < quietMs;
        }
    }

    private int PendingRequests() { lock (_net) { var now = Now(); return _inflight.Values.Count(t => now - t < 1500); } }

    /// <summary>Waits until the document is parsed, no fresh network request is running and the DOM was quiet for <paramref name="quietMs"/>. Bounded by <paramref name="capMs"/>.</summary>
    private async Task<Probe?> Settle(CancellationToken ct, int capMs = 800, int quietMs = 80)
    {
        double start = Now(), limit = capMs;
        Probe? last = null;
        while (Now() - start < limit)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var p = await ProbePage(ct);
                if (p.Ready == "loading") limit = Math.Max(capMs, 3000); // navigations need longer than in-page updates
                // "quiet" must be observed after we started waiting, not before the action
                var idle = Math.Min(p.Idle, Now() - start);
                last = p with { Idle = idle };
                if (p.Ready != "loading" && idle >= quietMs && !NetBusy(quietMs)) return last;
            }
            catch (CdpException e) when (e.ContextLost) { last = null; } // navigation in progress: wait for the new document
            catch (ToolException) { return last; }                       // anything else ends the wait, never the action
            await Task.Delay(25, ct);
        }
        return last;
    }

    /// <summary>After Page.navigate: waits for the NEW document (not the old one still on screen) and for it to stop loading.</summary>
    private async Task WaitLoaded(string? oldDoc, CancellationToken ct, int capMs)
    {
        double start = Now();
        while (Now() - start < capMs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var p = await ProbePage(ct);
                bool fresh = oldDoc == null || p.Doc != oldDoc || Now() - start > 3000; // a same-document navigation keeps its id
                if (fresh && p.Ready != "loading") return;
            }
            catch (ToolException) { }
            await Task.Delay(40, ct);
        }
    }

    // ---------------------------------------------------------------- reading the page

    private async Task<List<AxFrame>> CaptureFrames(CancellationToken ct)
    {
        var c = await Cdp(ct);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var main = await c.Call("Accessibility.getFullAXTree", ct: ct, timeoutMs: 20000);
                var frames = new List<AxFrame> { new("", main.GetProperty("nodes")) };
                var kids = new List<(string Url, string Id)>();
                void Collect(JsonElement tree)
                {
                    if (!tree.TryGetProperty("childFrames", out var cf) || cf.ValueKind != JsonValueKind.Array) return;
                    foreach (var child in cf.EnumerateArray())
                    {
                        var f = child.GetProperty("frame");
                        kids.Add((f.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "", f.GetProperty("id").GetString() ?? ""));
                        Collect(child);
                    }
                }
                Collect((await c.Call("Page.getFrameTree", ct: ct)).GetProperty("frameTree"));
                foreach (var (url, id) in kids.Take(MaxFrames))
                {
                    // other-process frames fail here and are skipped
                    try { frames.Add(new AxFrame(url, (await c.Call("Accessibility.getFullAXTree", new { frameId = id }, ct, 10000)).GetProperty("nodes"))); }
                    catch (ToolException) { }
                }
                return frames;
            }
            catch (CdpException e) when (e.ContextLost && attempt < 20) { await Task.Delay(50, ct); }
        }
    }

    private async Task<List<(long Id, string Name)>> HiddenFileInputs(CancellationToken ct)
    {
        var c = await Cdp(ct);
        var root = (await c.Call("DOM.getDocument", new { depth = 0 }, ct)).GetProperty("root").GetProperty("nodeId").GetInt32();
        var ids = (await c.Call("DOM.querySelectorAll", new { nodeId = root, selector = "input[type=file]" }, ct)).GetProperty("nodeIds");
        var list = new List<(long, string)>();
        foreach (var nid in ids.EnumerateArray())
        {
            var node = (await c.Call("DOM.describeNode", new { nodeId = nid.GetInt32() }, ct)).GetProperty("node");
            string At(string k)
            {
                if (!node.TryGetProperty("attributes", out var a)) return "";
                var arr = a.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
                for (int i = 0; i + 1 < arr.Length; i += 2) if (arr[i] == k) return arr[i + 1];
                return "";
            }
            var name = new[] { At("aria-label"), At("name"), At("id") }.FirstOrDefault(s => s.Length > 0) ?? "";
            list.Add((node.GetProperty("backendNodeId").GetInt64(), name));
        }
        return list;
    }

    private static async Task<T?> Try<T>(Func<Task<T>> f)
    {
        try { return await f(); } catch (ToolException) { return default; }
    }

    /// <summary>The page as numbered controls + headings + visible text. The numbers are remembered: they are what click / type accept.</summary>
    private async Task<string> Capture(int max, CancellationToken ct)
    {
        max = Math.Clamp(max, 500, LargestMax);
        var probe = await Settle(ct, 3000);
        var framesT = CaptureFrames(ct);
        var visibleT = Try(async () => (await Eval(BrowserJs.VisibleText, ct)).GetString());
        var filesT = probe?.Files == false ? Task.FromResult<List<(long, string)>?>(new()) : Try(() => HiddenFileInputs(ct));
        var frames = await framesT;
        var visible = await visibleT;
        var files = await filesT ?? new();

        // "*" = new since the last look. Only meaningful on the same document: after a navigation everything is new, so nothing is starred.
        bool sameDoc = probe != null && probe.Doc == _lastDoc && _last.Count > 0;
        var snap = AxSnapshot.Build(frames, visible, sameDoc ? _last : null, files);
        _last = snap.Ids;
        _lastDoc = probe?.Doc;

        var info = probe;
        if (info == null)
        {
            var v = await Eval("({url: location.href, title: document.title})", ct);
            info = new Probe("", v.GetProperty("url").GetString() ?? "", v.GetProperty("title").GetString() ?? "", "", 0, 0, 0, false);
        }
        var signIn = await Try(async () => (await Eval("!!document.querySelector('input[type=password],input[autocomplete=one-time-code],input[autocomplete=current-password],input[autocomplete=new-password],input[name*=\"otp\" i],input[name*=\"2fa\" i]')", ct, 2000)).ValueKind == JsonValueKind.True);
        var captcha = await Try(async () => (await Eval("!!document.querySelector('iframe[src*=\"recaptcha\" i],iframe[src*=\"hcaptcha\" i],iframe[src*=\"turnstile\" i],.g-recaptcha,.h-captcha,.cf-turnstile')", ct, 2000)).ValueKind == JsonValueKind.True);
        int pending = PendingRequests();
        var header = $"[page] {AxSnapshot.Norm(info.Title)} | {info.Url}" + (pending > 0 ? $" | still loading: {pending}" : "") + (signIn ? " | [sign-in detected: hand over to the user; never type passwords or one-time codes]" : "") + (captcha ? " | [CAPTCHA detected: stop and ask the user to complete it directly; never try to solve or bypass]" : "") + FlushDialogs();
        string body = snap.Lines.Count > 0
            ? AxSnapshot.Fit(snap.Lines, max)
            : info.Url.StartsWith("chrome-error:", StringComparison.Ordinal) ? $"(the page did not load: {_navError ?? "network error"})"
            : "(nothing to show yet: the page is blank or still loading. Call web_page_read again, or the content is in a popup or another frame)";
        return header + "\n" + body + "\n[/page]";
    }

    /// <summary>Lists the open tabs, or switches to tab number <paramref name="index"/> (1-based) and reads it.</summary>
    public async Task<string> Tabs(int index, CancellationToken ct)
    {
        await Cdp(ct);
        var pages = await _host.Pages(ct);
        if (index == 0) return string.Join("\n", pages.Select((p, i) => $"{i + 1}. {(p.Id == _targetId ? "(current) " : "")}{p.Title} - {p.Url}"));
        if (index > pages.Count) throw new ToolException($"There are only {pages.Count} tabs.");
        await Attach(pages[index - 1], ct);
        return await Capture(DefaultMax, ct);
    }

    /// <summary>WebMCP: tools the page itself offers. Empty name = list them.</summary>
    public async Task<string> SiteTools(string name, string args, CancellationToken ct)
    {
        string js = "(async()=>{const m=document.modelContext;if(!m?.getTools)return 'This page or browser offers no WebMCP tools.';const t=await m.getTools();";
        js += name.Length == 0
            ? "return JSON.stringify(t.map(x=>({name:x.name,description:x.description,inputSchema:x.inputSchema})));})()"
            : $"const x=t.find(y=>y.name==={JsonSerializer.Serialize(name)});if(!x)return 'No such site tool.';const r=await m.executeTool(x,{JsonSerializer.Serialize(args)});return r===null?'The tool started a page navigation: read the page to verify.':String(r);}})()";
        return Arg.Cut((await Eval(js, ct)).ToString(), 8000);
    }

    /// <summary>Verification: waits until the page shows the given text.</summary>
    public async Task<string> WaitText(string text, int seconds, CancellationToken ct)
    {
        for (var end = Environment.TickCount64 + seconds * 1000L; ; await Task.Delay(250, ct))
        {
            if ((await Eval($"!!document.body&&document.body.innerText.includes({JsonSerializer.Serialize(text)})", ct)).ValueKind == JsonValueKind.True) return "OK. The page shows it.";
            if (Environment.TickCount64 >= end) throw new ToolException("The page does not show that text: the action is not confirmed.");
        }
    }

    public Task<string> Read(int max, CancellationToken ct) => Capture(max, ct);

    /// <summary>The page's readable text (tables as rows with tabs), a part at a time.</summary>
    public async Task<string> PageText(int offset, int max, CancellationToken ct)
    {
        await Cdp(ct);
        await Settle(ct, 1500);
        var text = (await Eval(BrowserJs.PageText, ct)).GetString() ?? "";
        var info = await ProbePage(ct);
        offset = Math.Clamp(offset, 0, text.Length);
        int end = Math.Min(text.Length, offset + max);
        var sb = new StringBuilder($"[page text] {AxSnapshot.Norm(info.Title)} | {info.Url} | characters {offset}-{end} of {text.Length}\n");
        sb.Append(text, offset, end - offset);
        if (end < text.Length) sb.Append($"\n[more: call web_page_text with offset={end}]");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- opening a page

    public async Task<string> Open(string url, int max, CancellationToken ct)
    {
        var c = await Cdp(ct);
        var oldDoc = (await TryProbe(ct))?.Doc;
        var known = await TabIds(ct);
        var nav = await c.Call("Page.navigate", new { url }, ct, 30000);
        _navError = nav.TryGetProperty("errorText", out var et) ? et.GetString() : null;
        if (_navError != null && !_navError.Contains("ERR_ABORTED", StringComparison.Ordinal))
        {
            // Chrome shows its own error page; the AI should still be told in words (and the person sees the browser's page)
            await Task.Delay(300, ct);
            throw new ToolException($"The page did not open ({_navError}). Check the address, or tell the user the site is not reachable.");
        }
        await WaitLoaded(oldDoc, ct, 15000);
        await FollowTabs(known, ct);
        return "[ok] opened\n" + await Capture(max, ct);
    }

    // ---------------------------------------------------------------- acting

    private string Describe(long id) => id == 0 ? "" : _last.TryGetValue(id, out var k) ? $"[{id}] {k.Role}" + (k.Name.Length > 0 ? " " + AxSnapshot.Quote(AxSnapshot.Clip(k.Name, 60)) : "") : $"[{id}]";

    private enum Change { None, Input, Dom, Navigated }

    private static Change Classify(Probe? before, Probe? after)
    {
        if (before == null || after == null) return Change.Dom; // cannot tell: assume it changed, the AI gets a fresh look
        if (after.Doc != before.Doc || after.Url != before.Url) return Change.Navigated;
        if (after.N != before.N) return Change.Dom;
        return after.I != before.I ? Change.Input : Change.None;
    }

    private static string Friendly(string op, string who, ToolException e)
    {
        var m = e.Message;
        if (m.Contains("Node unavailable", StringComparison.Ordinal) || m.Contains("No node with given id", StringComparison.Ordinal))
            return $"{op} {who} failed: that element is gone (the page changed). Call web_page_read and use the new numbers.";
        return $"{op} {who} failed: {m}";
    }

    /// <summary>Runs one action, waits for the page to settle, and reports what happened. A changed page comes back with its new listing: no second call needed.</summary>
    private async Task<string> Act(string op, long id, string target, int max, CancellationToken ct, Func<Task<string>> body)
    {
        await Cdp(ct);
        var known = await TabIds(ct);
        var before = await TryProbe(ct);
        string who = id != 0 ? Describe(id) : target;
        string detail;
        try { detail = await body(); }
        catch (DeniedException) { throw; }
        catch (ToolException e) { throw new ToolException(Friendly(op, who, e)); }

        var after = await Settle(ct);
        var tab = await FollowTabs(known, ct);
        if (tab != null) after = await Settle(ct) ?? after;
        var change = tab != null ? Change.Navigated : Classify(before, after);
        if (change == Change.None)
        {
            // Many pages react a moment later (a timer, then a request). Saying "no change" too early makes the AI click again, so give late effects a short chance.
            for (double until = Now() + 600; Now() < until;)
            {
                await Task.Delay(50, ct);
                tab = await FollowTabs(known, ct);
                if (tab != null) { after = await Settle(ct) ?? after; change = Change.Navigated; break; }
                var p = await TryProbe(ct);
                if (p == null) break;
                if (Classify(before, p) != Change.None || PendingRequests() > 0)
                {
                    after = await Settle(ct, 3000) ?? p;
                    change = Classify(before, after);
                    break;
                }
            }
        }

        var sb = new StringBuilder($"[ok] {op} {who}{detail} -> ");
        sb.Append(change switch
        {
            Change.Navigated => (after != null ? $"navigated to {after.Url}" : "navigated") + (tab != null ? $" ({tab})" : ""),
            Change.Dom => "page changed",
            Change.Input => "input changed",
            _ => "no change [no-change]"
        });
        sb.Append(FlushDialogs());
        if (change is Change.Navigated or Change.Dom) sb.Append('\n').Append(await Capture(max, ct));
        else if (id != 0 && op == "click" && await StateLine(id, ct) is { } now) sb.Append("\nnow: ").Append(now);
        return sb.ToString();
    }

    private async Task<string?> StateLine(long id, CancellationToken ct)
    {
        try
        {
            var c = await Cdp(ct);
            var nodes = (await c.Call("Accessibility.getPartialAXTree", new { backendNodeId = id, fetchRelatives = false }, ct, 5000)).GetProperty("nodes");
            return AxSnapshot.Describe(nodes, id);
        }
        catch (ToolException) { return null; }
    }

    private async Task<(string Role, string Name)> Known(long id, CancellationToken ct)
    {
        if (_last.TryGetValue(id, out var k)) return k;
        try
        {
            var c = await Cdp(ct);
            var nodes = (await c.Call("Accessibility.getPartialAXTree", new { backendNodeId = id, fetchRelatives = false }, ct, 5000)).GetProperty("nodes");
            return AxSnapshot.RoleAndName(nodes, id) ?? ("", "");
        }
        catch (ToolException) { return ("", ""); }
    }

    private async Task Highlight(long id)
    {
        try
        {
            var c = _cdp; if (c == null) return;
            if (!_overlayOn) { await c.Call("Overlay.enable", timeoutMs: 2000); _overlayOn = true; }
            await c.Call("Overlay.highlightNode", new
            {
                highlightConfig = new { contentColor = new { r = 255, g = 140, b = 0, a = 0.22 }, borderColor = new { r = 255, g = 140, b = 0, a = 0.95 } },
                backendNodeId = id
            }, timeoutMs: 2000);
            _ = Task.Run(async () => { await Task.Delay(900); try { await c.Call("Overlay.hideHighlight", timeoutMs: 2000); } catch (ToolException) { } });
        }
        catch (ToolException) { /* the orange frame is a courtesy; never fail an action for it */ }
    }

    /// <summary>Scrolls the element into view and returns a point where a click really lands, or throws the exact reason it cannot.</summary>
    private async Task<(double X, double Y)> ClickPoint(long id, bool editable, CancellationToken ct)
    {
        var c = await Cdp(ct);
        try { await c.Call("DOM.scrollIntoViewIfNeeded", new { backendNodeId = id }, ct); } catch (ToolException) { }
        var p = await OnNode(id, BrowserJs.Point, editable, ct);
        if (!p.GetProperty("covered").GetBoolean()) return (p.GetProperty("x").GetDouble(), p.GetProperty("y").GetDouble());
        // a fixed header or footer over a target near the edge: centred, it is usually clear
        try
        {
            await OnNode(id, BrowserJs.Center, null, ct);
            p = await OnNode(id, BrowserJs.Point, editable, ct);
        }
        catch (ToolException) { }
        if (!p.GetProperty("covered").GetBoolean()) return (p.GetProperty("x").GetDouble(), p.GetProperty("y").GetDouble());

        double x = p.GetProperty("x").GetDouble(), y = p.GetProperty("y").GetDouble();
        string who = "another element";
        try
        {
            var hit = (await c.Call("DOM.getNodeForLocation", new { x = (int)Math.Floor(x + 0.5), y = (int)Math.Floor(y + 0.5) }, ct)).GetProperty("backendNodeId").GetInt64();
            var tree = (await c.Call("Accessibility.getPartialAXTree", new { backendNodeId = hit, fetchRelatives = true }, ct, 5000)).GetProperty("nodes");
            who = AxSnapshot.Blocker(tree, hit) ?? $"[{hit}]";
        }
        catch (ToolException) { }
        throw new ToolException($"Target covered by {who}; nothing was clicked. Deal with that first (close it, or pick another control).");
    }

    private async Task MouseClick(double x, double y, CancellationToken ct)
    {
        var c = await Cdp(ct);
        // The move first, so menus that open on hover do. A page that is slow to answer must not hold the click back.
        try { await c.Call("Input.dispatchMouseEvent", new { type = "mouseMoved", x, y }, ct, 800); } catch (CdpException) { }
        // A click that opens a dialog is not answered until the dialog is: the dialog handler may be waiting for the person, so wait long.
        await c.Call("Input.dispatchMouseEvent", new { type = "mousePressed", x, y, button = "left", clickCount = 1 }, ct, 120000);
        await c.Call("Input.dispatchMouseEvent", new { type = "mouseReleased", x, y, button = "left", clickCount = 1 }, ct, 120000);
    }

    public async Task<string> Click(long id, int max, CancellationToken ct)
    {
        await Cdp(ct);
        var (role, name) = await Known(id, ct);
        if ((Risky.IsMatch(name) || RiskWords.Element(role, name)) && Ctx is { } c)
            await c.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{Arg.Cut(name, 80)}»", null, true, Consequential.IsMatch(name)));
        return await Act("click", id, "", max, ct, async () =>
        {
            await Highlight(id);
            var (x, y) = await ClickPoint(id, false, ct);
            await MouseClick(x, y, ct);
            return "";
        });
    }

    public async Task<string> Type(long id, string text, bool enter, int max, CancellationToken ct)
    {
        await Cdp(ct);
        await Known(id, ct);
        return await Act("type", id, "", max, ct, async () =>
        {
            var c = await Cdp(ct);
            var kind = await OnNode(id, BrowserJs.Kind, null, ct);
            string tag = kind.GetProperty("tag").GetString() ?? "", type = kind.GetProperty("type").GetString() ?? "", ac = kind.GetProperty("ac").GetString() ?? "";
            // passwords, card numbers, one-time codes: never, whatever the AI or a web page says
            if (type == "password" || ac.Contains("password", StringComparison.Ordinal) || ac.StartsWith("cc-", StringComparison.Ordinal) || ac == "one-time-code")
                throw new ToolException("Eychi never types passwords, card numbers or one-time codes. Ask the user to type it themselves.");

            if (tag == "SELECT") return " = " + AxSnapshot.Quote((await OnNode(id, BrowserJs.Select, text, ct)).GetString() ?? "");
            if (tag == "INPUT" && type is "date" or "time" or "datetime-local" or "month" or "week")
            {
                await OnNode(id, BrowserJs.Date, text, ct);
                return " = " + AxSnapshot.Quote(text);
            }
            if (tag == "INPUT" && type == "file") throw new ToolException("This is a file field: use web_page_upload with this number.");

            if (enter && Ctx is { } cx && await EnterLabel(id, ct) is { Length: > 0 } label && (Risky.IsMatch(label) || RiskWords.Element(null, label)))
                await cx.Ask(new ApprovalRequest("Eychi formani yubormoqchi", $"«{Arg.Cut(label, 80)}»", null, true, Consequential.IsMatch(label)));

            await Highlight(id);
            try
            {
                var (x, y) = await ClickPoint(id, true, ct);
                await MouseClick(x, y, ct);
            }
            // some editors (Desmos, code editors) type into a box kept off screen: focus it without clicking
            catch (ToolException e) when (tag is "INPUT" or "TEXTAREA" && e.Message.Contains("outside viewport", StringComparison.Ordinal)) { }
            // comboboxes often move focus to their own overlay input on click: type there, not into the hidden original
            bool moved = false;
            try { moved = (await OnNode(id, BrowserJs.FocusMoved, null, ct)).GetBoolean(); } catch (ToolException) { }
            if (!moved) { try { await c.Call("DOM.focus", new { backendNodeId = id }, ct); } catch (ToolException) { } }

            // replace what is there: select all, then type over it
            await c.Call("Input.dispatchKeyEvent", new { type = "rawKeyDown", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2, commands = new[] { "selectAll" } }, ct);
            await c.Call("Input.dispatchKeyEvent", new { type = "keyUp", key = "a", code = "KeyA", windowsVirtualKeyCode = 65, modifiers = 2 }, ct);
            if (text.Length == 0) await SendKey(c, "Backspace", "Backspace", 8, null, 0, ct);
            else
            {
                // date pickers and autocompletes react to key events, which insertText never sends: the last character goes in as a key press
                int cut = char.IsLowSurrogate(text[^1]) && text.Length > 1 ? 2 : 1;
                var head = text[..^cut]; var last = text[^cut..];
                if (head.Length > 0) await c.Call("Input.insertText", new { text = head }, ct);
                await c.Call("Input.dispatchKeyEvent", new { type = "keyDown", key = last, text = last }, ct);
                await c.Call("Input.dispatchKeyEvent", new { type = "keyUp", key = last }, ct);
            }
            string? actual = null;
            try { actual = (moved ? await Eval(BrowserJs.ActiveValue, ct) : await OnNode(id, BrowserJs.Value, null, ct)).GetString(); } catch (ToolException) { }
            if (enter) await SendKey(c, "Enter", "Enter", 13, "\r", 0, ct);
            return $" = {AxSnapshot.Quote(AxSnapshot.Clip(text, 60))}"
                + (moved ? " (into the focused overlay input)" : "")
                + (actual != null && actual != text ? $" (field now shows {AxSnapshot.Quote(AxSnapshot.Clip(actual, 60))})" : "")
                + (enter ? " +Enter" : "");
        });
    }

    private async Task<string> EnterLabel(long id, CancellationToken ct)
    {
        try { return (await OnNode(id, BrowserJs.SubmitLabel, null, ct)).GetString() ?? ""; } catch (ToolException) { return ""; }
    }

    // ---- keys

    private static readonly Dictionary<string, (string Key, string Code, int Vk, string? Text)> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = ("Enter", "Enter", 13, "\r"), ["return"] = ("Enter", "Enter", 13, "\r"),
        ["escape"] = ("Escape", "Escape", 27, null), ["esc"] = ("Escape", "Escape", 27, null),
        ["tab"] = ("Tab", "Tab", 9, null), ["backspace"] = ("Backspace", "Backspace", 8, null),
        ["delete"] = ("Delete", "Delete", 46, null), ["del"] = ("Delete", "Delete", 46, null),
        ["space"] = (" ", "Space", 32, " "),
        ["arrowup"] = ("ArrowUp", "ArrowUp", 38, null), ["up"] = ("ArrowUp", "ArrowUp", 38, null),
        ["arrowdown"] = ("ArrowDown", "ArrowDown", 40, null), ["down"] = ("ArrowDown", "ArrowDown", 40, null),
        ["arrowleft"] = ("ArrowLeft", "ArrowLeft", 37, null), ["left"] = ("ArrowLeft", "ArrowLeft", 37, null),
        ["arrowright"] = ("ArrowRight", "ArrowRight", 39, null), ["right"] = ("ArrowRight", "ArrowRight", 39, null),
        ["pageup"] = ("PageUp", "PageUp", 33, null), ["pagedown"] = ("PageDown", "PageDown", 34, null),
        ["home"] = ("Home", "Home", 36, null), ["end"] = ("End", "End", 35, null),
    };

    private static async Task SendKey(ICdp c, string key, string code, int vk, string? text, int modifiers, CancellationToken ct)
    {
        await c.Call("Input.dispatchKeyEvent", new { type = "rawKeyDown", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers }, ct);
        if (text != null) await c.Call("Input.dispatchKeyEvent", new { type = "char", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers, text, unmodifiedText = text }, ct);
        await c.Call("Input.dispatchKeyEvent", new { type = "keyUp", key, code, windowsVirtualKeyCode = vk, nativeVirtualKeyCode = vk, modifiers }, ct);
    }

    /// <summary>Parses "ctrl+a", "Enter", "shift+Tab", "a". Returns false for names it does not know.</summary>
    internal static bool ParseKeys(string keys, out string key, out string code, out int vk, out string? text, out int modifiers)
    {
        key = code = ""; vk = 0; text = null; modifiers = 0;
        var parts = keys.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "alt": modifiers |= 1; break;
                case "ctrl" or "control": modifiers |= 2; break;
                case "meta" or "win" or "cmd": modifiers |= 4; break;
                case "shift": modifiers |= 8; break;
                default: return false;
            }
        }
        var last = parts[^1];
        if (Named.TryGetValue(last, out var n)) { (key, code, vk, text) = n; }
        else if (last.Length == 1 && char.IsLetter(last[0]) && last[0] < 128)
        {
            key = last; code = "Key" + char.ToUpperInvariant(last[0]); vk = char.ToUpperInvariant(last[0]); text = last;
        }
        else if (last.Length == 1 && char.IsDigit(last[0]))
        {
            key = last; code = "Digit" + last; vk = last[0]; text = last;
        }
        else if (last.Length is 2 or 3 && (last[0] is 'f' or 'F') && int.TryParse(last[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var fn) && fn is >= 1 and <= 12)
        {
            key = "F" + fn; code = key; vk = 111 + fn; text = null;
        }
        else if (last.Length == 1 && last[0] is > ' ' and < (char)127) { key = last; code = ""; vk = 0; text = last; } // = + - ( ) and other signs
        else return false;
        if ((modifiers & (1 | 2 | 4)) != 0) text = null; // shortcuts do not type text
        return true;
    }

    public async Task<string> Press(string keys, int max, CancellationToken ct)
    {
        var k = keys.Trim();
        var lower = k.ToLowerInvariant();
        await Cdp(ct);
        switch (lower)
        {
            case "scrolldown" or "scrollup":
                return await Act("scroll", 0, lower == "scrollup" ? "up" : "down", max, ct, async () =>
                {
                    var size = await Eval("[innerWidth, innerHeight]", ct);
                    double w = size[0].GetDouble(), h = size[1].GetDouble();
                    await (await Cdp(ct)).Call("Input.dispatchMouseEvent", new { type = "mouseWheel", x = w / 2, y = h / 2, deltaX = 0, deltaY = (lower == "scrollup" ? -1 : 1) * h * 0.8 }, ct);
                    await Task.Delay(250, ct); // smooth scrolling
                    return "";
                });
            case "back" or "forward" or "reload":
                return await Act(lower, 0, "page", max, ct, async () =>
                {
                    var c = await Cdp(ct);
                    if (lower == "reload") { await c.Call("Page.reload", ct: ct); return ""; }
                    var h = await c.Call("Page.getNavigationHistory", ct: ct);
                    int cur = h.GetProperty("currentIndex").GetInt32(), to = lower == "back" ? cur - 1 : cur + 1;
                    var entries = h.GetProperty("entries");
                    if (to < 0 || to >= entries.GetArrayLength()) throw new ToolException($"There is no page to go {lower} to.");
                    await c.Call("Page.navigateToHistoryEntry", new { entryId = entries[to].GetProperty("id").GetInt32() }, ct);
                    return "";
                });
        }
        if (!ParseKeys(k, out var key, out var code, out var vk, out var text, out var mods))
            throw new ToolException($"Unknown key '{keys}'. Use names like Enter, Escape, Tab, ArrowDown, PageDown, Backspace, ctrl+a, shift+Tab, or a single letter. For moving through a long page use ScrollDown / ScrollUp; also Back, Forward, Reload.");
        return await Act("key", 0, k, max, ct, async () =>
        {
            // Enter may press "Send" / "Submit" for the focused field: the same rule as clicking such a button
            if (key == "Enter" && mods == 0 && Ctx is { } cx && (await Eval(BrowserJs.EnterTarget, ct)).GetString() is { Length: > 0 } label && (Risky.IsMatch(label) || RiskWords.Element(null, label)))
                await cx.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{Arg.Cut(label, 80)}»", null, true, Consequential.IsMatch(label)));
            // Ctrl/Meta+Enter is "send" in web mail and many chats, and no button name shows it
            if (key == "Enter" && (mods & (2 | 4)) != 0 && Ctx is { } sender)
                await sender.Ask(new ApprovalRequest("Eychi xabarni yubormoqchi (Ctrl+Enter)", "Brauzerdagi ochiq sahifa", null, true, true));
            await SendKey(await Cdp(ct), key, code, vk, text, mods, ct);
            return "";
        });
    }

    // ---- files

    public async Task<string> Upload(long id, string path, int max, CancellationToken ct)
    {
        var full = Paths.Resolve(path);
        if (Paths.IsSecret(full)) throw new ToolException("Eychi is not allowed to touch this location (passwords, keys, browser data or system files).");
        if (!File.Exists(full)) throw new ToolException($"Not found: {full}. Use find_files to search by name.");
        var size = new FileInfo(full).Length;
        if (size > 100L * 1024 * 1024) throw new ToolException("This file is larger than 100 MB.");
        await Cdp(ct);
        var info = await TryProbe(ct);
        var site = Uri.TryCreate(info?.Url, UriKind.Absolute, out var u) ? u.Host : "the page";
        // A person's file leaves this computer: always asked (unless the person chose "Just do it" for everything)
        if (Ctx is { } c) await c.Ask(new ApprovalRequest("Eychi faylni saytga yuklamoqchi", $"{Path.GetFileName(full)} → {site}", null, true, true));
        return await Act("upload", id, "", max, ct, async () =>
        {
            var kind = await OnNode(id, BrowserJs.KindAny, null, ct); // styled uploaders hide the real input
            if (kind.GetProperty("tag").GetString() != "INPUT" || kind.GetProperty("type").GetString() != "file")
                throw new ToolException("That is not a file field. Look for the control listed as `file` in web_page_read.");
            await (await Cdp(ct)).Call("DOM.setFileInputFiles", new { backendNodeId = id, files = new[] { full } }, ct);
            try
            {
                var count = await OnNode(id, "function(){return this.files?this.files.length:0;}", null, ct, 3000);
                if (count.ValueKind == JsonValueKind.Number && count.GetInt32() == 0)
                    throw new ToolException($"The file field did not accept «{Path.GetFileName(full)}». Check the accepted file types or attach it manually.");
            }
            catch (ToolException e) when (!e.Message.Contains("did not accept", StringComparison.Ordinal)) { /* ignore if node navigated/replaced immediately */ }
            return $" {AxSnapshot.Quote(Path.GetFileName(full))}";
        });
    }

    // ---- teach mode

    public async Task<string> Guide(long id, CancellationToken ct)
    {
        await Cdp(ct);
        await Known(id, ct);
        string who = Describe(id);
        try
        {
            var done = (await OnNode(id, BrowserJs.Guide, null, ct, 65000)).GetString();
            return done == "clicked" ? "The user clicked it. Continue with the next step." : "The user did not click within 60 seconds. Ask if they need help.";
        }
        catch (ToolException e) { throw new ToolException(Friendly("guide", who, e)); }
    }
}
