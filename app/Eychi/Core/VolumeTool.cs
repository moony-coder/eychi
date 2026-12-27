using System.Text.Json;
namespace Eychi.Services;

public interface IVolume
{
    int Level { get; set; } // 0..100
    bool Muted { get; set; }
}

/// <summary>Sets an exact or relative volume or mute state: read, compare, change only what differs, read again, and show visual OSD.</summary>
public static class VolumeTool
{
    /// <summary>Raised whenever volume or mute changes so the UI can show a live visual OSD bar.</summary>
    public static Action<int, bool>? OnChanged { get; set; }

    public static void Register(ToolRegistry r, IVolume volume) => r.Add(new ToolDef("set_volume",
        "Set the speaker volume to an exact level (0-100), adjust relatively with delta (-100..100, e.g. +15 or -15), and/or mute or unmute. Always use this (never open Settings or press volumemute).",
        Arg.Schema("""{"type":"object","properties":{"level":{"type":"integer"},"delta":{"type":"integer"},"mute":{"type":"boolean"}}}"""),
        _ => "Ovoz sozlanmoqda",
        (a, ctx) =>
        {
            int? level = a.TryGetProperty("level", out _) ? a.Int("level", 0, 0, 100) : null;
            int? delta = a.TryGetProperty("delta", out _) ? a.Int("delta", 0, -100, 100) : null;
            bool? mute = a.TryGetProperty("mute", out var m) && m.ValueKind is JsonValueKind.True or JsonValueKind.False ? m.GetBoolean() : null;
            if (level == null && delta == null && mute == null) throw new ToolException("Give 'level', 'delta', or 'mute'.");

            int? target = level ?? (delta is { } d ? Math.Clamp(volume.Level + d, 0, 100) : null);
            bool changed = false;
            if (target is { } l && Math.Abs(volume.Level - l) > 0) { volume.Level = l; changed = true; }
            if (mute is { } want && volume.Muted != want) { volume.Muted = want; changed = true; }
            else if (delta is > 0 && volume.Muted) { volume.Muted = false; changed = true; }

            int nowLevel = volume.Level;
            bool nowMuted = volume.Muted;
            if ((target is { } x && Math.Abs(nowLevel - x) > 2) || (mute is { } y && nowMuted != y))
                throw new ToolException($"The volume did not change: it is {nowLevel}%, muted={nowMuted}.");

            OnChanged?.Invoke(nowLevel, nowMuted);
            return Task.FromResult($"OK. {(changed ? "Changed and checked" : "Already so, nothing done")}: volume {nowLevel}%, muted={nowMuted}.");
        }));
}
