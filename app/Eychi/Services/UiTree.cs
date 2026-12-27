using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using Condition = System.Windows.Automation.Condition;
namespace Eychi.Services;

/// <summary>
/// Tree-first computer use (the approach the strongest desktop agents converged on): instead of guessing pixels from a screenshot, ask the OS what is in the window.
///   screen_snapshot  - numbered list of the real controls (stable refs: e12 stays e12 while the control exists)
///   act              - do something to a ref: the pointer glides there and clicks, or a UI Automation pattern is used
///   paste_text       - exact text into a field / the focused place through the clipboard (fast, any language, any length)
/// Every action answers with a small DIFF of what changed (new/removed controls, new window, focus), not a screenshot: cheaper, faster, and it says "[no-change]" when nothing happened.
/// Screenshots (look_screen) stay as the fallback for canvas-style windows that publish no tree (games, the body of Google Docs, custom-drawn apps).
/// </summary>
public static partial class UiTools
{
    private sealed record Node(string Ref, string Role, string Name, string Value, Rect Box, AutomationElement El, bool Enabled, bool Focused, string Key);
    private static readonly RefBook Book = new();

    private static List<Node> _snap = new();
    private static HashSet<string> _snapKeys = new();
    private static string _snapTitle = "", _snapFocus = "";
    private static IntPtr _snapWindow;
    private static int _snapNo;

    private static readonly (ControlType type, string role)[] TreeKinds =
    [
        (ControlType.Button, "button"), (ControlType.MenuItem, "menu"), (ControlType.TabItem, "tab"), (ControlType.SplitButton, "button"),
        (ControlType.CheckBox, "checkbox"), (ControlType.RadioButton, "radio"), (ControlType.ComboBox, "dropdown"), (ControlType.Edit, "edit"),
        (ControlType.Hyperlink, "link"), (ControlType.ListItem, "item"), (ControlType.TreeItem, "item"), (ControlType.Document, "page")
    ];

    private static string Squash(string? s, int max) => TreeModel.Squash(s, max);

    /// <summary>One pass over the front window's tree. Properties come in a single cached request, so even a big web page takes a moment, not minutes.</summary>
    private static List<Node> TakeSnapshot(bool withText, string? query, int limit, CancellationToken ct)
    {
        var result = new List<Node>();
        if (!HasTarget) return result;
        if (IsIconic(_target)) ShowWindow(_target, 9);
        if (_target != _snapWindow) { Book.Reset(); _snapWindow = _target; }

        var root = AutomationElement.FromHandle(_target);
        var wanted = TreeKinds.Select(k => k.type).ToList();
        if (withText) wanted.Add(ControlType.Text);
        var cond = new OrCondition(wanted.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        var cache = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsOffscreenProperty,
                                  AutomationElement.IsEnabledProperty, AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsPasswordProperty,
                                  AutomationElement.HelpTextProperty, AutomationElement.AutomationIdProperty,
                                  TogglePattern.ToggleStateProperty })
            cache.Add(p);

        AutomationElementCollection found;
        using (cache.Activate()) found = root.FindAll(TreeScope.Descendants, cond);

