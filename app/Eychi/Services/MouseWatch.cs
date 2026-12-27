using System.Runtime.InteropServices;
namespace Eychi.Services;

/// <summary>A low-level mouse hook on its own thread. Windows marks input made by programs as "injected".</summary>
internal static class MouseWatch
{
    public static readonly RealMouse Mouse = new();

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct HookData { public Point Pt; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public Point Pt; }
    private delegate IntPtr Proc(int code, IntPtr w, IntPtr l);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern IntPtr SetHook(int id, Proc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    /// <summary>When the person (not a program) last pressed a mouse button.</summary>
    public static long UserClickAt;

    private static Proc? _proc; // kept alive: Windows holds only a raw pointer to it
    private static bool _started;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        new Thread(() =>
        {
            _proc = OnMouse;
            if (SetHook(14 /* WH_MOUSE_LL */, _proc, GetModuleHandle(null), 0) == IntPtr.Zero) return;
            Mouse.Watching = true;
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            Mouse.Watching = false;
        }) { IsBackground = true, Name = "Eychi mouse watch" }.Start();
    }

    private static IntPtr OnMouse(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && w == 0x0200 /* WM_MOUSEMOVE */)
        {
            var d = Marshal.PtrToStructure<HookData>(l);
            if (GetCursorPos(out var was)) Mouse.Moved(d.Pt.X - was.X, d.Pt.Y - was.Y, (d.Flags & 1) != 0);
        }
        else if (code >= 0 && (w == 0x0201 || w == 0x0204 || w == 0x0207)) // left, right, middle button down
        {
            if ((Marshal.PtrToStructure<HookData>(l).Flags & 1) == 0) Interlocked.Exchange(ref UserClickAt, Environment.TickCount64);
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }
}
