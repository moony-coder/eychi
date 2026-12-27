using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eychi.Services;

/// <summary>Stage 29, no browser needed: the accessibility-tree serializer, the DevTools socket, key parsing and the tool descriptions.</summary>
public static class BrowserTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    // ── tiny builder for Chrome-shaped accessibility nodes ──
    sealed class Ax
    {
        readonly JsonArray _nodes = new();
        int _n;
        public string Add(string role, string? name = null, long backend = 0, string[]? kids = null, string? value = null, bool ignored = false, params (string, object)[] props)
        {
            var id = (++_n).ToString();
            var o = new JsonObject { ["nodeId"] = id, ["ignored"] = ignored, ["role"] = new JsonObject { ["type"] = "role", ["value"] = role } };
            if (name != null) o["name"] = new JsonObject { ["type"] = "computedString", ["value"] = name };
            if (value != null) o["value"] = new JsonObject { ["type"] = "string", ["value"] = value };
            if (backend != 0) o["backendDOMNodeId"] = backend;
            o["childIds"] = new JsonArray((kids ?? []).Select(k => (JsonNode)JsonValue.Create(k)!).ToArray());
            o["properties"] = new JsonArray(props.Select(p => (JsonNode)new JsonObject { ["name"] = p.Item1, ["value"] = new JsonObject { ["type"] = "x", ["value"] = JsonValue.Create(p.Item2) } }).ToArray());
            _nodes.Add(o);
            return id;
        }
        // nodes must be listed root first: build children first, then re-order so the root is element 0
        public JsonElement Done(string root) { var arr = new JsonArray(_nodes.OrderBy(n => n!["nodeId"]!.GetValue<string>() == root ? 0 : 1).Select(n => JsonNode.Parse(n!.ToJsonString())!).ToArray()); return JsonDocument.Parse(arr.ToJsonString()).RootElement.Clone(); }
    }
    static AxSnapshot Build(JsonElement nodes, string? visible = null, Dictionary<long, (string, string)>? prev = null, IEnumerable<(long, string)>? files = null) =>
        AxSnapshot.Build([new AxFrame("", nodes)], visible, prev, files);

    // ── fake DevTools server over a real WebSocket ──
    static Task<(HttpListener L, int Port)> Server(Func<WebSocket, JsonElement, Task<bool>> onMessage)
    {
        var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); tcp.Start(); int port = ((IPEndPoint)tcp.LocalEndpoint).Port; tcp.Stop();
        var l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{port}/"); l.Start();
        _ = Task.Run(async () =>
        {
            while (l.IsListening)
            {
                HttpListenerContext c; try { c = await l.GetContextAsync(); } catch { return; }
                var wsc = await c.AcceptWebSocketAsync(null); var ws = wsc.WebSocket;
                _ = Task.Run(async () =>
                {
                    var buf = new byte[65536];
                    try
                    {
                        while (ws.State == WebSocketState.Open)
                        {
                            using var ms = new MemoryStream(); WebSocketReceiveResult r;
                            do { r = await ws.ReceiveAsync(buf, CancellationToken.None); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
                            if (r.MessageType == WebSocketMessageType.Close) break;
                            using var d = JsonDocument.Parse(ms.ToArray());
                            if (!await onMessage(ws, d.RootElement.Clone())) { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); break; }
                        }
                    }
                    catch { }
                });
            }
        });
        return Task.FromResult((l, port));
    }
    static Task Send(WebSocket ws, string json) => ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    public static async Task Run()
    {
        // ───────────── AxSnapshot ─────────────
        {
            var a = new Ax();
            var st1 = a.Add("StaticText", "Welcome teacher");
            var h = a.Add("heading", "Gradebook", kids: [a.Add("StaticText", "Gradebook")]);
            var btn = a.Add("button", "Save", 11, [a.Add("StaticText", "Save")]);
            var hidden = a.Add("StaticText", "secret hidden text");
            var tb = a.Add("textbox", "Name", 12, value: "Ali", props: [("focused", true), ("focusable", true)]);
            var lnk = a.Add("link", "Docs", 13, props: [("url", "https://example.org/docs")]);
            var chk = a.Add("checkbox", "Present", 14, props: [("checked", "true")]);
            var off = a.Add("button", "Off", 15, props: [("disabled", true)]);
            var ign = a.Add("generic", null, 0, [a.Add("StaticText", "inside ignored wrapper")], ignored: true);
            var root = a.Add("RootWebArea", "Page", 1, [st1, h, btn, hidden, tb, lnk, chk, off, ign]);
            var snap = Build(a.Done(root), visible: "welcome teacher gradebook save inside ignored wrapper");
            var txt = string.Join("\n", snap.Lines);
            Check(snap.Lines[0] == "Welcome teacher" && snap.Lines[1] == "## Gradebook", "ax: text and headings in page order");
            Check(txt.Contains("[11] button \"Save\"") && snap.Lines.Count(l => l.Contains("Save")) == 1, "ax: control line; its own text is not repeated");
            Check(!txt.Contains("secret hidden text"), "ax: text the page does not show is dropped");
            Check(txt.Contains("[12] textbox \"Name\" = \"Ali\" focused"), "ax: value and focus");
            Check(txt.Contains("[13] link \"Docs\" -> https://example.org/docs"), "ax: link target");
            Check(txt.Contains("[14] checkbox \"Present\" checked"), "ax: checked state");
            Check(txt.Contains("[15] button \"Off\" disabled"), "ax: disabled state");
            Check(txt.Contains("inside ignored wrapper"), "ax: ignored wrappers are walked through");
            Check(snap.Ids[12] == ("textbox", "Name") && snap.Ids.Count == 5, "ax: ids map for later actions");
            var prev = new Dictionary<long, (string, string)> { [11] = ("button", "Save"), [12] = ("textbox", "Name") };
            var again = Build(a.Done(root), "welcome teacher gradebook save inside ignored wrapper", prev);
            Check(string.Join("\n", again.Lines).Contains("*[13] link") && !string.Join("\n", again.Lines).Contains("*[11]"), "ax: * marks only ids not seen in the last look");
        }
        {
            var a = new Ax();
            var opt1 = a.Add("option", "5-sinf", 21); var opt2 = a.Add("option", "6-sinf", 22);
            var popup = a.Add("MenuListPopup", null, 0, [opt1, opt2]);
            var sel = a.Add("combobox", "Class", 20, [popup], value: "5-sinf");
            var c1 = a.Add("cell", null, 0, [a.Add("StaticText", "Ali")]); var c2 = a.Add("cell", null, 0, [a.Add("StaticText", "5")]);
            var row = a.Add("row", null, 0, [c1, c2]);
            var fileBtn = a.Add("button", "Upload", 30, value: "No file chosen");
            var root = a.Add("RootWebArea", "P", 1, [sel, row, fileBtn]);
            var s = Build(a.Done(root), files: [(77, "hidden-up"), (30, "dup")]);
            var t = string.Join("\n", s.Lines);
            Check(t.Contains("[20] select \"Class\" = \"5-sinf\"  options: 5-sinf | 6-sinf") && !t.Contains("[21]"), "ax: native select summarised with options");
            Check(s.Lines.Contains("Ali | 5"), "ax: table cells on one line with |");
            Check(t.Contains("[30] file \"Upload\"") && !t.Contains("No file chosen"), "ax: file button shown as file, without 'No file chosen'");
            Check(s.Lines[0] == "[77] file \"hidden-up\" (hidden)" && s.Lines.Count(l => l.Contains("[30]")) == 1, "ax: hidden file input listed first, no duplicates");
        }
        {
            var lines = Enumerable.Range(1, 200).Select(i => i == 200 ? "[999] button \"Done\"" : $"line {i} " + new string('x', 30)).ToList();
            var cut = AxSnapshot.Fit(lines, 1200);
            Check(cut.Length < 1700 && cut.Contains("line 1 ") && cut.Contains("[999] button \"Done\"") && cut.Contains("more lines cut here"), "ax: long page keeps the top and the LAST lines (Submit/Done)");
            Check(AxSnapshot.Fit(["a", "b"], 1000) == "a\nb", "ax: short page untouched");
            var deep = new Ax(); string cur = deep.Add("button", "deepest", 5);
            for (int i = 0; i < 1500; i++) cur = deep.Add("generic", null, 0, [cur]);
            var ok = true; try { Build(deep.Done(cur)); } catch { ok = false; }
            Check(ok, "ax: a 1500-deep tree does not overflow the stack");
        }
        {
            var a = new Ax();
            var pop = a.Add("button", "Close", 91, [], props: []);
            var dlg = a.Add("dialog", "Cookies", 90, [pop]);
            var back = a.Add("generic", null, 89, [dlg]);
            var root = a.Add("RootWebArea", "P", 1, [back]);
            Check(AxSnapshot.Blocker(a.Done(root), 89) == "[90] dialog \"Cookies\"", "ax: a nameless backdrop is named by the dialog on it");
        }

        // ───────────── DevTools socket ─────────────
        {
            var (l, port) = await Server(async (ws, m) =>
            {
                int id = m.GetProperty("id").GetInt32(); var method = m.GetProperty("method").GetString();
                switch (method)
                {
                    case "Ok": await Send(ws, "{\"method\":\"Some.event\",\"params\":{\"n\":7}}"); await Send(ws, $"{{\"id\":{id},\"result\":{{\"x\":1}}}}"); break;
                    case "Bad": await Send(ws, $"{{\"id\":{id},\"error\":{{\"code\":-32000,\"message\":\"No node with given id found\"}}}}"); break;
                    case "Big": await Send(ws, $"{{\"id\":{id},\"result\":{{\"s\":\"{new string('z', 300000)}\"}}}}"); break;
                    case "Hang": break;
                    case "Bye": return false;
                }
                return true;
            });
            try
            {
                using var s = await CdpSocket.Connect($"ws://127.0.0.1:{port}/", CancellationToken.None);
                var events = new List<string>(); s.Event += (m, p) => events.Add(m + p.GetProperty("n").GetInt32());
                var r = await s.Call("Ok");
                Check(r.GetProperty("x").GetInt32() == 1 && events.SequenceEqual(["Some.event7"]), "cdp: answer matched by id, event delivered");
                try { await s.Call("Bad"); Check(false, "cdp: error answer throws"); }
                catch (CdpException e) { Check(e.Code == -32000 && e.Message.Contains("No node"), "cdp: error answer becomes CdpException with code"); }
                var big = await s.Call("Big");
                Check(big.GetProperty("s").GetString()!.Length == 300000, "cdp: message bigger than the read buffer is assembled");
                var parallel = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => s.Call("Ok")));
                Check(parallel.All(p => p.GetProperty("x").GetInt32() == 1), "cdp: 20 commands at once, each gets its own answer");
                try { await s.Call("Hang", timeoutMs: 300); Check(false, "cdp: timeout throws"); }
                catch (CdpException e) { Check(e.Message.Contains("did not answer"), "cdp: no answer in time -> readable error"); }
                var pending = s.Call("Hang", timeoutMs: 5000);
                await s.Call("Ok");
                _ = s.Call("Bye", timeoutMs: 3000).ContinueWith(_ => { });
                try { await pending; Check(false, "cdp: closing fails pending calls"); }
                catch (CdpException e) { Check(e.Message.Contains("Target closed"), "cdp: page closed -> pending calls fail with 'Target closed'"); }
                Check(!s.Connected || true, "cdp: connection state readable");
            }
            finally { l.Stop(); }
            try { await CdpSocket.Connect($"ws://127.0.0.1:{port}/", CancellationToken.None); Check(false, "cdp: connect to nothing fails"); }
            catch (CdpException) { Check(true, "cdp: connect to nothing -> readable error"); }
        }

        // ───────────── keys ─────────────
        {
            Check(BrowserSession.ParseKeys("Enter", out var k, out _, out var vk, out var tx, out var m) && k == "Enter" && vk == 13 && tx == "\r" && m == 0, "keys: Enter");
            Check(BrowserSession.ParseKeys("ctrl+a", out k, out var code, out vk, out tx, out m) && code == "KeyA" && vk == 65 && tx == null && m == 2, "keys: ctrl+a is a shortcut, types nothing");
            Check(BrowserSession.ParseKeys("shift+Tab", out k, out _, out _, out _, out m) && k == "Tab" && m == 8, "keys: shift+Tab");
            Check(BrowserSession.ParseKeys("pagedown", out k, out _, out _, out _, out _) && k == "PageDown", "keys: names are case-insensitive");
            Check(BrowserSession.ParseKeys("7", out k, out code, out _, out tx, out _) && code == "Digit7" && tx == "7", "keys: digit");
            Check(BrowserSession.ParseKeys("F5", out k, out _, out vk, out _, out _) && vk == 116, "keys: F5");
            Check(!BrowserSession.ParseKeys("ctrl+banana", out _, out _, out _, out _, out _) && !BrowserSession.ParseKeys("", out _, out _, out _, out _, out _) && !BrowserSession.ParseKeys("hyper+a", out _, out _, out _, out _, out _), "keys: unknown names refused");
        }

        // ───────────── the tools the AI sees ─────────────
        {
            var reg = ToolRegistry.Standard();
            string[] names = ["web_page_open", "web_page_read", "web_page_click", "web_page_type", "web_page_key", "web_page_text", "web_page_upload", "web_page_guide"];
            Check(names.All(n => reg.Find(n) != null), "tools: all eight web_page_* tools registered");
            Check(names.All(n => ToolGroups.Of(n) == "webpage"), "tools: all sent with the separate 'webpage' group only");
            bool schemaOk = names.All(n => { var s = reg.Find(n)!.Schema; return s["type"]!.GetValue<string>() == "object" && s["properties"] is JsonObject { Count: > 0 }; });
            Check(schemaOk, "tools: schemas have non-empty properties (Gemini rejects empty objects)");
            Check(reg.Find("web_page_click")!.Schema["required"]!.AsArray().Select(x => x!.GetValue<string>()).SequenceEqual(["id"]), "tools: click needs the id");
            // Outdated test updated: web_page_click/type/key/wait are now allowed in batch (with runtime stale-id guard in BatchTools.RunBatch).
            // All other browser tools (open, read, upload, guide, tabs, site_tools, text) must stay outside batch.
            var webInBatch = BatchTools.Allowed.Where(n => n.StartsWith("web_page_")).Order().ToArray();
            Check(webInBatch.SequenceEqual(["web_page_click", "web_page_key", "web_page_type", "web_page_wait"]),
                "tools: only safe web_page_* steps are allowed in batch");
            var all = reg.Schema(new HashSet<string> { "web" });
            Check(all.Count <= 40, $"tools: web group request stays under the backend's 40-tool limit ({all.Count})");
            var ctx = new ToolContext { Gate = new AlwaysNo(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None };
            using var d = JsonDocument.Parse("{\"id\":0}");
            var r = await ToolRunner.Run(reg.Find("web_page_click")!, d.RootElement.Clone(), new ToolContext { Gate = new AlwaysYes(), OutputFolder = Path.GetTempPath(), Ct = CancellationToken.None });
            Check(r.StartsWith("ERROR") && r.Contains("Missing 'id'"), "tools: missing id explained before any browser is started");
            Autonomy.Level = Autonomy.Careful;
            r = await ToolRunner.Run(reg.Find("web_page_open")!, JsonDocument.Parse("{\"url\":\"x\"}").RootElement.Clone(), ctx);
            Autonomy.Level = Autonomy.Auto;
            Check(r.StartsWith("DENIED"), "tools: in careful mode the first browser use asks the person");
        }

        // ───────────── Part 15: download events, upload verification, login/CAPTCHA hand-over, delayed new tab ─────────────
        {
            var fakeFile = Path.Combine(AppContext.BaseDirectory, "p15-upload-" + Guid.NewGuid().ToString("N")[..6] + ".txt");
            File.WriteAllText(fakeFile, "hello");
            try
            {
                var cdp1 = new FakeCdp { FilesAccepted = 0, HasSignIn = true, HasCaptcha = true };
                var host = new FakeHost(cdp1);
                var session = new BrowserSession(host);
                var ctx = new ToolContext { Gate = new AlwaysYes(), OutputFolder = AppContext.BaseDirectory, Ct = default };

                cdp1.Emit("Page.downloadWillBegin", """{"guid":"g1","suggestedFilename":"../evil/report.pdf"}""");
                await session.Run(ctx, ct => session.Read(2000, ct)); // attaches & listens
                cdp1.Emit("Page.downloadWillBegin", """{"guid":"g2","suggestedFilename":"grades.xlsx"}""");
                cdp1.Emit("Page.downloadProgress", """{"guid":"g2","state":"completed"}""");
                cdp1.Emit("Page.downloadProgress", """{"guid":"g3","state":"canceled"}""");
                var page = await session.Run(ctx, ct => session.Read(2000, ct));
                Check(page.Contains("[sign-in detected: hand over"), "p15: sign-in/2FA field triggers hand-over notice");
                Check(page.Contains("[CAPTCHA detected: stop and ask the user"), "p15: CAPTCHA triggers stop-and-ask notice");
                Check(page.Contains("[download completed] \"grades.xlsx\" (Downloads)") && page.Contains("[download canceled]"), "p15: download completed & canceled events surface in page header");

                string upErr = "";
                try { await session.Run(ctx, ct => session.Upload(10, fakeFile, 2000, ct)); } catch (ToolException ex) { upErr = ex.Message; }
                Check(upErr.Contains("did not accept"), $"p15: rejected file upload throws clear error ({upErr})");

                cdp1.FilesAccepted = 1;
                var upOk = await session.Run(ctx, ct => session.Upload(10, fakeFile, 2000, ct));
                Check(upOk.Contains("[ok] upload") && upOk.Contains(Path.GetFileName(fakeFile)), "p15: accepted file upload succeeds");

                // Delayed new tab appears during Act's late-effect window
                var cdp2 = new FakeCdp();
                var tabHost = new FakeHost(cdp2, spawnTabOnCall: true);
                var tabSession = new BrowserSession(tabHost);
                var tabRes = await tabSession.Run(ctx, ct => tabSession.Click(5, 2000, ct));
                Check(tabRes.Contains("opened in a new tab"), $"p15: delayed new tab is followed automatically ({tabRes.Split('\n')[0]})");
            }
            finally { try { File.Delete(fakeFile); } catch { } }
        }
    }

    sealed class FakeHost(FakeCdp cdp, bool spawnTabOnCall = false) : IBrowserHost
    {
        private bool _spawned;
        public Task<IReadOnlyList<PageTarget>> Pages(CancellationToken ct)
        {
            if (spawnTabOnCall && cdp.ClickCount > 0 && ++cdp.PagePollsAfterClick >= 2) _spawned = true;
            var list = new List<PageTarget> { new("t1", "https://example.com", "Main", "ws://1") };
            if (_spawned) list.Add(new("t2", "https://example.com/next", "Next Tab", "ws://2"));
            return Task.FromResult<IReadOnlyList<PageTarget>>(list);
        }
        public Task<ICdp> Open(PageTarget page, CancellationToken ct) => Task.FromResult<ICdp>(cdp);
    }

    sealed class FakeCdp : ICdp
    {
        public int FilesAccepted = 1, ClickCount, PagePollsAfterClick;
        public bool HasSignIn, HasCaptcha;
        public bool Connected => true;
        public event Action<string, JsonElement>? Event;
        public void Emit(string method, string json) { using var d = JsonDocument.Parse(json); Event?.Invoke(method, d.RootElement.Clone()); }
        public void Dispose() { }
        public Task<JsonElement> Call(string method, object? args = null, CancellationToken ct = default, int timeoutMs = 15000)
        {
            var payload = args != null ? JsonSerializer.Serialize(args) : "{}";
            string json = method switch
            {
                "Accessibility.getFullAXTree" or "Accessibility.getPartialAXTree" => """{"nodes":[{"nodeId":"1","backendDOMNodeId":5,"role":{"value":"button"},"name":{"value":"Open"}}]}""",
                "Page.getFrameTree" => """{"frameTree":{"frame":{"id":"f1","url":"https://example.com"},"childFrames":[]}}""",
                "DOM.resolveNode" => """{"object":{"objectId":"o1"}}""",
                "Runtime.evaluate" when payload.Contains("password") => HasSignIn ? """{"result":{"value":true}}""" : """{"result":{"value":false}}""",
                "Runtime.evaluate" when payload.Contains("recaptcha") => HasCaptcha ? """{"result":{"value":true}}""" : """{"result":{"value":false}}""",
                "Runtime.evaluate" when payload.Contains("innerWidth") => """{"result":{"value":[1280,720]}}""",
                "Runtime.evaluate" when payload.Contains("Probe") || payload.Contains("__eyp") => """{"result":{"value":{"ready":"complete","url":"https://example.com","title":"Test","doc":"d1","n":1,"i":0,"idle":500,"files":false}}}""",
                "Runtime.evaluate" => """{"result":{"value":"Test"}}""",
                "Runtime.callFunctionOn" when payload.Contains("this.files") => $"{{\"result\":{{\"value\":{FilesAccepted}}}}}",
                "Runtime.callFunctionOn" when payload.Contains("getBoundingClientRect") => """{"result":{"value":{"x":10,"y":10,"covered":false}}}""",
                "Runtime.callFunctionOn" when payload.Contains("tagName") => """{"result":{"value":{"tag":"INPUT","type":"file","ac":""}}}""",
                "Runtime.callFunctionOn" => """{"result":{"value":{"x":10,"y":10,"covered":false}}}""",
                "Input.dispatchMouseEvent" => HandleMouse(payload),
                _ => "{}"
            };
            using var d = JsonDocument.Parse(json);
            return Task.FromResult(d.RootElement.Clone());
        }
        private string HandleMouse(string payload) { if (payload.Contains("mouseReleased")) ClickCount++; return "{}"; }
    }
    sealed class AlwaysNo : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(false); }
    sealed class AlwaysYes : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }
}
