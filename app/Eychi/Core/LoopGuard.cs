using System.Text.Json;
namespace Eychi.Services;

/// <summary>The rules that stop the agent from doing the same useless thing again and again.</summary>
public static class LoopGuard
{
    /// <summary>What the screenshot tools say when the picture is pixel-for-pixel the one the AI already has.</summary>
    public const string SameScreen = "The screen looks exactly the same as in the screenshot you already have";
    /// <summary>Two points this close (on the 0-1000 picture) are the same target.</summary>
    public const int NearUnits = 8;

    public enum Effect { Changed, Nothing, Unknown }

    /// <summary>A picture of the whole desktop, plugged in by the Windows layer. Costs no AI tokens. Null in tests unless set.</summary>
    public static Func<ScreenFrame?>? Look { get; set; }
    public static int KeySettleMs { get; set; } = 400;
    public const string Barely = " [same-screen] The screen barely changed: check that this did something before repeating it.";
    public const string Moved = " [screen-changed]";

    // keys that should visibly change something. Copy, save, arrows inside text and the like are left alone.
    private static readonly HashSet<string> VisibleKeys = new(StringComparer.OrdinalIgnoreCase) { "enter", "esc", "escape", "tab", "up", "down", "pageup", "pagedown" };

    public static bool Watches(string tool, JsonElement args)
    {
        if (tool is "mouse_click" or "mouse_drag") return true;
        if (tool != "press_keys" || args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("keys", out var k) || k.ValueKind != JsonValueKind.String) return false;
        var keys = k.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return keys.Length > 0 && keys.All(VisibleKeys.Contains);
    }

    public static ScreenFrame? Peek()
    {
        try { return Look?.Invoke(); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; } // a locked screen: simply do not judge
    }

    /// <summary>Compares the desktop before and after one action. <paramref name="view"/> is the region the mouse coordinates refer to.</summary>
    public static string Judge(string tool, JsonElement args, ScreenFrame before, ScreenFrame after, (int X, int Y, int W, int H) view, string result)
    {
        if (result.StartsWith("ERROR", StringComparison.Ordinal) || result.StartsWith("DENIED", StringComparison.Ordinal) || result.Contains("[no-change]", StringComparison.Ordinal)) return result;
        var points = new List<(double, double)>();
        foreach (var (x, y) in new[] { ("x", "y"), ("x1", "y1"), ("x2", "y2") })
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty(x, out var a) && args.TryGetProperty(y, out var b)
                && a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
                points.Add((view.X + a.GetDouble() / 1000 * view.W, view.Y + b.GetDouble() / 1000 * view.H));
        if (before.BarelyChanged(after, points.ToArray())) return result + Barely;
        return tool == "press_keys" ? result + Moved : result;
    }

    /// <summary>A click, drag or scroll that left the screen identical did nothing: say so with the usual marker.</summary>
    public static string Mark(string tool, string result) =>
        tool is "mouse_click" or "mouse_drag" or "mouse_scroll" && result.Contains(SameScreen, StringComparison.Ordinal)
            ? result + " [no-change]" : result;

    /// <summary>Only a real action that worked resets the stall counter. Looking, waiting, key presses and refusals prove nothing.</summary>
    public static Effect Of(string tool, string result)
    {
        if (result.Contains("[no-change]", StringComparison.Ordinal)) return Effect.Nothing;
        // a batch carries the text of all its steps: one quiet key press inside it does not make the whole batch useless
        if (tool is not ("batch" or "run_plan"))
        {
            if (result.Contains("[same-screen]", StringComparison.Ordinal)) return Effect.Nothing;
            if (result.EndsWith(Moved, StringComparison.Ordinal)) return Effect.Changed;
        }
        if (result.StartsWith("ERROR", StringComparison.Ordinal) || result.StartsWith("DENIED", StringComparison.Ordinal) || result.StartsWith("SKIPPED", StringComparison.Ordinal))
            return Effect.Unknown;
        return DoneCheck.Looks.Contains(tool) || tool is "press_keys" or "repeat_keys" or "mouse_move" ? Effect.Unknown : Effect.Changed;
    }

    /// <summary>The call was refused as a repeat. A few of these and the person is asked instead.</summary>
    public static bool IsRefusal(string result) =>
        result.StartsWith("ERROR: you already", StringComparison.Ordinal) || result.StartsWith("ERROR: this exact call already", StringComparison.Ordinal)
        || result.StartsWith("ERROR: you looked", StringComparison.Ordinal);

    /// <summary>Same tool and same arguments, where coordinates only need to be near each other.</summary>
    public static bool SamePointer(string argsA, string argsB)
    {
        try
        {
            using var a = JsonDocument.Parse(argsA); using var b = JsonDocument.Parse(argsB);
            var left = Fields(a.RootElement); var right = Fields(b.RootElement);
            if (left.Count != right.Count) return false;
            foreach (var (name, value) in left)
            {
                if (!right.TryGetValue(name, out var other)) return false;
                if (name is "x" or "y" or "x1" or "y1" or "x2" or "y2"
                    && value.ValueKind == JsonValueKind.Number && other.ValueKind == JsonValueKind.Number)
                { if (Math.Abs(value.GetDouble() - other.GetDouble()) > NearUnits) return false; }
                else if (value.GetRawText() != other.GetRawText()) return false;
            }
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return argsA == argsB; }
    }

    private static Dictionary<string, JsonElement> Fields(JsonElement o) => o.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

    public const string Question = "Eychi qotib qoldi: bir necha urinish natija bermadi. Qaysi tugmani bosay yoki qanday yo‘l tutay?";
}
