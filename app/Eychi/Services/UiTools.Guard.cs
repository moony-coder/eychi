using System.Runtime.InteropServices;
using System.Text;
namespace Eychi.Services;

public static partial class UiTools
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int WindowClassName(IntPtr h, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returnLength);

    private const uint ProcessQueryLimited = 0x1000, TokenQuery = 0x0008;
    private const int TokenElevationClass = 20, ErrAccessDenied = 5;

    private static bool? _selfElevated;
    private static bool IsProcessElevated(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var tok))
            return Marshal.GetLastWin32Error() == ErrAccessDenied;
        try
        {
            return GetTokenInformation(tok, TokenElevationClass, out int elev, sizeof(int), out _) && elev != 0;
        }
        finally { CloseHandle(tok); }
    }

    private static bool SelfElevated() => _selfElevated ??= IsProcessElevated(System.Diagnostics.Process.GetCurrentProcess().Handle);

    /// <summary>True when our app is NOT elevated and the target window belongs to an Administrator/higher-integrity process (UIPI blocks input).</summary>
    internal static bool IsWindowElevated(IntPtr h)
    {
        if (h == IntPtr.Zero || SelfElevated()) return false;
        GetWindowThreadProcessId(h, out int pid);
        if (pid <= 0 || pid == Environment.ProcessId) return false;
        var proc = OpenProcess(ProcessQueryLimited, false, pid);
        if (proc == IntPtr.Zero) return Marshal.GetLastWin32Error() == ErrAccessDenied;
        try { return IsProcessElevated(proc); }
        finally { CloseHandle(proc); }
    }

    private static bool IsWindowHung(IntPtr h) => h != IntPtr.Zero && IsHungAppWindow(h);

    /// <summary>"submit" presses Enter. In a chat or mail window that sends, so it asks in every mode.</summary>
    private static async Task GuardSubmit(ToolContext ctx, string text)
    {
        var h = GetForegroundWindow();
        var title = TargetTitle();
        if (!ActionChecks.IsMessaging(ProcessOf(h), title)) return;
        if (ActionChecks.OnlyWrite(ctx.Request)) throw new ToolException(ActionChecks.NotSent);
        await ctx.Ask(new ApprovalRequest("Eychi xabarni yubormoqchi (Enter)", title, text, true, true));
        if (GetForegroundWindow() != h) { Bring(h); await Task.Delay(200, ctx.Ct); }
        if (GetForegroundWindow() != h) throw new ToolException("The window lost the keyboard after the question. The message was not sent.");
    }

    private static bool WriteOnlyChat(ToolContext ctx) =>
        ActionChecks.OnlyWrite(ctx.Request) && ActionChecks.IsMessaging(ProcessOf(GetForegroundWindow()), TargetTitle());

    private static void GuardSendButton(ToolContext ctx, string name)
    {
        if (ActionChecks.IsSendButton(name) && WriteOnlyChat(ctx)) throw new ToolException(ActionChecks.NotSent);
        if (ActionChecks.BlocksSave(name, TargetTitle(), ctx.NoSave)) throw new ToolException(ActionChecks.NotSaved);
    }

    /// <summary>Before input reaches the window in front: if it runs commands, show what goes in and ask. Then give it the keyboard back.</summary>
    private static async Task GuardTerminal(ToolContext ctx, string shown, bool enterOnly = false)
    {
        var approved = ctx.TerminalEnterOk;
        ctx.TerminalEnterOk = 0;
        var h = GetForegroundWindow();
        var cls = new StringBuilder(128);
        WindowClassName(h, cls, cls.Capacity);
        if (!TerminalGuard.RunsCommands(cls.ToString(), ProcessOf(h))) return;
        if (enterOnly && approved == h) return; // the Enter right after a command just allowed in this window
        await ctx.Ask(new ApprovalRequest("Eychi terminalga yozmoqchi", "Bu oyna yozilgan matnni buyruq sifatida bajaradi.", shown, true, true));
        if (GetForegroundWindow() != h) { Bring(h); await Task.Delay(200, ctx.Ct); }
        if (GetForegroundWindow() != h) throw new ToolException("The terminal window lost the keyboard after the question. Nothing was typed.");
        ctx.TerminalEnterOk = h;
    }
}
