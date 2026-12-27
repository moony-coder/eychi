using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Eychi.Services;

/// <summary>
/// Instant native Windows system controls (no Settings UI automation for dark mode, battery, lock, screen off, desktop, window state).
/// </summary>
public sealed class WindowsSystem : ISystemControls
{
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out WindowBox box);
    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);
    [StructLayout(LayoutKind.Sequential)] private struct WindowBox { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    private const string ThemeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public string Execute(string action)
    {
        try
        {
            return action switch
            {
                "dark_mode" => SetTheme(light: false),
                "light_mode" => SetTheme(light: true),
                "toggle_theme" => SetTheme(light: !IsLightTheme()),
                "battery" => BatteryStatus(),
                "lock" => LockWorkStation() ? "OK. Screen locked." : "ERROR: Could not lock screen.",
                "sleep" => SetSuspendState(false, false, false) ? "OK. Going to sleep." : "ERROR: Could not enter sleep mode.",
                "screen_off" => TurnOffScreen(),
                "show_desktop" => ShowDesktop(),
                "maximize_window" => ResizeFront(3, "maximized"),
                "minimize_window" => ResizeFront(6, "minimized"),
                "smaller_window" => SmallerFront(),
                "restore_window" => ResizeFront(9, "restored"),
                "task_manager" => Launch("taskmgr.exe", "Task Manager opened."),
                "wifi_settings" => Launch("ms-settings:network-wifi", "Wi-Fi settings opened."),
                "bluetooth_settings" => Launch("ms-settings:bluetooth", "Bluetooth settings opened."),
                "night_light_settings" => Launch("ms-settings:nightlight", "Night light settings opened."),
                "display_settings" => Launch("ms-settings:display", "Display settings opened."),
                "sound_settings" => Launch("ms-settings:sound", "Sound settings opened."),
                "power_settings" => Launch("ms-settings:powersleep", "Power settings opened."),
                "empty_recycle_bin" => SHEmptyRecycleBin(IntPtr.Zero, null, 0x07) == 0 ? "OK. Recycle Bin emptied." : "OK. Recycle Bin is already empty or could not be emptied.",
                _ => $"ERROR: Unknown system action '{action}'."
            };
        }
        catch (Exception ex)
        {
            return "ERROR: " + ex.Message;
        }
    }

    private static bool IsLightTheme()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ThemeKey, writable: false);
        return (k?.GetValue("AppsUseLightTheme") is int v ? v : 1) != 0;
    }

    private static string SetTheme(bool light)
    {
        using var k = Registry.CurrentUser.CreateSubKey(ThemeKey, writable: true)
            ?? throw new InvalidOperationException("Could not access theme registry key.");
        int v = light ? 1 : 0;
        k.SetValue("AppsUseLightTheme", v, RegistryValueKind.DWord);
        k.SetValue("SystemUsesLightTheme", v, RegistryValueKind.DWord);
        // Notify Explorer and running apps immediately so the theme switches right away.
        SendMessage(new IntPtr(0xFFFF), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, Marshal.StringToHGlobalUni("ImmersiveColorSet"));
        if (IsLightTheme() != light) return "ERROR: Windows kept the old theme.";
        return light ? "OK. Switched Windows to Light mode." : "OK. Switched Windows to Dark mode.";
    }

    private static string BatteryStatus()
    {
        if (!GetSystemPowerStatus(out var s)) return "ERROR: Could not read battery status.";
        if (s.BatteryFlag == 128 || s.BatteryLifePercent == 255) return "OK. No battery detected (desktop or AC power).";
        var charging = s.ACLineStatus == 1 ? "charging / plugged in" : "on battery";
        return $"OK. Battery is at {s.BatteryLifePercent}% ({charging}).";
    }

    private static string TurnOffScreen()
    {
        // HWND_BROADCAST = 0xFFFF, WM_SYSCOMMAND = 0x0112, SC_MONITORPOWER = 0xF170, 2 = power off
        SendMessage(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2));
        return "OK. Screen turned off.";
    }

    private static string ShowDesktop()
    {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero); // LWin down
        keybd_event(0x44, 0, 0, UIntPtr.Zero); // D down
        keybd_event(0x44, 0, 2, UIntPtr.Zero); // D up
        keybd_event(0x5B, 0, 2, UIntPtr.Zero); // LWin up
        return "OK. Toggled desktop view.";
    }

    /// <summary>"Smaller", not minimized: a full-screen window is restored, any other one shrinks around its centre.</summary>
    private static string SmallerFront()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero || !GetWindowRect(h, out var before)) return "ERROR: No active window.";
        if (IsZoomed(h)) ShowWindow(h, 9);
        else
        {
            int width = before.Right - before.Left, height = before.Bottom - before.Top;
            MoveWindow(h, before.Left + width / 8, before.Top + height / 8, width * 3 / 4, height * 3 / 4, true);
        }
        Thread.Sleep(200);
        if (!GetWindowRect(h, out var after) || after.Right - after.Left >= before.Right - before.Left && after.Bottom - after.Top >= before.Bottom - before.Top)
            return "ERROR: The window did not become smaller.";
        return "OK. Active window smaller.";
    }

    private static string ResizeFront(int cmd, string label)
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "ERROR: No active window.";
        ShowWindow(h, cmd);
        Thread.Sleep(200);
        bool right = cmd == 3 ? IsZoomed(h) : cmd == 6 ? IsIconic(h) : !IsIconic(h);
        if (!right) return $"ERROR: The window did not become {label}.";
        return $"OK. Active window {label}.";
    }

    private static string Launch(string target, string done)
    {
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        return "OK. " + done;
    }
}
