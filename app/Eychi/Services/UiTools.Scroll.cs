using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
namespace Eychi.Services;

public static partial class UiTools
{
    /// <summary>Everything in the front window that scrolls up and down, the most likely list first (see <see cref="ScrollPick"/>).</summary>
    private static List<ScrollPattern> Scrollers(CancellationToken ct)
    {
        var root = AutomationElement.FromHandle(_target);
        var patterns = new List<ScrollPattern>();
        var boxes = new List<ScrollBox>();
        foreach (AutomationElement e in root.FindAll(TreeScope.Subtree, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var c = e.Current;
                var b = c.BoundingRectangle;
                if (c.IsOffscreen || b.IsEmpty || !e.TryGetCurrentPattern(ScrollPattern.Pattern, out var p)) continue;
                var scroll = (ScrollPattern)p;
                if (!scroll.Current.VerticallyScrollable) continue;
                patterns.Add(scroll);
                boxes.Add(new ScrollBox(b.X, b.Y, b.Width, b.Height));
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
        }
        var w = root.Current.BoundingRectangle;
        var window = w.IsEmpty ? new ScrollBox(0, 0, 0, 0) : new ScrollBox(w.X, w.Y, w.Width, w.Height);
        return ScrollPick.Rank(boxes, window).Select(i => patterns[i]).ToList();
    }

    private static void RegisterScroll(ToolRegistry r)
    {
        r.Add(new ToolDef("scroll_view",
            "Scroll the main list or page of the front window through Windows itself (the mouse does not move). direction: down (one page) or top; or percent 0-100 to go back to a place.",
            Arg.Schema("""{"type":"object","properties":{"direction":{"type":"string","enum":["down","top"]},"percent":{"type":"number"},"area":{"type":"integer","description":"0 = the main list, 1 = the next one (a sidebar)"}}}"""),
            a => "Aylantirilmoqda",
            async (a, ctx) =>
            {
                await Grant(ctx);
                var direction = a.Str("direction", false, 10);
                int area = a.Int("area", 0, 0, 10);
                double? percent = a.ValueKind == JsonValueKind.Object && a.TryGetProperty("percent", out var v) && v.TryGetDouble(out var d) ? Math.Clamp(d, 0, 100) : null;
                var result = await RunUia(() =>
                {
                    try
                    {
                        var all = Scrollers(ctx.Ct);
                        if (area >= all.Count) return null;
                        var s = all[area];
                        double from = s.Current.VerticalScrollPercent;
                        if (percent is { } to) s.SetScrollPercent(ScrollPattern.NoScroll, to);
                        else if (direction == "top") s.SetScrollPercent(ScrollPattern.NoScroll, 0);
                        else s.ScrollVertical(ScrollAmount.LargeIncrement);
                        Thread.Sleep(120); // the list draws its new rows
                        // invariant: an Uzbek or Russian Windows would write a decimal comma
                        return FormattableString.Invariant($"OK. Scrolled from {from:0.##} to {s.Current.VerticalScrollPercent:0.##}. Area {area + 1} of {all.Count}.");
                    }
                    catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or ArgumentException or COMException) { return null; }
                }, 6000, ctx.Ct);
                return result ?? throw new ToolException("Nothing in this window can be scrolled this way.");
            }));
    }
}
