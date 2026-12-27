namespace Eychi.Services;

public interface IBrightness
{
    int Level { get; set; } // 0..100
}

public interface ISystemControls
{
    string Execute(string action);
}

/// <summary>Instant hardware screen brightness control (WMI) with read-back check and live visual OSD.</summary>
public static class BrightnessTool
{
    public static Action<int>? OnChanged { get; set; }

    public static void Register(ToolRegistry r, IBrightness brightness) => r.Add(new ToolDef("set_brightness",
        "Set the laptop screen brightness directly (0-100) or adjust relatively with delta (-100..100, e.g. -20 or +20). NEVER open Windows Settings for brightness — always use this tool.",
        Arg.Schema("""{"type":"object","properties":{"level":{"type":"integer"},"delta":{"type":"integer"}}}"""),
        _ => "Yorug‘lik sozlanmoqda",
        async (a, ctx) =>
        {
            int? level = a.TryGetProperty("level", out _) ? a.Int("level", 50, 0, 100) : null;
            int? delta = a.TryGetProperty("delta", out _) ? a.Int("delta", 0, -100, 100) : null;
            if (level == null && delta == null)
                return $"OK. Current screen brightness is {brightness.Level}%.";

            int before = brightness.Level;
            int target = Math.Clamp(level ?? (before + delta!.Value), 0, 100);
            if (target != before) brightness.Level = target;
            // Windows reports the new level a moment later: look again before calling it a failure
            int after = brightness.Level;
            for (int i = 0; i < 10 && Math.Abs(after - target) > 5; i++)
            {
                await Task.Delay(150, ctx.Ct);
                after = brightness.Level;
            }
            bool closer = Math.Abs(after - target) < Math.Abs(before - target);
            if (Math.Abs(after - target) > 5 && !closer)
                throw new ToolException($"Screen brightness could not be set to {target}% (now {after}%). This monitor may not support software brightness.");

            OnChanged?.Invoke(after);
            return $"OK. Brightness {(after != before ? $"changed from {before}% to {after}%" : $"is already {after}%")}.";
        }));
}

/// <summary>Direct native Windows controls (dark/light mode, battery, lock, sleep, screen off, show desktop, wifi/bluetooth/night_light/display/sound settings, maximize/minimize).</summary>
public static class SystemControlTool
{
    public static void Register(ToolRegistry r, ISystemControls sys) => r.Add(new ToolDef("system_control",
        "Instant native Windows system control. action: dark_mode | light_mode | toggle_theme | battery | lock | sleep | screen_off | show_desktop | maximize_window | minimize_window | restore_window | task_manager | wifi_settings | bluetooth_settings | night_light_settings | display_settings | sound_settings | power_settings | empty_recycle_bin.",
        Arg.Schema("""{"type":"object","properties":{"action":{"type":"string","enum":["dark_mode","light_mode","toggle_theme","battery","lock","sleep","screen_off","show_desktop","maximize_window","minimize_window","restore_window","smaller_window","task_manager","wifi_settings","bluetooth_settings","night_light_settings","display_settings","sound_settings","power_settings","empty_recycle_bin"]}},"required":["action"]}"""),
        a => "Tizim boshqarilmoqda: " + a.Str("action", false, 30),
        async (a, ctx) =>
        {
            var action = a.Str("action", true, 40).Trim().ToLowerInvariant();
            if (action is "sleep" or "empty_recycle_bin")
                await ctx.Ask(new ApprovalRequest("Eychi muhim tizim amalini bajarmoqchi", action == "sleep" ? "Kompyuter uyqu rejimiga o‘tadi." : "Savat (Recycle Bin) butunlay tozalanadi.", null, true, action == "empty_recycle_bin"));
            else if (action == "lock")
                await ctx.Ask(new ApprovalRequest("Eychi ekranni qulflamoqchi", "Windows hisobingiz qulflanadi."));

            var result = sys.Execute(action);
            return result.StartsWith("ERROR:", StringComparison.Ordinal) ? throw new ToolException(result[6..].Trim()) : result;
        }));
}
