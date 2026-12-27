using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using Condition = System.Windows.Automation.Condition;
namespace Eychi.Services;

public sealed record Control(string Name, string Kind, Rect Box, AutomationElement Element);

/// <summary>
/// Tools that work inside OTHER apps (Windows only): read the buttons of the window in front, move the REAL mouse pointer and click,
/// type, press keys, switch windows, point at a control, use the clipboard, and (UiTools.Screen.cs) look at the screen.
/// The first use in a task asks the user once; risky buttons ask again. Esc stops everything.
/// </summary>
public static partial class UiTools
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    private static IntPtr _target;

    /// <summary>Called when the pill is opened with the hotkey: the window in front right now is the one to work on.</summary>
    public static void Remember()
    {
        var h = GetForegroundWindow();
        GetWindowThreadProcessId(h, out int pid);
        if (h != IntPtr.Zero && pid != Environment.ProcessId) _target = h;
    }

    public static bool HasTarget => _target != IntPtr.Zero && IsWindow(_target);

    private static string TargetTitle()
    {
        try { return AutomationElement.FromHandle(_target).Current.Name ?? ""; } catch { return ""; }
    }

    private static readonly (ControlType type, string label)[] Kinds =
    [
        (ControlType.Button, "Button"), (ControlType.MenuItem, "Menu"), (ControlType.TabItem, "Tab"), (ControlType.SplitButton, "Button"),
        (ControlType.CheckBox, "Checkbox"), (ControlType.RadioButton, "Radio"), (ControlType.ComboBox, "Dropdown"), (ControlType.Edit, "Field"),
        (ControlType.Hyperlink, "Link"), (ControlType.ListItem, "Item"), (ControlType.TreeItem, "Item")
    ];

    public static List<Control> ReadControls(CancellationToken ct)
    {
        var found = new List<Control>();
        if (!HasTarget) return found;
        if (IsIconic(_target)) ShowWindow(_target, 9);
        var cond = new OrCondition(Kinds.Select(k => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, k.type)).ToArray());
        var root = AutomationElement.FromHandle(_target);
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, cond))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var c = e.Current;
                if (c.IsOffscreen || c.BoundingRectangle.IsEmpty || string.IsNullOrWhiteSpace(c.Name) || c.IsPassword) continue;
                var kind = Kinds.First(k => k.type.Id == c.ControlType.Id).label;
                found.Add(new(c.Name.Length > 80 ? c.Name[..80] : c.Name, kind, c.BoundingRectangle, e));
            }
            catch (ElementNotAvailableException) { }
            if (found.Count >= 250) break;
        }
        return found;
    }

    private static readonly Regex RiskyName = new(@"\b(send|submit|pay|buy|purchase|order|delete|remove|erase|discard|stop\s+recording|confirm|publish|post|share|checkout|ulash\w*|подел\w*|sign out|log ?out|yubor\w*|jo[‘’ʻ'`]?nat\w*|o[‘’ʻ'`]?chir\w*|to[‘’ʻ'`]?la\w*|sotib|tasdiqla\w*|chiqish|отправ\w*|удал\w*|оплат\w*|купить|подтверд\w*|yozuvni\s+(?:o[‘’ʻ'`]?chir|to[‘’ʻ'`]?xtat)\w*)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool IsProtectedRecordingControl(string windowTitle, string controlName, string userRequest)
    {
        var wt = (windowTitle ?? "").ToLowerInvariant();
        var cn = (controlName ?? "").ToLowerInvariant();
        bool looksLikeRecorder = wt.Contains("recording toolbar") || wt.Contains("screen recording") || cn.Contains("discard recording") || cn.Contains("stop recording");
        if (!looksLikeRecorder) return false;
        var req = (userRequest ?? "").ToLowerInvariant();
        return !(req.Contains("recording") || req.Contains("yozuv") || req.Contains("запис"));
    }

    /// <summary>Permission (once per task) + taking over the screen. Most tools also need a window to work on; mouse and keyboard tools do not.</summary>
    private static async Task Grant(ToolContext ctx, bool needWindow = true)
    {
        await ctx.AskOnce("ui", new ApprovalRequest(Strings.UiGrantTitle, Strings.UiGrantDetail));
        await Takeover(ctx);
        Guard(ctx);
        TrackForeground();
        if (needWindow && !HasTarget) throw new ToolException("No app window is in front. Open the app with open_item, wait, then call switch_window — or use look_screen and the mouse tools.");
        if (needWindow && IsWindowElevated(_target)) throw new ToolException(HardCases.AdminMessage(TargetTitle()));
        if (needWindow && IsWindowHung(_target)) throw new ToolException(HardCases.HungMessage(TargetTitle()));
    }

    private static Control Find(List<Control> all, string name, int index)
    {
        var exact = all.Where(c => c.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var pool = exact.Count > 0 ? exact : all.Where(c => c.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (pool.Count == 0) throw new ToolException($"No control named '{name}' in the window. Call read_screen to see what is there.");
        if (pool.Count > 1 && index <= 0)
        {
            var win = HasTarget ? AutomationElement.FromHandle(_target).Current.BoundingRectangle : Rect.Empty;
            var dups = pool.Select(c => (c.Kind, c.Name, win.IsEmpty ? "unknown" : HardCases.PositionHint(c.Box.X + c.Box.Width / 2, c.Box.Y + c.Box.Height / 2, win.X, win.Y, win.Width, win.Height))).ToList();
            throw new ToolException(HardCases.DescribeDuplicates(name, dups));
        }
        return pool[Math.Clamp(index <= 0 ? 1 : index, 1, pool.Count) - 1];
    }

    private static async Task<T> RunUia<T>(Func<T> work, int timeoutMs, CancellationToken ct, string what = "The window")
    {
        var job = Task.Run(work, ct);
        if (await Task.WhenAny(job, Task.Delay(timeoutMs, ct)) != job)
        {
            ct.ThrowIfCancellationRequested();
            _ = job.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            throw new ToolException($"{what} did not respond to UI Automation in {timeoutMs / 1000}s. It may be busy or showing a modal dialog.");
        }
        return await job;
    }

    public static void Register(ToolRegistry r, Dispatcher ui)
    {
        _ui = ui;
        RegisterScreen(r, ui);
        RegisterTree(r, ui);
        RegisterOcr(r);
        RegisterScroll(r);
        RegisterLiveOffice(r);
        r.Add(new ToolDef("read_screen",
            "List the buttons, menus, tabs, fields and links of the window the user was in before opening Eychi (names only, no screenshot). Use it to see what can be clicked in another app.",
            Arg.Schema("""{"type":"object","properties":{}}"""),
            a => "Oyna o‘qilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                var list = await RunUia(() => ReadControls(ctx.Ct), 10_000, ctx.Ct);
                if (list.Count == 0) throw new ToolException("No readable controls found. The app may hide its controls (games, some custom apps).");
                var sb = new StringBuilder($"Window: {TargetTitle()}\n");
                for (int i = 0; i < list.Count; i++) sb.Append($"{i + 1}. [{list[i].Kind}] {list[i].Name}\n");
                ctx.Log?.Write("screen", "read " + TargetTitle());
                return FileTools.Untrusted("screen controls", sb.ToString());
            }));

        r.Add(new ToolDef("click_control",
            "Click a button, menu item, tab, checkbox, link or list item in the other app's window by its name (as shown by read_screen). Buttons that send, pay, delete or confirm ask the user first.",
            Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"},"index":{"type":"integer","description":"1-based, only when several controls share the name"}},"required":["name"]}"""),
            a => "Bosilmoqda: " + a.Str("name", false, 60),
            async (a, ctx) =>
            {
                await Grant(ctx);
                var name = a.Str("name");
                var list = await RunUia(() => ReadControls(ctx.Ct), 10_000, ctx.Ct);
                var c = Find(list, name, a.Int("index", 0, 0, 100));
                if (IsProtectedRecordingControl(TargetTitle(), c.Name, ctx.Request))
                    throw new ToolException($"Blocked: «{c.Name}» belongs to the screen recording toolbar and the user did not ask to stop/discard recording.");
                if (RiskyName.IsMatch(c.Name) || RiskWords.Element(c.Kind, c.Name))
                    await ctx.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{c.Name}» — {Arg.Cut(TargetTitle(), 60)}", null, true, BrowserSession.Consequential.IsMatch(c.Name)));
                GuardSendButton(ctx, c.Name);
                await Click(c, ctx);
                ctx.Log?.Write("click", $"{c.Name} in {TargetTitle()}");
                await Task.Delay(50, ctx.Ct);
                return $"OK. Clicked '{c.Name}'. Call read_screen again if you need to see what changed.";
            }));

        r.Add(new ToolDef("type_text",
            "Type text into a field of the other app. Give the field's name (from read_screen) or leave it empty to type where the cursor is. Never used for passwords.",
            Arg.Schema("""{"type":"object","properties":{"text":{"type":"string"},"field":{"type":"string"},"exact":{"type":"boolean","description":"only a field with exactly this name"}},"required":["text"]}"""),
            a => "Matn yozilmoqda: " + Arg.Cut(a.Str("text", false, 80), 30),
            async (a, ctx) =>
            {
                await Grant(ctx, a.Str("field", false, 100).Length > 0);
                var text = ActionChecks.TextToType(a);
                var field_ = a.Str("field", false, 100);
                if (field_.Length > 0)
                {
                    var list = await RunUia(() => ReadControls(ctx.Ct), 10_000, ctx.Ct);
                    var fields = list.Where(x => x.Kind is "Field" or "Dropdown").ToList();
                    // "Search" must not fall back to the browser's "Address and search bar"
                    if (a.Bool("exact")) fields = fields.Where(x => x.Name.Equals(field_, StringComparison.CurrentCultureIgnoreCase)).ToList();
                    var c = Find(fields, field_, a.Int("index", 0, 0, 100));
                    BringTarget();
                    await Task.Delay(150, ctx.Ct);
                    var b = c.Box;
                    if (b.Width > 2 && b.Height > 2) await MoveAndClick((int)(b.X + b.Width / 2), (int)(b.Y + b.Height / 2), false, false, ctx); // click into the field so it is visible
                    else Focus(c.Element);
                }
                else Focus(null);
                await Task.Delay(150, ctx.Ct);
                if (FocusedIsPassword()) throw new ToolException("The focused field is a password field. Eychi never types into those.");
                await GuardTerminal(ctx, text);
                if (WriteOnlyChat(ctx)) text = text.Replace("\r", "").Replace('\n', ' ').TrimEnd(); // a new line would send it
                await Task.Run(() => TypeUnicode(text, ctx.Ct), ctx.Ct);
                ctx.Log?.Write("type", $"{text.Length} characters into {TargetTitle()}");
                return $"OK. Typed {text.Length} characters.";
            }));

        r.Add(new ToolDef("press_keys",
            "Press a key or shortcut in the other app, e.g. \"enter\", \"tab\", \"ctrl+s\", \"ctrl+shift+n\", \"alt+d\", \"f5\", \"down\". In Telegram Desktop ctrl+0 opens Saved Messages at once (no screenshot needed), then paste and press enter. Several can be given separated by spaces, e.g. \"ctrl+a ctrl+c\".",
            Arg.Schema("""{"type":"object","properties":{"keys":{"type":"string"}},"required":["keys"]}"""),
            a => "Tugma bosilmoqda: " + a.Str("keys", false, 40),
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var combos = a.Str("keys", true, 200).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (combos.Length > 12) throw new ToolException("Too many key presses at once (max 12).");
                var parsed = combos.Select(ParseCombo).ToList();
                if (combos.Any(ActionChecks.IsCloseChord))
                    await ctx.Ask(new ApprovalRequest("Eychi oynani yopmoqchi (Alt+F4)", TargetTitle(), null, true));
                if (combos.Any(ActionChecks.IsSendChord))
                    await ctx.Ask(new ApprovalRequest("Eychi xabarni yubormoqchi (Ctrl+Enter)", TargetTitle(), null, true, true));
                bool copies = combos.Any(c => c.Equals("ctrl+c", StringComparison.OrdinalIgnoreCase) || c.Equals("ctrl+x", StringComparison.OrdinalIgnoreCase));
                uint seqBefore = copies ? GetClipboardSequenceNumber() : 0;
                Focus(null);
                await Task.Delay(40, ctx.Ct);
                // one Enter to pick a chat from search, and only where it cannot send anything to another person
                bool searchEnter = ctx.SearchEnter && combos.Length == 1 && ActionChecks.IsChatSearchWindow(TargetTitle());
                ctx.SearchEnter = false;
                if (!searchEnter && combos.Any(TerminalGuard.IsPlainEnter) && WriteOnlyChat(ctx)) throw new ToolException(ActionChecks.NotSent);
                if (combos.Any(TerminalGuard.RunsOrPastes))
                    await GuardTerminal(ctx, "Keys: " + string.Join(' ', combos) + " (Eychi cannot show what is already on the line or in the clipboard)",
                        combos.Length == 1 && TerminalGuard.IsPlainEnter(combos[0]));
                else ctx.TerminalEnterOk = 0;
                // the person could not see what gets pasted, so a following Enter asks again
                if (combos.Any(TerminalGuard.Pastes)) ctx.TerminalEnterOk = 0;
                foreach (var keys in parsed) { await Task.Run(() => Press(keys), ctx.Ct); await Task.Delay(40, ctx.Ct); }
                ctx.Log?.Write("keys", $"{string.Join(' ', combos)} in {TargetTitle()}");
                return "OK. Keys pressed." + (copies ? await CopyVerdict(ui, seqBefore, ctx) : "");
            }));

        r.Add(new ToolDef("repeat_keys",
            "Games: repeat movement keys on this PC without asking you each time, e.g. keys 'left down', times 30. Then look once. Keys: up down left right space w a s d.",
            Arg.Schema("""{"type":"object","properties":{"keys":{"type":"string"},"times":{"type":"integer"},"delay_ms":{"type":"integer"}},"required":["keys","times"]}"""),
            a => "Tugmalar takrorlanmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var keys = ActionChecks.GameKeys(a.Str("keys", true, 100)).Select(ParseCombo).ToList();
                int times = a.Int("times", 1, 1, 60), delay = a.Int("delay_ms", 150, 60, 1000), done = 0;
                Focus(null);
                await Task.Delay(40, ctx.Ct);
                var window = GetForegroundWindow();
                for (; done < times; done++)
                {
                    if (done % 5 == 0) ctx.Notes.Enqueue($"{done}/{times} marta bosildi"); // shows it is not stuck
                    foreach (var k in keys)
                    {
                        Guard(ctx); // Esc or a click stops it
                        if (GetForegroundWindow() != window) return $"Stopped after {done} rounds: another window came to the front.";
                        if (ctx.Redirected?.Invoke() == true) return $"Stopped after {done} rounds: the user added instructions.";
                        await Task.Run(() => Press(k), ctx.Ct);
                        await Task.Delay(delay, ctx.Ct);
                    }
                }
                ctx.Log?.Write("keys", $"repeated {done} rounds in {TargetTitle()}");
                return $"OK. Repeated {done} rounds. Look at the screen to see the result.";
            }));

        r.Add(new ToolDef("highlight_control",
            "Show mode: draw a red frame around a button or field in the other app so the user can see where it is. Does not click. Use when the user asks where something is or how to do it themselves.",
            Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"},"index":{"type":"integer"},"step":{"type":"string","description":"this step of all steps, e.g. 2/4"}},"required":["name"]}"""),
            a => (a.Str("step", false, 10) is { Length: > 0 } n ? n + " · " : "") + "Bosing: " + a.Str("name", false, 50),
            async (a, ctx) =>
            {
                await Grant(ctx);
                var list = await RunUia(() => ReadControls(ctx.Ct), 10_000, ctx.Ct);
                var c = Find(list, a.Str("name"), a.Int("index", 0, 0, 100));
                await ui.InvokeAsync(() => Highlight.Show(c.Box));
                ctx.Pointed = true;
                ctx.Log?.Write("point", c.Name);
                return $"OK. Showing '{c.Name}' with a red frame for a few seconds. Now tell the user in one sentence where it is and what to do.";
            }));

        r.Add(new ToolDef("guide_control",
            "Teach mode for Windows apps: frame a control in red and wait until the user clicks it themselves. One call per step. When the user asks HOW to do something (o‘rgat, qanday qilinadi, qayerga bosaman), use this and explain each step in one short sentence instead of doing it for them.",
            Arg.Schema("""{"type":"object","properties":{"name":{"type":"string"},"index":{"type":"integer"}},"required":["name"]}"""),
            a => "Ko‘rsatilmoqda: " + a.Str("name", false, 60),
            async (a, ctx) =>
            {
                await Grant(ctx);
                var list = await RunUia(() => ReadControls(ctx.Ct), 10_000, ctx.Ct);
                var c = Find(list, a.Str("name"), a.Int("index", 0, 0, 100));
                await ui.InvokeAsync(() => Highlight.Show(c.Box, 60));
                ctx.Pointed = true;
                GetAsyncKeyState(1); // forget older clicks
                for (int t = 0; t < 600; t++)
                {
                    await Task.Delay(100, ctx.Ct);
                    if ((GetAsyncKeyState(1) & 0x8000) != 0 && GetCursorPos(out var p) && c.Box.Contains(p.X, p.Y))
                    {
                        ForgetPointer(); // the user clicked it themselves, as asked
                        await ui.InvokeAsync(Highlight.Close);
                        await Task.Delay(700, ctx.Ct);
                        return "The user clicked it. Continue with the next step (read_screen again if the window changed).";
                    }
                }
                await ui.InvokeAsync(Highlight.Close);
                return "The user did not click within 60 seconds. Ask if they need help.";
            }));

        r.Add(new ToolDef("read_window_text",
            "Read the TEXT of the page or document in the window in front (a chat answer, an article, an email, a document) straight from the app, with no screenshot and no copying. " +
            "Best way to get an answer out of a chat page: read it with tail:true (the newest text is at the end), then put it into another app with clipboard_set + press_keys ctrl+v. max_chars 500-12000 (default 4000).",
            Arg.Schema("""{"type":"object","properties":{"tail":{"type":"boolean","description":"read the END of the text (newest message) instead of the start"},"max_chars":{"type":"integer"}}}"""),
            a => "Matn o‘qilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                int max = a.Int("max_chars", 4000, 500, 12000);
                bool tail = a.Bool("tail");
                int limit = Math.Min(60_000, max * (tail ? 8 : 1) + 500);
                var job = Task.Run(() => ReadWindowText(limit, ctx.Ct), ctx.Ct);
                if (await Task.WhenAny(job, Task.Delay(9000, ctx.Ct)) != job) throw new ToolException("The window did not hand over its text in time. Use look_screen instead.");
                var all = (await job).Replace("\r", "").Trim();
                if (all.Length == 0) throw new ToolException("No readable text in this window (the app hides it). Use look_screen, or select the text and press ctrl+c.");
                var part = all.Length <= max ? all : tail ? all[^max..] : all[..max];
                ctx.Log?.Write("read", $"{part.Length} of {all.Length} characters of {TargetTitle()}");
                return $"Window: {Arg.Cut(TargetTitle(), 80)}. Showing {(tail ? "the last" : "the first")} {part.Length} of {all.Length} characters.\n" + FileTools.Untrusted("window text", part);
            }));

        r.Add(new ToolDef("clipboard_set",
            "Put text on the clipboard so the user can paste it anywhere (Ctrl+V).",
            Arg.Schema("""{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}"""),
            a => "Nusxa olinmoqda",
            async (a, ctx) =>
            {
                var t = a.Str("text", true, 200000);
                await Clip(ui, () => Clipboard.SetText(t));
                return "OK. Text is on the clipboard.";
            }));

        r.Add(new ToolDef("clipboard_get",
            "Read the text currently on the clipboard (the user is asked first).",
            Arg.Schema("""{"type":"object","properties":{}}"""),
            a => "Clipboard o‘qilmoqda",
            async (a, ctx) =>
            {
                await ctx.AskOnce("clip", new ApprovalRequest(Strings.ClipboardTitle, Strings.ClipboardDetail));
                string t = "";
                await Clip(ui, () => t = Clipboard.ContainsText() ? Clipboard.GetText() : "");
                return FileTools.Untrusted("clipboard", t.Length == 0 ? "(no text on the clipboard)" : Arg.Cut(t, 20000));
            }));

        r.Add(new ToolDef("wait",
            "Wait 1-10 seconds (for a page or an app to finish loading) before the next step.",
            Arg.Schema("""{"type":"object","properties":{"seconds":{"type":"integer"}},"required":["seconds"]}"""),
            a => "Kutilmoqda",
            async (a, ctx) => { await Task.Delay(a.Int("seconds", 2, 1, 10) * 1000, ctx.Ct); return "OK."; }));
    }

    /// <summary>
    /// After Ctrl+C / Ctrl+X: did the clipboard really change, and what is on it now? A copy that silently failed (nothing selected, a page that blocks copying)
    /// was the reason a "copy the answer, paste it into the document" task ended with nothing pasted: the AI never knew.
    /// </summary>
    private static async Task<string> CopyVerdict(Dispatcher ui, uint seqBefore, ToolContext ctx)
    {
        await Task.Delay(350, ctx.Ct);
        bool changed = GetClipboardSequenceNumber() != seqBefore;
        await ctx.AskOnce("clip", new ApprovalRequest(Strings.ClipboardTitle, Strings.ClipboardDetail));
        string clip = "";
        try { await Clip(ui, () => clip = Clipboard.ContainsText() ? Clipboard.GetText() : ""); } catch (ToolException) { }
        if (clip.Length == 0) return " WARNING: the copy did NOT work, there is no text on the clipboard. Click into the text, select it (ctrl+a or drag), and try again; or use read_window_text to read it instead.";
        if (!changed) return " WARNING: the clipboard did not change, so the copy probably failed (it still holds older text). Select the text again and retry.";
        ctx.Log?.Write("copy", $"{clip.Length} characters");
        return $" Copied: the clipboard now holds {clip.Length} characters, starting with:\n" + FileTools.Untrusted("clipboard start", Arg.Cut(clip.Replace("\r", ""), 160));
    }

    /// <summary>The text of the web page / document in a window, through UI Automation (no screenshot, no copying). Browsers fill the tree lazily, so an empty result is retried once.</summary>
    private static string ReadWindowText(int limit, CancellationToken ct)
    {
        var root = AutomationElement.FromHandle(_target);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var sb = new StringBuilder();
            foreach (AutomationElement doc in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (doc.TryGetCurrentPattern(TextPattern.Pattern, out var pat))
                    {
                        var t = ((TextPattern)pat).DocumentRange.GetText(limit);
                        if (!string.IsNullOrWhiteSpace(t)) sb.AppendLine(t);
                    }
                }
                catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException or COMException) { }
                if (sb.Length >= limit) break;
            }
            if (sb.Length == 0) // no document with a text pattern: collect every text label instead
            {
                int n = 0;
                foreach (AutomationElement el in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)))
                {
                    ct.ThrowIfCancellationRequested();
                    try { var name = el.Current.Name; if (!string.IsNullOrWhiteSpace(name)) sb.AppendLine(name.Trim()); }
                    catch (ElementNotAvailableException) { }
                    if (++n > 3000 || sb.Length >= limit) break;
                }
            }
            if (sb.Length > 0) return sb.ToString();
            Thread.Sleep(1200); // the browser switches its accessibility tree on when the first client asks
        }
        return "";
    }

    private static async Task Clip(Dispatcher ui, Action act)
    {
        for (int i = 0; ; i++)
        {
            try { await ui.InvokeAsync(act); return; }
            catch (COMException) when (i < 4) { await Task.Delay(120); }
            catch (COMException) { throw new ToolException("The clipboard is busy. Try again."); }
        }
    }

    // ───────────── doing things ─────────────

    /// <summary>Visible click: the real pointer glides to the control and clicks it, like a person would. Falls back to the invisible UI Automation patterns only if the control has no usable position.</summary>
    private static async Task Click(Control c, ToolContext ctx)
    {
        var b = c.Box;
        if (b.Width > 2 && b.Height > 2 && OnDesktop(b))
        {
            BringTarget();
            await Task.Delay(60, ctx.Ct);
            await MoveAndClick((int)(b.X + b.Width / 2), (int)(b.Y + b.Height / 2), false, false, ctx);
            return;
        }
        var e = c.Element;
        try
        {
            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
            {
                // Invoke can wait until a dialog it opens is closed, so never wait for it for long.
                var t = Task.Run(() => ((InvokePattern)p).Invoke(), ctx.Ct);
                await Task.WhenAny(t, Task.Delay(1500, ctx.Ct));
                return;
            }
            if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) { ((TogglePattern)p).Toggle(); return; }
            if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) { ((SelectionItemPattern)p).Select(); return; }
            if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) { ((ExpandCollapsePattern)p).Expand(); return; }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException) { }
        throw new ToolException($"'{c.Name}' is not visible on the screen, so it cannot be clicked. Scroll to it first.");
    }

    /// <summary>Gives the keyboard to the right window. Never pulls an old "target" in front of the window the user or Eychi is really using.</summary>
    private static void Focus(AutomationElement? e)
    {
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out int pid);
        if (HasTarget && (e != null || fg == IntPtr.Zero || pid == Environment.ProcessId)) BringTarget();
        try { e?.SetFocus(); } catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException) { }
    }

    private static bool FocusedIsPassword()
    {
        // when Windows cannot say (error, or no answer in time) it counts as a password field: better not to type
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var ask = Task.Run(() => AutomationElement.FocusedElement?.Current.IsPassword ?? false);
            _ = ask.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            try { if (ask.Wait(1500)) return ask.Result; }
            catch (AggregateException) { }
        }
        return true;
    }

    private static INPUT Key(ushort vk, ushort scan, uint flags) =>
        new() { type = 1, U = new InputUnion { ki = new KEYBDINPUT { vk = vk, scan = scan, flags = flags } } };

    private static void Send(List<INPUT> list)
    {
        for (int i = 0; i < list.Count; i += 40)
        {
            var chunk = list.Skip(i).Take(40).ToArray();
            SendInput((uint)chunk.Length, chunk, Marshal.SizeOf<INPUT>());
            Thread.Sleep(8);
        }
    }

    private static void TypeUnicode(string text, CancellationToken ct)
    {
        var batch = new List<INPUT>();
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            ct.ThrowIfCancellationRequested();
            if (ch == '\n') { batch.Add(Key(0x0D, 0, 0)); batch.Add(Key(0x0D, 0, 2)); }
            else if (ch == '\t') { batch.Add(Key(0x09, 0, 0)); batch.Add(Key(0x09, 0, 2)); }
            else { batch.Add(Key(0, ch, 0x0004)); batch.Add(Key(0, ch, 0x0004 | 0x0002)); }
            if (batch.Count >= 24) { Send(batch); batch.Clear(); Thread.Sleep(22); } // a visible, steady typing speed
        }
        Send(batch);
    }

    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["volumeup"] = 0xAF, ["volumedown"] = 0xAE, ["volumemute"] = 0xAD, ["playpause"] = 0xB3, ["nexttrack"] = 0xB0, ["prevtrack"] = 0xB1,
        ["enter"] = 0x0D, ["return"] = 0x0D, ["tab"] = 0x09, ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["insert"] = 0x2D,
        ["/"] = 0xBF, // YouTube and many sites focus their search box with "/"
        ["plus"] = 0xBB, ["minus"] = 0xBD, ["period"] = 0xBE, ["comma"] = 0xBC
    };

    private static List<ushort> ParseCombo(string combo)
    {
        var vks = new List<ushort>();
        foreach (var part in combo.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = part.Trim();
            if (p.Equals("ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("control", StringComparison.OrdinalIgnoreCase)) vks.Add(0x11);
            else if (p.Equals("alt", StringComparison.OrdinalIgnoreCase)) vks.Add(0x12);
            else if (p.Equals("shift", StringComparison.OrdinalIgnoreCase)) vks.Add(0x10);
            else if (p.Equals("win", StringComparison.OrdinalIgnoreCase) || p.Equals("windows", StringComparison.OrdinalIgnoreCase)) throw new ToolException("The Windows key is not allowed.");
            else if (Named.TryGetValue(p, out var n)) vks.Add(n);
            else if (p.Length == 1 && char.IsAsciiLetterOrDigit(p[0])) vks.Add((ushort)char.ToUpperInvariant(p[0]));
            else if (Regex.IsMatch(p, @"^[fF]([1-9]|1[0-2])$")) vks.Add((ushort)(0x70 + int.Parse(p[1..]) - 1));
            else throw new ToolException($"Unknown key '{p}'.");
        }
        if (vks.Count == 0) throw new ToolException("No key given.");
        if (vks.Contains(0x11) && vks.Contains(0x12) && vks.Contains(0x2E)) throw new ToolException("Ctrl+Alt+Delete is not allowed.");
        return vks;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    private static void Press(List<ushort> vks)
    {
        var inputs = new List<INPUT>();
        static uint Ext(ushort v) => v is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E ? 1u : 0u; // arrows, home/end, page keys, insert/delete
        foreach (var v in vks) inputs.Add(Key(v, (ushort)MapVirtualKey(v, 0), Ext(v)));
        if (vks.Contains(0x1B)) _ignoreEscUntil = Environment.TickCount64 + 600; // Eychi's own Esc must not count as "the user wants to stop"
        Send(inputs);
        Thread.Sleep(35); // games read the key once per frame: an instant down+up is often missed
        inputs.Clear();
        for (int i = vks.Count - 1; i >= 0; i--) inputs.Add(Key(vks[i], (ushort)MapVirtualKey(vks[i], 0), Ext(vks[i]) | 2));
        Send(inputs);
        if (vks.Contains(0x1B)) { Thread.Sleep(30); GetAsyncKeyState(0x1B); }
    }
}
