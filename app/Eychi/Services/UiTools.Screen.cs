using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
namespace Eychi.Services;

/// <summary>
/// Visible computer control: Eychi looks at the screen (look_screen, with zoom), moves the REAL mouse pointer like a hand (Fitts's-law timing, minimum-jerk speed,
/// a little overshoot), snaps to the real button under the point, clicks, scrolls, drags, types, switches windows - and every action hands back a fresh screenshot.
/// While it works Eychi's windows step aside, AgentOverlay draws its pointer, name tag, ripples and edge glow, and the user can stop it with Esc or by grabbing the mouse.
/// </summary>
public static partial class UiTools
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetExStyleOf(IntPtr h, int index);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    private static Dispatcher? _ui;
    private static bool _took;
    private static long _ignoreEscUntil;
    private static (int X, int Y)? _left; // where Eychi last put the pointer; null = not placed yet, or the user was expected to move it

    public static void ForgetPointer() => _left = null;

    /// <summary>4 seconds to press Esc before a risky action that needs no approval.</summary>
    public static async Task<bool> CountdownAsync(ApprovalRequest r, CancellationToken ct)
    {
        void Show(string? text) => _ui?.InvokeAsync(() => Island.Task(text));
        GetAsyncKeyState(0x1B); // forget older presses
        try
        {
            for (int i = 0; i < 40; i++)
            {
                if (i % 10 == 0) Show($"{4 - i / 10}… Esc = bekor qilish: {Arg.Cut(r.Detail, 60)}");
                if (!OwnEsc && (GetAsyncKeyState(0x1B) & 0x8001) != 0) return false;
                await Task.Delay(100, ct);
            }
            return true;
        }
        finally { Show(_took ? Strings.ControlBannerText : null); }
    }

    /// <summary>A rectangle of the desktop in physical pixels: the part the AI last saw (0-1000 coordinates refer to it).</summary>
    private readonly record struct View(int X, int Y, int W, int H);
    private static View _view;

    /// <summary>The whole desktop, every monitor (it can start at a negative X or Y).</summary>
    private static View Desktop()
    {
        int w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        return w > 0 && h > 0 ? new View(GetSystemMetrics(76), GetSystemMetrics(77), w, h) : new View(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
    }
    [StructLayout(LayoutKind.Sequential)] private struct WindowRect { public int Left, Top, Right, Bottom; }
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmWindowBounds(IntPtr h, int attr, out WindowRect value, int size);

    /// <summary>Set by the app: put Eychi's own window on screen and return its handle (zero = there is none).</summary>
    public static Func<IntPtr>? ShowOwnWindow { get; set; }

    /// <summary>A picture of one window, which is brought to the front first. Never saves a picture of something else.</summary>
    private static async Task<string> ShootWindow(string want, ToolContext ctx, Dispatcher ui)
    {
        await ui.InvokeAsync(() => { Highlight.Close(); ControlBanner.Close(); });
        try
        {
            IntPtr h;
            if (want.Equals("eychi", StringComparison.OrdinalIgnoreCase))
                h = await ui.InvokeAsync(() => ShowOwnWindow?.Invoke() ?? IntPtr.Zero);
            else
                h = TopWindows().FirstOrDefault(w => WindowIs(w, want)).h;
            if (h == IntPtr.Zero) throw new ToolException($"No open window matches '{want}', so no screenshot was taken. Use list_windows to see the names.");
            Bring(h);
            await Task.Delay(700, ctx.Ct); // restore and fade-in animations
            if (GetForegroundWindow() != h) throw new ToolException($"Could not bring '{want}' to the front, so no screenshot was taken.");
            if (DwmWindowBounds(h, 9, out var r, 16) != 0) throw new ToolException("Windows did not give the window's size, so no screenshot was taken.");
            var d = Desktop();
            int x = Math.Max(r.Left, d.X), y = Math.Max(r.Top, d.Y);
            int width = Math.Min(r.Right, d.X + d.W) - x, height = Math.Min(r.Bottom, d.Y + d.H) - y;
            if (width < 8 || height < 8) throw new ToolException("The window is off the screen, so no screenshot was taken.");
            var folder = Path.Combine(Paths.UserProfile, "Pictures", "Eychi");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            using var shot = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(x, y, 0, 0, shot.Size);
            shot.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            var copied = await ui.InvokeAsync(() =>
            {
                try { System.Windows.Forms.Clipboard.SetImage(shot); return true; }
                catch (ExternalException) { return false; } // another program holds the clipboard
            });
            ctx.LastOutput = file;
            return $"OK. Saved a picture of the window '{want}' only: {file}" + (copied ? "; it is also on the clipboard." : ". It could not be put on the clipboard.");
        }
        finally { await ui.InvokeAsync(() => ControlBanner.Show()); }
    }

    private static bool OnDesktop(Rect b) { var d = Desktop(); return b.Right > d.X && b.Bottom > d.Y && b.Left < d.X + d.W && b.Top < d.Y + d.H; }

    /// <summary>Set by the app: step Eychi's own windows aside / bring them back.</summary>
    public static Action? OnTakeover { get; set; }
    public static Action? OnRelease { get; set; }
    public static bool Active => _took;
    /// <summary>True when the current task opened an app, file or site, or brought one to the front.</summary>
    public static bool ShowedApp { get; set; }

    // ───────────── taking over / giving back ─────────────

    private static async Task Takeover(ToolContext ctx)
    {
        if (_took) return;
        _took = true;
        MouseWatch.Start();
        MouseWatch.Mouse.Mark();
        timeBeginPeriod(1); // 1 ms timer: a smooth 100+ fps pointer instead of 15 ms steps
        GetAsyncKeyState(0x1B); // forget older Esc presses
        _view = Desktop();
        if (_ui != null)
            await _ui.InvokeAsync(() => { OnTakeover?.Invoke(); ControlBanner.Show(); AgentOverlay.Show(); });
        // Go on as soon as another app is really in front (500 ms at most, for an empty desktop).
        for (int i = 0; i < 25 && !OtherAppInFront(); i++) await Task.Delay(20, ctx.Ct);
        await Task.Delay(60, ctx.Ct);
    }

    /// <summary>Called when the task ends (done, failed or stopped): Eychi's windows come back, the overlay goes.</summary>
    public static void Release()
    {
        if (!_took) return;
        _took = false;
        _left = null;
        timeEndPeriod(1);
        _ui?.InvokeAsync(() => { AgentOverlay.Close(); ControlBanner.Close(); Highlight.Close(); OnRelease?.Invoke(); });
    }

    /// <summary>The window in front (if it is not Eychi's and not the desktop) is the one the window tools work on.</summary>
    private static void TrackForeground()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return;
        GetWindowThreadProcessId(h, out int pid);
        if (pid == Environment.ProcessId) return;
        if (ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return;
        _target = h;
    }

    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(128);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    /// <summary>A real app window (not Eychi, not the desktop or taskbar) is in front.</summary>
    public static bool OtherAppInFront()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out int pid);
        return pid != Environment.ProcessId && ClassOf(h) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    /// <summary>True right after Eychi itself pressed Esc.</summary>
    public static bool OwnEsc => Environment.TickCount64 < _ignoreEscUntil;

    private static long _checkedAt;

    private static void ThrowIfUserClicked(ToolContext ctx)
    {
        if (Interlocked.Read(ref MouseWatch.UserClickAt) <= _checkedAt) return;
        ctx.Log?.Write("stop", "the user clicked while Eychi was working");
        throw new ToolException("STOPPED: the user took the mouse, so Eychi paused. Do not continue; ask the user what they want.");
    }

    /// <summary>Esc ends the task. Eychi's own Esc key presses (to close a menu) do not count.</summary>
    internal static void Guard(ToolContext ctx)
    {
        ctx.Ct.ThrowIfCancellationRequested();
        // Moving the mouse (for example to point at something) only pauses: go on when the hand rests. A click means you took over.
        if (_left is { } at && GetCursorPos(out var here))
        {
            ThrowIfUserClicked(ctx);
            if ((Math.Abs(here.X - at.X) > 150 || Math.Abs(here.Y - at.Y) > 150) && MouseWatch.Mouse.Took(150))
            {
                ctx.Log?.Write("paused", "you are moving the mouse; waiting until it rests");
                for (int still = 0; still < 1500; still += 100)
                {
                    Thread.Sleep(100);
                    ctx.Ct.ThrowIfCancellationRequested();
                    ThrowIfUserClicked(ctx);
                    if ((GetAsyncKeyState(0x1B) & 0x8001) != 0) { ctx.Stop?.Invoke(); ctx.Ct.ThrowIfCancellationRequested(); }
                    if (!GetCursorPos(out var now)) break;
                    if (Math.Abs(now.X - here.X) > 3 || Math.Abs(now.Y - here.Y) > 3) { here = now; still = 0; }
                }
                _left = (here.X, here.Y);
                MouseWatch.Mouse.Mark();
            }
        }
        _checkedAt = Environment.TickCount64;
        if (Environment.TickCount64 < _ignoreEscUntil) { GetAsyncKeyState(0x1B); return; }
        if ((GetAsyncKeyState(0x1B) & 0x8001) != 0)
        {
            ctx.Log?.Write("stop", "Esc pressed while Eychi controlled the screen");
            ctx.Stop?.Invoke();
            ctx.Ct.ThrowIfCancellationRequested();
        }
    }

    // ───────────── windows ─────────────

    private static void Bring(IntPtr h)
    {
        if (!IsWindow(h)) return;
        ShowedApp = true;
        if (IsIconic(h)) ShowWindow(h, 9);
        var fg = GetForegroundWindow();
        uint fgThread = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try
        {
            keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); // a tap on Alt lets SetForegroundWindow through
            BringWindowToTop(h);
            SetForegroundWindow(h);
        }
        finally { if (attached) AttachThreadInput(me, fgThread, false); }
    }

    private static void BringTarget()
    {
        if (HasTarget && GetForegroundWindow() != _target) Bring(_target);
    }

    // Telegram titles its window with the chat's name, so the program name must count too (this cost 15–20 s per task)
    private static bool WindowIs((IntPtr h, string title) w, string want) =>
        w.title.Contains(want, StringComparison.CurrentCultureIgnoreCase) || ProcessOf(w.h).Equals(want, StringComparison.OrdinalIgnoreCase);

    private static List<(IntPtr h, string title)> TopWindows()
    {
        var list = new List<(IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h)) return true;
                if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true; // hidden UWP windows
                var title = new StringBuilder(256);
                if (GetWindowText(h, title, title.Capacity) == 0) return true;
                GetWindowThreadProcessId(h, out int pid);
                if (pid == Environment.ProcessId) return true;
                if (ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
                int ex = GetExStyleOf(h, -20);
                if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return true; // tool windows
                list.Add((h, title.ToString()));
            }
            catch (Exception e) when (e is COMException or ArgumentException) { }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // ───────────── seeing ─────────────

    /// <summary>Screenshot of a part of the desktop, scaled to at most 1280 px on the long side (fewer image tokens = cheaper and faster) (small regions stay sharp: that is what zoom is for).</summary>
    private static (string dataUrl, int w, int h, ScreenFrame frame) Capture(View v)
    {
        try
        {
            using var full = new System.Drawing.Bitmap(v.W, v.H, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(v.X, v.Y, 0, 0, new System.Drawing.Size(v.W, v.H));
            double k = Math.Min(1.0, 1280.0 / Math.Max(v.W, v.H));
            using var small = new System.Drawing.Bitmap(Math.Max(1, (int)(v.W * k)), Math.Max(1, (int)(v.H * k)), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, 0, 0, small.Width, small.Height);
            }
            var jpeg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
            using var parameters = new System.Drawing.Imaging.EncoderParameters(1);
            parameters.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 68L);
            using var ms = new MemoryStream();
            small.Save(ms, jpeg, parameters);
            return ("data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()), v.W, v.H, Signature(small, v));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            throw new ToolException("Ekran rasmini olib bo‘lmadi (ekran qulflangan yoki mavjud emas bo‘lishi mumkin): " + e.Message);
        }
    }

    private static ScreenFrame Signature(System.Drawing.Bitmap picture, View v)
    {
        var rect = new System.Drawing.Rectangle(0, 0, picture.Width, picture.Height);
        var bits = picture.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        try
        {
            var raw = new byte[Math.Abs(bits.Stride) * picture.Height];
            Marshal.Copy(bits.Scan0, raw, 0, raw.Length);
            return ScreenFrame.FromBgr24(raw, picture.Width, picture.Height, Math.Abs(bits.Stride), (v.X, v.Y, v.W, v.H));
        }
        finally { picture.UnlockBits(bits); }
    }

    /// <summary>Captures a region and draws a high-contrast circle around the pointer for voice+screen teaching recordings (Part 21).</summary>
    private static string CaptureWithPointer(View v, int px, int py)
    {
        using var full = new System.Drawing.Bitmap(v.W, v.H, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(v.X, v.Y, 0, 0, new System.Drawing.Size(v.W, v.H));
        double k = Math.Min(1.0, 1280.0 / Math.Max(v.W, v.H));
        int ow = Math.Max(1, (int)(v.W * k)), oh = Math.Max(1, (int)(v.H * k));
        using var small = new System.Drawing.Bitmap(ow, oh, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, 0, 0, ow, oh);
            if (TeachRecording.PointerCircle(px, py, v.X, v.Y, v.W, v.H, ow, oh) is { } c)
            {
                using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(240, 229, 57, 53), 3f);
                g.DrawEllipse(pen, c.Cx - c.Radius, c.Cy - c.Radius, c.Radius * 2, c.Radius * 2);
            }
        }
        var jpeg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
        using var parameters = new System.Drawing.Imaging.EncoderParameters(1);
        parameters.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 68L);
        using var ms = new MemoryStream();
        small.Save(ms, jpeg, parameters);
        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>Takes the screenshot, attaches it for the AI and remembers which part of the desktop it shows.</summary>
    private static async Task<string> Shoot(ToolContext ctx, View v)
    {
        var (url, w, h, frame) = await Task.Run(() => Capture(v), ctx.Ct);
        _view = v;
        if (!ctx.OfferScreenshot(url, frame))
        {
            ctx.Log?.Write("look", $"screen unchanged {v.W}x{v.H}, not sent again");
            return LoopGuard.SameScreen + ", so no new picture is attached. That one is still valid for x,y. If your action should have changed something, it has not (yet).";
        }
        ctx.Log?.Write("look", $"screenshot {v.W}x{v.H}");
        bool zoomed = v != Desktop();
        return zoomed ? $"Zoomed screenshot attached ({v.W}x{v.H} px region). x,y 0-1000 now refer to THIS picture; call look_screen without arguments to see the whole screen again."
                      : $"Screenshot of the whole screen attached ({v.W}x{v.H}). x,y 0-1000 refer to this picture.";
    }

    /// <summary>After an action: wait for the screen to settle and attach a fresh full screenshot, so the AI sees the result without another call.</summary>
    private static async Task<string> AutoLook(JsonElement a, ToolContext ctx, int settleMs = 500)
    {
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("look", out var l) && l.ValueKind == JsonValueKind.False) return " (No screenshot requested.)";
        await WaitForSettle(settleMs, ctx);
        TrackForeground();
        return " " + await Shoot(ctx, Desktop());
    }

    /// <summary>A tiny grayscale picture of the desktop, only to notice that it stopped changing. Costs no AI tokens.</summary>
    private static byte[]? Thumb()
    {
        try
        {
            var v = Desktop();
            using var full = new System.Drawing.Bitmap(v.W, v.H, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(full)) g.CopyFromScreen(v.X, v.Y, 0, 0, full.Size);
            using var small = new System.Drawing.Bitmap(full, 96, 54);
            var rect = new System.Drawing.Rectangle(0, 0, 96, 54);
            var bd = small.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try
            {
                int bytes = Math.Abs(bd.Stride) * 54;
                var raw = new byte[bytes];
                Marshal.Copy(bd.Scan0, raw, 0, bytes);
                var px = new byte[96 * 54];
                for (int y = 0; y < 54; y++)
                {
                    int row = y * bd.Stride;
                    for (int x = 0; x < 96; x++)
                        px[y * 96 + x] = (byte)((raw[row + x * 4] + raw[row + x * 4 + 1] + raw[row + x * 4 + 2]) / 3);
                }
                return px;
            }
            finally { small.UnlockBits(bd); }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException or System.Runtime.InteropServices.ExternalException) { return null; }
    }

    /// <summary>Waits until the screen is quiet. The old fixed wait, doubled, is now only the upper limit for slow apps.</summary>
    private static async Task WaitForSettle(int oldFixedMs, ToolContext ctx)
    {
        WatchTarget();
        int ms = await Task.Run(() => Settle.WaitAsync(Thumb, Math.Max(900, oldFixedMs * 2), ctx.Ct, busy: () => Pulse.Busy()), ctx.Ct);
        ctx.Log?.Write("settle", $"{ms} ms");
    }

    private static void Tag(string text) => _ui?.InvokeAsync(() => AgentOverlay.Say(text));

    private static readonly int[] ClickableTypes =
    [
        ControlType.Button.Id, ControlType.MenuItem.Id, ControlType.TabItem.Id, ControlType.SplitButton.Id, ControlType.CheckBox.Id,
        ControlType.RadioButton.Id, ControlType.ComboBox.Id, ControlType.Edit.Id, ControlType.Hyperlink.Id, ControlType.ListItem.Id, ControlType.TreeItem.Id
    ];

    /// <summary>
    /// What is really under a screen point: its name (so risky buttons can ask first), whether it is a password field, and - if it is a normal
    /// button/tab/link/field of a sensible size - its rectangle, so the click can land in its exact middle even when the AI's guess was a few pixels off.
    /// </summary>
    private static async Task<(string name, bool password, Rect? snap)> ElementAt(int x, int y, CancellationToken ct)
    {
        var job = Task.Run<(string, bool, Rect?)>(() =>
        {
            try
            {
                var c = AutomationElement.FromPoint(new System.Windows.Point(x, y)).Current;
                var r = c.BoundingRectangle;
                bool snappable = ClickableTypes.Contains(c.ControlType.Id) && !c.IsOffscreen && !c.IsPassword
                                 && r.Width >= 6 && r.Height >= 6 && r.Width <= 700 && r.Height <= 160 && r.Contains(x, y);
                return (c.Name ?? "", c.IsPassword, snappable ? r : (Rect?)null);
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { return ("", false, null); }
        }, ct);
        return await Task.WhenAny(job, Task.Delay(1500, ct)) == job ? await job : ("", false, null);
    }

    // ───────────── Windows Snipping overlay ─────────────

    [DllImport("user32.dll", EntryPoint = "GetClipboardSequenceNumber")] private static extern uint ClipboardChange();
    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern IntPtr FrontHandle();
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint FrontProcess(IntPtr window, out uint id);

    /// <summary>Is the snipping overlay in front? (SnippingTool on Windows 11, ScreenClippingHost on Windows 10.)</summary>
    private static bool SnipInFront()
    {
        FrontProcess(FrontHandle(), out var id);
        try { using var p = Process.GetProcessById((int)id); return p.ProcessName is "SnippingTool" or "ScreenClippingHost"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    // ───────────── the real mouse ─────────────

    private static void MouseEvent(uint flags, int data = 0)
    {
        var i = new INPUT { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data) } } };
        SendInput(1, [i], Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Move the pointer like a hand: duration from Fitts's law, minimum-jerk speed, a gentle arc, a little overshoot on long moves (see PointerMotion).
    /// Runs at ~150 frames a second and reports every position to the overlay. Stops if the user grabs the mouse or presses Esc.
    /// </summary>
    private static async Task Glide(int tx, int ty, ToolContext ctx, double targetSize = 40)
    {
        var d = Desktop();
        tx = Math.Clamp(tx, d.X, d.X + d.W - 1); ty = Math.Clamp(ty, d.Y, d.Y + d.H - 1);
        GetCursorPos(out var start);
        MouseWatch.Mouse.Mark();
        AgentOverlay.Pointer(start.X, start.Y);
        double dist = Math.Sqrt(Math.Pow(tx - start.X, 2) + Math.Pow(ty - start.Y, 2));
        int duration = PointerMotion.DurationMs(dist, targetSize);
        if (duration > 0)
        {
            int side = Random.Shared.Next(2) == 0 ? -1 : 1, lastX = start.X, lastY = start.Y, frames = 0;
            var clock = Stopwatch.StartNew();
            while (true)
            {
                Guard(ctx);
                if (frames > 2 && (MouseWatch.Mouse.Watching
                    ? MouseWatch.Mouse.Distance > 80
                    : GetCursorPos(out var now) && (Math.Abs(now.X - lastX) > 60 || Math.Abs(now.Y - lastY) > 60)))
                {
                    ctx.Log?.Write("stop", $"the user moved the mouse (hand {MouseWatch.Mouse.Distance}px)");
                    throw new ToolException("STOPPED: the user took the mouse, so Eychi paused. Do not continue; ask the user what they want.");
                }
                double t = Math.Min(1.0, clock.ElapsedMilliseconds / (double)duration);
                var (fx, fy) = PointerMotion.At(start.X, start.Y, tx, ty, t, side);
                lastX = (int)Math.Round(fx); lastY = (int)Math.Round(fy);
                SetCursorPos(lastX, lastY);
                if (_left == null) _checkedAt = Environment.TickCount64;
                _left = (lastX, lastY);
                AgentOverlay.Pointer(lastX, lastY);
                frames++;
                if (t >= 1.0) break;
                await Task.Delay(6, ctx.Ct);
            }
        }
        SetCursorPos(tx, ty);
        _left = (tx, ty);
        MouseWatch.Mouse.Mark();
        AgentOverlay.Pointer(tx, ty);
    }

    internal static async Task MoveAndClick(int x, int y, bool right, bool dbl, ToolContext ctx, string? label = null, double targetSize = 40)
    {
        if (!string.IsNullOrEmpty(label)) Tag(label);
        await Glide(x, y, ctx, targetSize);
        await Task.Delay(25, ctx.Ct); // just long enough for hover effects
        Guard(ctx);
        _ui?.InvokeAsync(() => AgentOverlay.Ripple(x, y));
        uint down = right ? 0x0008u : 0x0002u, up = right ? 0x0010u : 0x0004u;
        async Task ClickOnce()
        {
            MouseEvent(down);
            try { await Task.Delay(35, ctx.Ct); }
            finally { MouseEvent(up); } // Esc during a click must not leave the button held down
        }
        await ClickOnce();
        if (dbl) { await Task.Delay(90, ctx.Ct); await ClickOnce(); }
    }

    private static double Coord(JsonElement a, string name)
    {
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v))
        {
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return Math.Clamp(d, 0, 1000);
            if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return Math.Clamp(d, 0, 1000);
        }
        throw new ToolException($"Missing '{name}': give x and y from 0 to 1000 on the last screenshot (look_screen first).");
    }

    /// <summary>0-1000 picture coordinates → real screen pixels (inside the part of the desktop the AI last saw).</summary>
    private static (int x, int y) ToPixels(JsonElement a, string xn = "x", string yn = "y")
    {
        var v = _view.W > 0 ? _view : Desktop();
        return (v.X + (int)Math.Round(Coord(a, xn) / 1000.0 * (v.W - 1)), v.Y + (int)Math.Round(Coord(a, yn) / 1000.0 * (v.H - 1)));
    }

    // ───────────── the tools ─────────────

    private const string XY = "\"x\":{\"type\":\"integer\",\"description\":\"0-1000, from the left edge of the screenshot\"},\"y\":{\"type\":\"integer\",\"description\":\"0-1000, from the top edge of the screenshot\"}";

    private const string Looks = " Every action returns a fresh screenshot automatically; pass look:false only when you chain several actions in a row and do not need to see each result.";

    private static string OpenTitles() => string.Join("; ", TopWindows().Take(8).Select(w => Arg.Cut(w.title, 60)));

    /// <summary>Selects the tab whose name contains 'want' and returns its window, or zero.</summary>
    private static IntPtr SelectTab(List<IntPtr> windows, string want)
    {
        var isTab = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.TabItem);
        foreach (var h in windows)
        {
            try
            {
                var tabs = System.Windows.Automation.AutomationElement.FromHandle(h).FindAll(System.Windows.Automation.TreeScope.Descendants, isTab);
                foreach (System.Windows.Automation.AutomationElement tab in tabs)
                {
                    if (!tab.Current.Name.Contains(want, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!tab.TryGetCurrentPattern(System.Windows.Automation.SelectionItemPattern.Pattern, out var p)) continue;
                    ((System.Windows.Automation.SelectionItemPattern)p).Select();
                    return h;
                }
            }
            catch (Exception x) when (x is System.Windows.Automation.ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        }
        return IntPtr.Zero;
    }

    /// <summary>What is under the mouse right now, so "this one" means something. Null over Eychi itself or when unknown.</summary>
    private static string? UnderPointer()
    {
        try
        {
            if (!GetCursorPos(out var p)) return null;
            var e = System.Windows.Automation.AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
            if (e == null || e.Current.ProcessId == Environment.ProcessId) return null;
            var d = Desktop();
            return $"{e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")} «{Arg.Cut(e.Current.Name, 120)}» at x={(p.X - d.X) * 1000 / Math.Max(1, d.W)}, y={(p.Y - d.Y) * 1000 / Math.Max(1, d.H)} (0-1000)";
        }
        catch (Exception x) when (x is System.Windows.Automation.ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>Active target window as "process|title" for per-app notes (Part 13).</summary>
    public static string? FrontAppInfo()
    {
        var h = HasTarget ? _target : GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        GetWindowThreadProcessId(h, out int pid);
        if (pid == Environment.ProcessId) return null;
        var title = new StringBuilder(256);
        GetWindowText(h, title, title.Capacity);
        return $"{ProcessOf(h)}|{title}";
    }

    private static void RegisterScreen(ToolRegistry r, Dispatcher ui)
    {
        AgentEngine.PointedAt = UnderPointer;
        AgentEngine.FrontApp = FrontAppInfo;
        r.Add(new ToolDef("screenshot",
            "Screenshot saved in Pictures\\Eychi and copied. window = one app's window only ('eychi' = this app). Without it: the screen or the area x1,y1,x2,y2 (0-1000). ONLY when the user asks for a screenshot; to see the screen yourself use look_screen.",
            Arg.Schema("""{"type":"object","properties":{"window":{"type":"string","description":"Window title or program name to photograph. 'eychi' when the user means this app itself (Eychi, yourself, o‘zing, this app). Leave empty for whatever is on the screen."},"x1":{"type":"integer"},"y1":{"type":"integer"},"x2":{"type":"integer"},"y2":{"type":"integer"}}}"""),
            a => "Skrinshot olinmoqda",
            async (a, ctx) =>
            {
                if (!ActionChecks.WantsScreenshot(ctx.Request)) throw new ToolException("The user did not ask for a screenshot. To see the screen use screen_snapshot or look_screen (nothing is saved).");
                await Grant(ctx, false);
                if (a.Str("window", false, 200).Trim() is { Length: > 0 } want) return await ShootWindow(want, ctx, ui);
                var d = Desktop();
                int ax = d.X + a.Int("x1", 0, 0, 1000) * (d.W - 1) / 1000, ay = d.Y + a.Int("y1", 0, 0, 1000) * (d.H - 1) / 1000;
                int bx = d.X + a.Int("x2", 1000, 0, 1000) * (d.W - 1) / 1000, by = d.Y + a.Int("y2", 1000, 0, 1000) * (d.H - 1) / 1000;
                int x = Math.Min(ax, bx), y = Math.Min(ay, by), w = Math.Abs(bx - ax) + 1, h = Math.Abs(by - ay) + 1;
                if (w < 8 || h < 8) throw new ToolException("The area is too small.");
                // Captured directly and silently: no Snipping overlay, no mouse movement.
                var folder = Path.Combine(Paths.UserProfile, "Pictures", "Eychi");
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                await ui.InvokeAsync(() => { Highlight.Close(); ControlBanner.Close(); });
                try
                {
                    await Task.Delay(120, ctx.Ct); // let our banner disappear
                    using var shot = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                    using (var g = System.Drawing.Graphics.FromImage(shot)) g.CopyFromScreen(x, y, 0, 0, shot.Size);
                    shot.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    await ui.InvokeAsync(() =>
                    {
                        try { System.Windows.Forms.Clipboard.SetImage(shot); }
                        catch (System.Runtime.InteropServices.ExternalException) { } // clipboard busy: the file is saved anyway
                    });
                    ctx.LastOutput = file;
                    return $"OK. Saved {file}; it is also on the clipboard.";
                }
                finally { await ui.InvokeAsync(() => ControlBanner.Show()); }
            }));

        LoopGuard.Look = () => Capture(Desktop()).frame;

        r.Add(new ToolDef("look_screen",
            "Take a screenshot of the screen (all monitors) and look at it. The picture is attached right after this call. Use it first, to find what to click. " +
            "For the mouse tools give x and y from 0 to 1000 on the picture (0,0 = top-left corner, 1000,1000 = bottom-right, 500,500 = centre). " +
            "ZOOM: pass x1,y1,x2,y2 (0-1000 on the last picture) to see just that region in full detail - use it for small buttons, tiny text or dense toolbars; the next x,y then refer to the zoomed picture. Call without arguments to see everything again.",
            Arg.Schema("{\"type\":\"object\",\"properties\":{\"x1\":{\"type\":\"integer\"},\"y1\":{\"type\":\"integer\"},\"x2\":{\"type\":\"integer\"},\"y2\":{\"type\":\"integer\"},\"numbers\":{\"type\":\"boolean\",\"description\":\"draw numbered OCR boxes so mouse_click can click mark:N\"}}}"),
            a => a.Bool("numbers") ? "Raqamlangan ekran o‘qilmoqda" : a.ValueKind == JsonValueKind.Object && a.TryGetProperty("x1", out _) ? "Ekran kattalashtirilmoqda" : "Ekranga qaralmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                if (a.Bool("numbers"))
                {
                    var (rows, mview) = await ReadWindowOcr(ctx);
                    var marks = ScreenText.BuildMarks(rows);
                    if (marks.Count > 0)
                    {
                        var (murl, mframe) = await Task.Run(() => CaptureMarked(mview, marks), ctx.Ct);
                        ctx.Marks = new ScreenMarkSet(marks, mview.X, mview.Y, mview.W, mview.H);
                        ctx.OfferScreenshot(murl, mframe);
                        return $"OK. Numbered screenshot attached ({marks.Count} OCR targets). Click one with mouse_click mark:N:\n" + FileTools.Untrusted("screen marks", ScreenText.FormatMarks(marks));
                    }
                }
                ctx.Marks = null;
                var view = Desktop();
                if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("x1", out _) && a.TryGetProperty("y2", out _))
                {
                    var cur = _view.W > 0 ? _view : view;
                    double x1 = Math.Min(Coord(a, "x1"), Coord(a, "x2")), x2 = Math.Max(Coord(a, "x1"), Coord(a, "x2"));
                    double y1 = Math.Min(Coord(a, "y1"), Coord(a, "y2")), y2 = Math.Max(Coord(a, "y1"), Coord(a, "y2"));
                    int w = Math.Max(64, (int)Math.Round((x2 - x1) / 1000.0 * cur.W)), h = Math.Max(64, (int)Math.Round((y2 - y1) / 1000.0 * cur.H));
                    int x = Math.Clamp(cur.X + (int)Math.Round(x1 / 1000.0 * cur.W), cur.X, cur.X + Math.Max(0, cur.W - w));
                    int y = Math.Clamp(cur.Y + (int)Math.Round(y1 / 1000.0 * cur.H), cur.Y, cur.Y + Math.Max(0, cur.H - h));
                    view = new View(x, y, Math.Min(w, cur.W), Math.Min(h, cur.H));
                }
                var note = await Shoot(ctx, view);
                return $"OK. {note} Front window: {Arg.Cut(TargetTitle(), 80)}.";
            }));

        r.Add(new ToolDef("mouse_click",
            "Move the real mouse pointer to a point of the last screenshot and click there; the user watches it glide and click. Eychi snaps to the exact middle of the button/tab/link/field under the point, so aim at the thing, not at its edge. " +
            "button 'right' opens a context menu; double:true opens files or selects a word. Or pass mark:N to click a numbered box from the last numbered screenshot. Buttons that send, pay, delete or confirm ask the user first." + Looks,
            Arg.Schema("{\"type\":\"object\",\"properties\":{" + XY + ",\"mark\":{\"type\":\"integer\",\"description\":\"click numbered OCR target [N] from the last numbered screenshot\"},\"button\":{\"type\":\"string\",\"enum\":[\"left\",\"right\"]},\"double\":{\"type\":\"boolean\"},\"look\":{\"type\":\"boolean\"}}}"),
            a => "Bosilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                int px, py; string markLabel = "";
                if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("mark", out _))
                {
                    int markId = a.Int("mark", 0, 0, 10000);
                    if (ScreenText.ResolveMark(ctx.Marks, markId) is not { } hit)
                        throw new ToolException($"Mark [{markId}] is not available (expired or out of range). Call look_screen with numbers:true first.");
                    (px, py, markLabel) = hit;
                }
                else
                {
                    (px, py) = ToPixels(a);
                }
                var (name, password, snap) = await ElementAt(px, py, ctx.Ct);
                if (password) throw new ToolException("That is a password field. Eychi never types into or clicks inside those.");
                var checkLabel = (markLabel + " " + name).Trim();
                if (checkLabel.Length > 0 && (RiskyName.IsMatch(checkLabel) || RiskWords.Element(null, checkLabel)))
                    await ctx.Ask(new ApprovalRequest("Eychi muhim tugmani bosmoqchi", $"«{Arg.Cut(checkLabel, 80)}»", null, true, BrowserSession.Consequential.IsMatch(checkLabel)));
                GuardSendButton(ctx, checkLabel);
                double size = 40;
                if (snap is Rect box) { px = (int)Math.Round(box.X + box.Width / 2); py = (int)Math.Round(box.Y + box.Height / 2); size = Math.Min(box.Width, box.Height); }
                bool right = a.Str("button", false, 10).Equals("right", StringComparison.OrdinalIgnoreCase);
                await MoveAndClick(px, py, right, a.Bool("double"), ctx, checkLabel.Length > 0 ? "Bosilmoqda: " + Arg.Cut(checkLabel, 40) : "Bosilmoqda", size);
                ctx.Marks = null; // screen may have changed; never reuse stale numbers
                ctx.Log?.Write("click", $"({px},{py}) {Arg.Cut(checkLabel, 60)}");
                return "OK. Clicked" + (checkLabel.Length > 0 ? $" «{Arg.Cut(checkLabel, 60)}»" : "") + "." + await AutoLook(a, ctx);
            }));

        r.Add(new ToolDef("mouse_move",
            "Move the real mouse pointer to a point without clicking (to open a hover menu or tooltip)." + Looks,
            Arg.Schema("{\"type\":\"object\",\"properties\":{" + XY + ",\"look\":{\"type\":\"boolean\"}},\"required\":[\"x\",\"y\"]}"),
            a => "Sichqoncha ko‘chirilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var (px, py) = ToPixels(a);
                Tag("Ko‘rsatilmoqda");
                await Glide(px, py, ctx);
                return "OK. Pointer moved." + await AutoLook(a, ctx, 700);
            }));

        r.Add(new ToolDef("mouse_scroll",
            "Scroll with the mouse wheel. Optionally move the pointer to x,y first (the area to scroll). direction: up or down; amount 1-10 notches (default 3)." + Looks,
            Arg.Schema("{\"type\":\"object\",\"properties\":{" + XY + ",\"direction\":{\"type\":\"string\",\"enum\":[\"up\",\"down\"]},\"amount\":{\"type\":\"integer\"},\"look\":{\"type\":\"boolean\"}},\"required\":[\"direction\"]}"),
            a => "Aylantirilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                Tag("Aylantirilmoqda");
                if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("x", out _) && a.TryGetProperty("y", out _)) { var (px, py) = ToPixels(a); await Glide(px, py, ctx); }
                int n = a.Int("amount", 3, 1, 10);
                int dir = a.Str("direction", false, 10).Equals("up", StringComparison.OrdinalIgnoreCase) ? 120 : -120;
                for (int i = 0; i < n; i++) { Guard(ctx); MouseEvent(0x0800, dir); await Task.Delay(80, ctx.Ct); }
                return "OK. Scrolled." + await AutoLook(a, ctx, 450);
            }));

        r.Add(new ToolDef("mouse_drag",
            "Press the left mouse button at (x1,y1), drag to (x2,y2) and release: to move an item, select a range, or drag a slider." + Looks,
            Arg.Schema("{\"type\":\"object\",\"properties\":{\"x1\":{\"type\":\"integer\"},\"y1\":{\"type\":\"integer\"},\"x2\":{\"type\":\"integer\"},\"y2\":{\"type\":\"integer\"},\"look\":{\"type\":\"boolean\"}},\"required\":[\"x1\",\"y1\",\"x2\",\"y2\"]}"),
            a => "Sudralmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var (sx, sy) = ToPixels(a, "x1", "y1");
                var (ex, ey) = ToPixels(a, "x2", "y2");
                Tag("Sudralmoqda");
                await Glide(sx, sy, ctx);
                await Task.Delay(160, ctx.Ct);
                MouseEvent(0x0002);
                try { await Task.Delay(130, ctx.Ct); await Glide(ex, ey, ctx, 120); await Task.Delay(170, ctx.Ct); }
                finally { MouseEvent(0x0004); } // never leave the button held down
                ctx.Log?.Write("drag", $"({sx},{sy}) → ({ex},{ey})");
                return "OK. Dragged." + await AutoLook(a, ctx, 450);
            }));

        r.Add(new ToolDef("list_windows",
            "List the open windows (titles). Use it to find an app or browser window before switch_window.",
            Arg.Schema("""{"type":"object","properties":{}}"""),
            a => "Oynalar ro‘yxati",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var all = TopWindows();
                if (all.Count == 0) return "No other windows are open.";
                return FileTools.Untrusted("window titles", string.Join("\n", all.Take(40).Select((w, i) => $"{i + 1}. {Arg.Cut(w.title, 100)}")));
            }));

        r.Add(new ToolDef("wait_for_window",
            "Wait until a window whose title contains the given text is really open (up to 'seconds', default 15), then bring it to the front. Use it right after open_item instead of guessing a delay. Fails clearly if it never appears." + Looks,
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"seconds":{"type":"integer"},"look":{"type":"boolean"}},"required":["title"]}"""),
            a => "Oyna kutilmoqda: " + a.Str("title", false, 40),
            async (a, ctx) =>
            {
                // "look": false only waits for the window and shows it, so there is nothing to take over.
                if (a.Bool("look", true)) await Grant(ctx, false);
                var want = a.Str("title", true, 100);
                int secs = a.Int("seconds", 15, 1, 60);
                var started = DateTime.UtcNow;
                (IntPtr h, string title) hit = default;
                while (true)
                {
                    hit = AppWindow(want); // the app itself first: Telegram's title can be a chat name
                    if (hit.h == IntPtr.Zero) hit = TopWindows().FirstOrDefault(w => WindowIs(w, want));
                    if (hit.h != IntPtr.Zero || (DateTime.UtcNow - started).TotalSeconds >= secs) break;
                    await Task.Delay(60, ctx.Ct);
                }
                if (hit.h == IntPtr.Zero)
                    throw new ToolException($"No window with '{want}' appeared within {secs} seconds. Call list_windows to see what is open.");
                await Task.Delay(a.Bool("look", true) ? 200 : 0, ctx.Ct); // let it finish drawing before looking
                Tag("Oyna ochilmoqda: " + Arg.Cut(want, 30));
                _target = hit.h;
                await Task.Run(() => Bring(hit.h), ctx.Ct);
                ctx.Log?.Write("window", hit.title);
                return $"OK. Window ready after {(DateTime.UtcNow - started).TotalSeconds:0.0}s and in front: {Arg.Cut(hit.title, 100)}." + await AutoLook(a, ctx, 400);
            }));

        r.Add(new ToolDef("close_app",
            "Close an app or window politely, like clicking its X (the app can still ask to save). Give part of its title, e.g. 'Telegram', 'Chrome', 'Book1'. Closes every window that matches. Use list_windows first if unsure which one.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"}},"required":["title"]}"""),
            a => "Yopilmoqda: " + a.Str("title", false, 40),
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var want = a.Str("title", true, 100);
                var all = TopWindows();
                var hits = all.Where(w => AppMatch.IsAppWindow(want, w.title, ProcessOf(w.h))).ToList();
                if (hits.Count == 0) hits = all.Where(w => WindowIs(w, want)).ToList(); // fallback for partial document titles like "Book1"
                if (hits.Count == 0) return $"Nothing to close: no open window has '{want}' in its title (maybe it is already closed).";
                await ctx.Ask(new ApprovalRequest("Eychi oynani yopmoqchi", string.Join("\n", hits.Take(5).Select(h => Arg.Cut(h.title, 80)))));
                foreach (var h in hits) PostMessage(h.h, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                int left = hits.Count;
                for (int waited = 0; waited < 2000; waited += 100)
                {
                    await Task.Delay(100, ctx.Ct);
                    left = TopWindows().Count(w => hits.Any(h => h.h == w.h));
                    if (left == 0) break;
                }
                ctx.Log?.Write("close", want);
                return left == 0 ? $"OK. Closed {hits.Count} window(s). Open now: {OpenTitles()}"
                                 : $"Asked {hits.Count} window(s) to close; {left} still open (probably asking to save first). Use look_screen to check.";
            }));

        r.Add(new ToolDef("close_tab",
            "Close ONE browser tab (Ctrl+W); the other tabs and the window stay. Use this for any site or tab; close_app closes whole windows. 'title' = part of the tab's title; only a window's active tab can be found by title. Empty = the active tab of the browser in front.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"}}}"""),
            a => "Tab yopilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var want = a.Str("title", false, 100).Trim();
                var browsers = TopWindows().Where(w => ActionChecks.IsBrowserTitle(w.title)).ToList();
                var hit = want.Length == 0 ? browsers.FirstOrDefault() : browsers.FirstOrDefault(w => w.title.Contains(want, StringComparison.OrdinalIgnoreCase));
                if (hit.h == IntPtr.Zero && want.Length > 0)
                {
                    // a background tab: pick it in the tab strip first, so Ctrl+W closes that one and no other
                    var owner = await RunUia(() => SelectTab(browsers.Select(b => b.h).ToList(), want), 6_000, ctx.Ct);
                    if (owner != IntPtr.Zero)
                        for (int waited = 0; waited < 1500 && hit.h == IntPtr.Zero; waited += 100)
                        {
                            await Task.Delay(100, ctx.Ct);
                            hit = TopWindows().FirstOrDefault(w => w.h == owner && w.title.Contains(want, StringComparison.OrdinalIgnoreCase));
                        }
                }
                if (hit.h == IntPtr.Zero) throw new ToolException($"Found no browser tab '{want}'. Do not close another tab instead. Open now: {OpenTitles()}");
                await ctx.Ask(new ApprovalRequest("Eychi tabni yopmoqchi", Arg.Cut(hit.title, 80)));
                _target = hit.h;
                await Task.Run(() => Bring(hit.h), ctx.Ct);
                await Task.Delay(150, ctx.Ct);
                if (GetForegroundWindow() != hit.h) throw new ToolException("Could not bring that browser window to the front, so no key was pressed.");
                Press(ParseCombo("ctrl+w"));
                for (int waited = 0; waited < 2000; waited += 100)
                {
                    await Task.Delay(100, ctx.Ct);
                    if (TopWindows().All(w => w.h != hit.h || w.title != hit.title))
                    {
                        ctx.Log?.Write("close", "tab " + Arg.Cut(hit.title, 80));
                        return $"OK. Closed the tab «{Arg.Cut(hit.title, 80)}». Open now: {OpenTitles()}";
                    }
                }
                return "[no-change] The window title did not change, so the tab may still be open.";
            }));

        r.Add(new ToolDef("switch_window",
            "Bring a window to the front by (part of) its title, restoring it if minimized, e.g. 'Excel', 'Chrome', 'Book1', 'YouTube'. The window tools (read_screen, click_control, type_text) then work on it." + Looks,
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"look":{"type":"boolean"}},"required":["title"]}"""),
            a => "Oyna ochilmoqda: " + a.Str("title", false, 40),
            async (a, ctx) =>
            {
                await Grant(ctx, false);
                var want = a.Str("title", true, 100);
                var hit = AppWindow(want);
                if (hit.h == IntPtr.Zero) hit = TopWindows().FirstOrDefault(w => WindowIs(w, want));
                if (hit.h == IntPtr.Zero)
                    throw new ToolException($"No window with '{want}' in its title. Call list_windows, or open the app first with open_item and wait a few seconds.");
                Tag("Oyna ochilmoqda: " + Arg.Cut(want, 30));
                _target = hit.h;
                await Task.Run(() => Bring(hit.h), ctx.Ct);
                ctx.Log?.Write("window", hit.title);
                return $"OK. In front now: {Arg.Cut(hit.title, 100)}." + await AutoLook(a, ctx, 600);
            }));
    }
}