        var raw = new List<RawControl>();
        foreach (AutomationElement e in found)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var c = e.Cached;
                if (c.IsOffscreen || c.IsPassword) continue;
                var box = c.BoundingRectangle;
                if (box.IsEmpty || box.Width < 2 || box.Height < 2 || !OnDesktop(box)) continue;
                var type = c.ControlType.Id;
                string role = type == ControlType.Text.Id ? "text" : TreeKinds.First(k => k.type.Id == type).role;
                var name = Squash(c.Name, 90);
                // icon buttons and search boxes often have no name: use the tooltip or what the app's programmer called them
                if (name.Length == 0 && role != "text") name = Squash(ControlText.NameFromHints(c.HelpText, c.AutomationId), 90);
                if (name.Length == 0 && role is not ("edit" or "page")) continue; // an unnamed button cannot be told apart from others
                if (role == "text" && name.Length < 2) continue;
                raw.Add(new RawControl(role, name, box.Left, box.Top, box.Width, box.Height, c.IsEnabled, c.HasKeyboardFocus, e));
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
        }

        int edits = 0;
        foreach (var sc in TreeModel.Shape(raw, Book, query, limit))
        {
            var el = (AutomationElement)sc.Raw.Handle!;
            string value = "";
            if (sc.Role is "edit" or "dropdown" && edits++ < 30)
            {
                try { if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp)) value = Squash(((ValuePattern)vp).Current.Value, 60); }
                catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException) { }
            }
            else if (sc.Role is "checkbox" or "button")
            {
                // on/off, so a switch is set to what was asked instead of blindly flipped
                try { if (el.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true) is ToggleState state) value = state == ToggleState.On ? "on" : state == ToggleState.Off ? "off" : "mixed"; }
                catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException) { }
            }
            result.Add(new Node(sc.Ref, sc.Role, sc.Name, value, new Rect(sc.Raw.Left, sc.Raw.Top, sc.Raw.Width, sc.Raw.Height), el, sc.Enabled, sc.Focused, sc.Key));
        }
        return result;
    }

    private static string Line(Node n) => new ShapedControl(n.Ref, n.Key, new RawControl(n.Role, n.Name, 0, 0, 0, 0, n.Enabled, n.Focused, null), n.Value).Line();

    private static string FocusName(List<Node> s) => s.FirstOrDefault(n => n.Focused) is { } f ? $"[{f.Role}] {f.Name}" : "";

    /// <summary>What changed since the last snapshot (see <see cref="TreeModel.Diff"/>), then this snapshot becomes the baseline.</summary>
    private static string DiffText(List<Node> now, string title)
    {
        var shaped = now.Select(n => new ShapedControl(n.Ref, n.Key, new RawControl(n.Role, n.Name, 0, 0, 0, 0, n.Enabled, n.Focused, null), n.Value)).ToList();
        var text = TreeModel.Diff(_snapKeys, _snapTitle, _snapFocus, shaped, title);
        _snap = now; _snapKeys = now.Select(n => n.Key).ToHashSet(); _snapTitle = title; _snapFocus = FocusName(now);
        return text;
    }

    private static async Task<string> SnapshotAsync(bool withText, string? query, int limit, ToolContext ctx)
    {
        var job = Task.Run(() => TakeSnapshot(withText, query, limit, ctx.Ct), ctx.Ct);
        if (await Task.WhenAny(job, Task.Delay(12_000, ctx.Ct)) != job) throw new ToolException("The window took too long to describe itself (it is very big or hidden). Use look_screen instead.");
        var list = await job;
        _snapNo++;
        if (string.IsNullOrEmpty(query)) { _snap = list; _snapKeys = list.Select(n => n.Key).ToHashSet(); _snapTitle = TargetTitle(); _snapFocus = FocusName(list); }
        var title = TargetTitle();
        var roleNames = list.Select(n => (n.Role, n.Name)).ToList();
        var hints = new List<string>();
        if (IsWindowElevated(_target)) hints.Add(HardCases.AdminMessage(title));
        if (IsWindowHung(_target)) hints.Add(HardCases.HungMessage(title));
        if (HardCases.DescribePopup(ClassOf(_target), title, roleNames) is { } popup) hints.Add(popup);
        if (HardCases.IsLoadingSnapshot(title, roleNames) is { } loading) hints.Add(loading);
        var hintBlock = hints.Count > 0 ? "\n" + string.Join("\n", hints) : "";
        if (list.Count == 0)
            return $"SNAPSHOT#{_snapNo} window «{Arg.Cut(title, 80)}»: no controls found" + hintBlock + (string.IsNullOrEmpty(query) ? ". This window publishes no accessibility tree (canvas, game, custom-drawn). Use screen_text, or look_screen and the mouse tools." : $" matching '{query}'.");
        return $"SNAPSHOT#{_snapNo} window «{Arg.Cut(title, 80)}», {list.Count} controls (refs stay the same while a control exists):{hintBlock}\n" + string.Join("\n", list.Select(Line));
    }

    /// <summary>
    /// Stage 33 pre-capture: a READ-ONLY look at the front window, taken in the background while the user is still speaking (see <see cref="Precapture"/>).
    /// Same text and same refs as the screen_snapshot tool (the snapshot becomes the baseline, so refs from it work in act), but with no permission dialog,
    /// no mouse takeover and no banner, which is why <see cref="Precapture.Allowed"/> only lets it run when the autonomy setting skips that permission anyway.
    /// A minimised window is left alone (reading it would restore it). Returns null when there is nothing useful.
    /// </summary>
    public static async Task<string?> PrecaptureAsync(CancellationToken ct)
    {
        try
        {
            TrackForeground();
            if (!HasTarget || IsIconic(_target)) return null;
            var job = Task.Run(() => TakeSnapshot(false, null, 70, ct), ct);
            if (await Task.WhenAny(job, Task.Delay(2200, ct)) != job) return null;
            var list = await job;
            if (list.Count == 0) return null;
            _snapNo++;
            _snap = list; _snapKeys = list.Select(n => n.Key).ToHashSet(); _snapTitle = TargetTitle(); _snapFocus = FocusName(list);
            return $"SNAPSHOT#{_snapNo} window «{Arg.Cut(_snapTitle, 80)}», {list.Count} controls (refs stay the same while a control exists):\n" + string.Join("\n", list.Select(Line));
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ToolException or OperationCanceledException) { return null; }
    }

    /// <summary>After an action: let the window settle, look again, report the diff. Never fails the action itself.</summary>
    private static async Task<string> Observe(ToolContext ctx, int settleMs = 280)
    {
        try
        {
            await WaitForSettle(settleMs, ctx);
            TrackForeground();
            if (!HasTarget) return " [no-change] No app window to observe.";
            var job = Task.Run(() => TakeSnapshot(false, null, 250, ctx.Ct), ctx.Ct);
            if (await Task.WhenAny(job, Task.Delay(6000, ctx.Ct)) != job) return " (the window is slow to describe; call screen_snapshot or look_screen to see it)";
            var seen = await job;
            var diff = DiffText(seen, TargetTitle());
            // canvas, game or custom-drawn window: the control list says too little, so send a picture too
            // order: controls, then on-device OCR, and a picture only when both say too little
            return seen.Count < 5 ? diff + (await OcrFallback(ctx) ?? " " + await Shoot(ctx, Desktop())) : diff;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ToolException or System.ComponentModel.Win32Exception) { return " (could not observe: " + e.Message + ")"; }
    }

    // ───────────── finding the control the AI means ─────────────

    private static async Task<Node> Resolve(JsonElement a, ToolContext ctx, bool preferInput = false)
    {
        var r = a.Str("ref", false, 20).Trim().ToLowerInvariant();
        var name = a.Str("name", false, 120).Trim();
        var role = a.Str("role", false, 20).Trim().ToLowerInvariant();
        if (r.Length > 0)
        {
            var hit = _snap.FirstOrDefault(n => n.Ref == r);
            if (hit != null && Alive(hit)) return hit;
            // the control is gone or the AI never took a snapshot of this window: look again and find the same control by its role and name
            var fresh = await RunUia(() => TakeSnapshot(false, null, 250, ctx.Ct), 10_000, ctx.Ct);
            _snap = fresh; _snapKeys = fresh.Select(n => n.Key).ToHashSet();
            var again = fresh.FirstOrDefault(n => n.Ref == r) ?? (hit != null ? fresh.FirstOrDefault(n => n.Key == hit.Key) : null);
            if (again != null) return again;
            throw new ToolException($"No control {r} in the window now (it was closed or the page changed). Call screen_snapshot to get fresh refs.");
        }
        if (name.Length == 0)
        {
            var seen = await RunUia(() => TakeSnapshot(true, null, 60, ctx.Ct), 10_000, ctx.Ct);
            _snap = seen; _snapKeys = seen.Select(n => n.Key).ToHashSet();
            var inputs = seen.Where(n => n.Enabled && n.Role is "edit").ToList();
            if (preferInput && inputs.Count == 1) return inputs[0]; // only one place to write: that is the one
            throw new ToolException("Give 'ref' or 'name'. Controls here: " + string.Join("; ", seen.Where(n => n.Enabled && n.Name.Length > 0).Take(12).Select(Line)));
        }
        var list = await RunUia(() => TakeSnapshot(true, null, 400, ctx.Ct), 10_000, ctx.Ct);
        var pool = list.Where(n => (role.Length == 0 || n.Role == role) && n.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (pool.Count == 0) pool = list.Where(n => (role.Length == 0 || n.Role == role) && n.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (pool.Count == 0) throw new ToolException($"No control named '{name}'. Call screen_snapshot (maybe with query:'{name}') to see what is there, or use look_screen.");
        if (preferInput && role.Length == 0 && pool.Count > 1)
        {
            var inputs = pool.Where(n => n.Role is "edit" or "dropdown").ToList();
            if (inputs.Count > 0) pool = inputs;
        }
        if (pool.Count > 1 && pool.Select(n => n.Role).Distinct().Count() > 1 && role.Length == 0)
            throw new ToolException("Several controls match: " + string.Join("; ", pool.Take(8).Select(Line)) + ". Call again with 'ref' or 'role'.");
        var usable = ActionChecks.Usable(pool, n => n.Enabled);
        if (usable.Count > 1)
        {
            // never guess between twins ("Delete" on every row): show where each one is and let the AI pick
            var w = AutomationElement.FromHandle(_target).Current.BoundingRectangle;
            _snap = list; _snapKeys = list.Select(n => n.Key).ToHashSet(); // the refs in this message must work in the next call
            throw new ToolException($"Several controls are named '{name}': " + string.Join("; ", usable.Take(8).Select(n =>
                $"{Line(n)} ({ActionChecks.Where(n.Box.X + n.Box.Width / 2, n.Box.Y + n.Box.Height / 2, w.X, w.Y, w.Width, w.Height)})")) + ". Call again with 'ref'.");
        }
        return usable[0];
    }

    private static bool Alive(Node n)
    {
        try { var b = n.El.Current.BoundingRectangle; return !b.IsEmpty; }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { return false; }
    }

    private static Rect LiveBox(Node n)
    {
        try { var b = n.El.Current.BoundingRectangle; return b.IsEmpty ? n.Box : b; } catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { return n.Box; }
    }

    /// <summary>Scrolls an off-screen control into view (list items, rows far down a page) using the patterns the app offers.</summary>
    private static void BringIntoView(Node n)
    {
        try
        {
            if (n.El.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var p)) ((ScrollItemPattern)p).ScrollIntoView();
            else n.El.SetFocus();
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { }
    }

    private static async Task ClickNode(Node n, bool right, bool dbl, ToolContext ctx)
    {
        var b = LiveBox(n);
        if (!OnDesktop(b) || b.Width < 2) { BringIntoView(n); await Task.Delay(250, ctx.Ct); b = LiveBox(n); }
        if (b.Width > 2 && b.Height > 2 && OnDesktop(b))
        {
            BringTarget();
            await Task.Delay(40, ctx.Ct);
            await MoveAndClick((int)Math.Round(b.X + b.Width / 2), (int)Math.Round(b.Y + b.Height / 2), right, dbl, ctx, Arg.Cut($"{n.Role}: {n.Name}", 42), Math.Min(b.Width, b.Height));
            return;
        }
        await Click(new Control(n.Name, n.Role, b, n.El), ctx); // no usable position: the invisible patterns (invoke / toggle / select / expand)
    }

    // ───────────── text goes in through the clipboard ─────────────

    /// <summary>Exact text into the focused place. Short single-line text is typed (visible); longer or multi-line text is pasted: fast, any language, nothing lost. The user's own clipboard text is put back.</summary>
    private static async Task PutText(Dispatcher ui, string text, bool replace, ToolContext ctx)
    {
        if (FocusedIsPassword()) throw new ToolException("The focused field is a password field. Eychi never types into those.");
        if (text.Length <= 40 && !text.Contains('\n') && !replace)
        {
            await Task.Run(() => TypeUnicode(text, ctx.Ct), ctx.Ct);
            return;
        }
        string? old = null;
        try { await Clip(ui, () => old = Clipboard.ContainsText() ? Clipboard.GetText() : null); }
        catch (ToolException e) { Diagnostics.Swallowed("clipboard not saved before pasting", e); }
        await Clip(ui, () => Clipboard.SetText(text));
        if (replace) { await Task.Run(() => Press(ParseCombo("ctrl+a")), ctx.Ct); await Task.Delay(90, ctx.Ct); }
        await Task.Run(() => Press(ParseCombo("ctrl+v")), ctx.Ct);
        await Task.Delay(Math.Clamp(300 + text.Length / 20, 300, 1500), ctx.Ct); // web editors read the clipboard a moment after the key press: put the old text back only after that
        if (old != null) { try { await Clip(ui, () => Clipboard.SetText(old)); } catch (ToolException e) { Diagnostics.Swallowed("clipboard not restored after pasting", e); } }
    }

    private static string ReadBack(Node n)
    {
        try
        {
            if (n.El.TryGetCurrentPattern(ValuePattern.Pattern, out var vp)) { var v = ((ValuePattern)vp).Current.Value ?? ""; return $" The field now holds {v.Length} characters" + (v.Length > 0 ? $", ending with «{Arg.Cut(v.Length > 40 ? v[^40..] : v, 40)}»." : " (empty).") ; }
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { }
        return "";
    }

    // ───────────── launching apps by name ─────────────

    private static async Task<string> RunPowerShell(string script, int seconds, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; " + script)) },
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new ToolException("Could not start PowerShell.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        var outTask = p.StandardOutput.ReadToEndAsync(limit.Token);
        try { await p.WaitForExitAsync(limit.Token); return await outTask; }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (Exception e) { Diagnostics.Swallowed("PowerShell not stopped", e); } if (ct.IsCancellationRequested) throw; throw new ToolException("Looking for the app took too long."); }
    }

    // ───────────── the tools ─────────────

    private static void RegisterTree(ToolRegistry r, Dispatcher ui)
    {
        r.Add(new ToolDef("screen_snapshot",
            "FIRST CHOICE for seeing an app or web page: a numbered list of its real controls (buttons, fields with their current text, links, tabs, list items). Cheap, exact, no screenshot. " +
            "Then use act with a ref (e12). 'query' narrows to controls whose name contains it (e.g. 'Send'); text:true also lists plain text labels. If it says no controls, the window is canvas-drawn: use look_screen.",
            Arg.Schema("""{"type":"object","properties":{"query":{"type":"string"},"text":{"type":"boolean"},"limit":{"type":"integer"}}}"""),
            a => "Oyna tuzilishi o‘qilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                var q = a.Str("query", false, 80).Trim();
                var seen = await SnapshotAsync(a.Bool("text"), q.Length == 0 ? null : q, a.Int("limit", 90, 10, 250), ctx);
                return q.Length == 0 && _snap.Count < 5 ? seen + await OcrFallback(ctx) : seen;
            }));

        r.Add(new ToolDef("act",
            "Do something to a control by its ref from screen_snapshot (or by name). The pointer glides to it so the user can watch. " +
            "action: click (default) | double_click | right_click | hover | focus | type (type/paste text into a field; replace:true overwrites its old text) | toggle | select | expand. " +
            "submit:true presses Enter after typing. expect:'name' checks that a control appears afterwards, expect_gone:'name' that it disappears. The answer lists what changed in the window (new/removed controls, new window title, focus) - if it says [no-change], what you did had no effect: do not repeat it, try something different.",
            Arg.Schema("""{"type":"object","properties":{"ref":{"type":"string","description":"e.g. e12"},"name":{"type":"string","description":"control name, when you have no ref"},"role":{"type":"string","description":"button, edit, link, tab, menu, item, checkbox, radio, dropdown"},"action":{"type":"string","enum":["click","double_click","right_click","hover","focus","type","toggle","select","expand"]},"text":{"type":"string"},"replace":{"type":"boolean"},"submit":{"type":"boolean"},"expect":{"type":"string","description":"name of a control that must appear if the action worked"},"expect_gone":{"type":"string","description":"name of a control that must disappear if the action worked"}}}"""),
            a => $"{a.Str("action", false, 20)} {a.Str("ref", false, 10)}{a.Str("name", false, 40)}".Trim(),
            async (a, ctx) =>
            {
                await Grant(ctx);
                var action = a.Str("action", false, 20).Trim().ToLowerInvariant();
                if (action.Length == 0) action = a.Str("text", false, 10).Length > 0 ? "type" : "click";
                var node = await Resolve(a, ctx, preferInput: action == "type");
                bool clicky = action is "click" or "double_click" or "right_click" or "toggle" or "select" or "expand";
                if (clicky && IsProtectedRecordingControl(TargetTitle(), node.Name, ctx.Request))
                    throw new ToolException($"Blocked: «{node.Name}» belongs to the screen recording toolbar and the user did not ask to stop/discard recording.");
                if (clicky && node.Name.Length > 0 && (RiskyName.IsMatch(node.Name) || RiskWords.Element(node.Role, node.Name)))
                    await ctx.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{Arg.Cut(node.Name, 80)}» — {Arg.Cut(TargetTitle(), 60)}", null, true, BrowserSession.Consequential.IsMatch(node.Name)));
                if (!node.Enabled && clicky) throw new ToolException($"{node.Ref} «{node.Name}» is disabled (greyed out). Something else must be done first.");
                var expect = a.Str("expect", false, 100).Trim();
                var expectGone = a.Str("expect_gone", false, 100).Trim();
                // if it is true already before the action, seeing it afterwards proves nothing
                bool already = expect.Length > 0 && await Present(expect, ctx.Ct);
                bool neverThere = expectGone.Length > 0 && !await Present(expectGone, ctx.Ct);
                var way = Recovery.For(action, node.Role);
                var stateBefore = StateOf(node, way);
                string done;
                switch (action)
                {
                    case "click": case "toggle": case "select": case "expand": GuardSendButton(ctx, node.Name); await ClickNode(node, false, false, ctx); done = $"Clicked {node.Ref} [{node.Role}] «{node.Name}»."; break;
                    case "double_click": GuardSendButton(ctx, node.Name); await ClickNode(node, false, true, ctx); done = $"Double-clicked {node.Ref} «{node.Name}»."; break;
                    case "right_click": await ClickNode(node, true, false, ctx); done = $"Right-clicked {node.Ref} «{node.Name}»."; break;
                    case "hover":
                    {
                        var b = LiveBox(node); Tag("Ko‘rsatilmoqda");
                        await Glide((int)(b.X + b.Width / 2), (int)(b.Y + b.Height / 2), ctx, Math.Min(b.Width, b.Height));
                        done = $"Pointer is over {node.Ref} «{node.Name}»."; break;
                    }
                    case "focus": await ClickNode(node, false, false, ctx); done = $"Focused {node.Ref} «{node.Name}»."; break;
                    case "type":
                    {
                        if (node.Role is "button" or "link" or "tab" or "menu")
                            throw new ToolException($"{node.Ref} «{node.Name}» is a [{node.Role}], not a text input. Use the matching [edit]/[dropdown] control (or press '/' on YouTube to focus search).");
                        var text = a.Str("text", true, 20000);
                        await ClickNode(node, false, false, ctx);
                        await Task.Delay(45, ctx.Ct);
                        await GuardTerminal(ctx, text); // before TrySetText: the Run box is a native field
                        if (!await TrySetText(node, text, a.Bool("replace", false), ctx.Ct)) await PutText(ui, text, a.Bool("replace", false), ctx);
                        if (a.Bool("submit")) { await Task.Delay(45, ctx.Ct); await GuardSubmit(ctx, text); await Task.Run(() => Press(ParseCombo("enter")), ctx.Ct); }
                        done = $"Typed {text.Length} characters into {node.Ref} «{node.Name}»." + ReadBack(node) + (a.Bool("submit") ? " Pressed Enter." : "");
                        ctx.Log?.Write("type", $"{text.Length} characters into {node.Name}");
                        break;
                    }
                    default: throw new ToolException($"Unknown action '{action}'.");
                }
                done += await RecoverClick(node, way, stateBefore, ctx);
                ctx.Log?.Write("act", $"{action} {node.Ref} {Arg.Cut(node.Name, 50)}");
                // save by name, not by the temporary ref, so Replay can find the control next time
                // a twin cannot be found again by name, so keep the ref (Replay then leaves this task to the AI)
                if (node.Name.Length > 0 && !node.Key.Contains('#')) ctx.StableArgs = System.Text.Json.JsonSerializer.Serialize(new { name = node.Name, role = node.Role, action, text = a.Str("text", false, 20000), replace = a.Bool("replace", false), submit = a.Bool("submit"), expect, expect_gone = expectGone });
                var checkedText = "";
                foreach (var (want, gone, useless) in new[] { (expect, false, already), (expectGone, true, neverThere) })
                {
                    if (want.Length == 0) continue;
                    if (useless) { checkedText += $" NOT CHECKED: '{want}' was already {(gone ? "absent" : "there")} before the action."; continue; }
                    if (!await ActionChecks.WaitFor(() => Present(want, ctx.Ct), gone, 8000, Pulse, ctx.Ct))
                        throw new ToolException($"CHECK FAILED: {done} But '{want}' {(gone ? "is still there" : "did not appear")} after 8s. The action WAS performed: look at the window before trying again.");
                    checkedText += $" Verified: '{want}' {(gone ? "is gone" : "appeared")}.";
                }
                return "OK. " + done + checkedText + await Observe(ctx);
            }));

        r.Add(new ToolDef("paste_text",
            "Put text exactly where the keyboard focus is (or into the control 'ref'/'name') using the clipboard: instant, any length, any language, line breaks kept. " +
            "THE way to fill Google Docs, Word, a chat box or a big form with text you have (e.g. text you read with read_window_text). replace:true selects everything first and overwrites. " +
            "In a canvas-style editor (Google Docs body) first click where the text should go, then call this without a ref.",
            Arg.Schema("""{"type":"object","properties":{"text":{"type":"string"},"ref":{"type":"string"},"name":{"type":"string"},"replace":{"type":"boolean"},"submit":{"type":"boolean"}},"required":["text"]}"""),
            a => "Matn qo‘yilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                var text = a.Str("text", true, 200_000);
                Node? node = null;
                if (a.Str("ref", false, 20).Length > 0 || a.Str("name", false, 120).Length > 0) { node = await Resolve(a, ctx, preferInput: true); await ClickNode(node, false, false, ctx); await Task.Delay(45, ctx.Ct); }
                else { BringTarget(); await Task.Delay(45, ctx.Ct); }
                Tag("Matn qo‘yilmoqda");
                await GuardTerminal(ctx, text);
                await PutText(ui, text, a.Bool("replace", false), ctx);
                if (a.Bool("submit")) { await Task.Delay(45, ctx.Ct); await GuardSubmit(ctx, text); await Task.Run(() => Press(ParseCombo("enter")), ctx.Ct); }
                ctx.Log?.Write("paste", $"{text.Length} characters");
                return $"OK. Pasted {text.Length} characters" + (node != null ? $" into {node.Ref} «{node.Name}»." + ReadBack(node) : " at the focus. LOOK at the screen (look_screen) to confirm the text really appeared where you wanted.") + await Observe(ctx, 350);
            }));

        r.Add(new ToolDef("wait_for",
            "Wait until a control whose name contains 'name' appears (or, with gone:true, disappears) in the front window - e.g. wait for 'Send' to be clickable, for a page to finish loading ('Stop loading' gone), for a dialog. " +
            "Up to 'seconds' (default 10, max 60). Better than a fixed wait: it returns as soon as it is true.",
            Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"},"role":{"type":"string"},"gone":{"type":"boolean"},"enabled":{"type":"boolean","description":"wait until it is also clickable, not greyed out"},"seconds":{"type":"integer"}},"required":["name"]}"""),
            a => "Kutilmoqda: " + a.Str("name", false, 40),
            async (a, ctx) =>
            {
                await Grant(ctx);
                var want = a.Str("name", true, 100); var role = a.Str("role", false, 20).ToLowerInvariant();
                bool gone = a.Bool("gone"), enabled = a.Bool("enabled"); int secs = a.Int("seconds", 10, 1, 60);
                var started = DateTime.UtcNow;
                while (true)
                {
                    TrackForeground();
                    WatchTarget();
                    var changed = Pulse.Next;
                    var list = await Task.Run(() => TakeSnapshot(true, want, 20, ctx.Ct), ctx.Ct);
                    var hits = list.Where(n => (role.Length == 0 || n.Role == role) && (!enabled || n.Enabled)).ToList();
                    if (gone ? hits.Count == 0 : hits.Count > 0)
                        return $"OK. '{want}' {(gone ? "is gone" : "is there")} after {(DateTime.UtcNow - started).TotalSeconds:0.0}s." + (gone ? "" : " " + string.Join("; ", hits.Take(4).Select(Line)));
                    if ((DateTime.UtcNow - started).TotalSeconds >= secs) throw new ToolException($"Timed out after {secs}s: '{want}' {(gone ? "is still there" : "did not appear")}. Check with screen_snapshot or look_screen what is on the screen.");
                    await Task.Delay(60, ctx.Ct);
                    await Task.WhenAny(changed, Task.Delay(440, ctx.Ct)); // wake as soon as the app reports a change
                }
            }));

        r.Add(new ToolDef("launch_app",
            "Open ANY installed app by its name (Telegram, Word, Chrome, Calculator, Spotify, Settings…), found through the Start menu. Then call wait_for_window with part of its title. Prefer this over open_item for apps.",
            Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]}"""),
            a => "Dastur ochilmoqda: " + a.Str("name", false, 40),
            async (a, ctx) =>
            {
                var name = a.Str("name", true, 60).Trim();
                if (!Regex.IsMatch(name, @"^[\p{L}\p{N} .+&_\-]{1,60}$")) throw new ToolException("The app name has characters that are not allowed. Give just the name, e.g. 'Telegram'.");
                if (name.Equals("eychi", StringComparison.OrdinalIgnoreCase) || name.Equals("ichi", StringComparison.OrdinalIgnoreCase) || name.Equals("eyci", StringComparison.OrdinalIgnoreCase))
                {
                    var h = _ui != null ? await _ui.InvokeAsync(() => ShowOwnWindow?.Invoke() ?? IntPtr.Zero) : IntPtr.Zero;
                    if (h != IntPtr.Zero) { ShowedApp = true; return "OK. Eychi is already open and is now in front."; }
                }
                var apps = await FindApps(name, ctx.Ct);
                if (apps.Count == 0) throw new ToolException($"No installed app matches '{name}'. Try another spelling, open_item for a website or file, or run_powershell to search.");
                var best = apps[0];
                if (!Regex.IsMatch(best.Id, @"^[\w.!\-\\{}() :/]+$")) throw new ToolException("That app has an unusual launch id; open it another way.");
                await ctx.Ask(new ApprovalRequest("Eychi dastur ochmoqchi", best.Name));
                var open = AppWindow(name);
                if (open.h != IntPtr.Zero)
                {
                    _target = open.h;
                    await Task.Run(() => Bring(open.h), ctx.Ct);
                    ctx.Log?.Write("window", open.title);
                    return $"OK. «{best.Name}» was already open and is now in front: {Arg.Cut(open.title, 100)}.";
                }
                Tag("Ochilmoqda: " + Arg.Cut(best.Name, 30));
                ShowedApp = true;
                Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + best.Id) { UseShellExecute = true });
                ctx.Log?.Write("launch", best.Name);
                return $"OK. Launched «{best.Name}»." + (apps.Count > 1 ? " Other matches: " + string.Join(", ", apps.Where(x => x.Id != best.Id).Select(x => x.Name)) + "." : "") + " Now call wait_for_window with part of its title.";
            }));
    }
}
