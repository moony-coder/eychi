using System.Runtime.InteropServices;
using System.Windows.Automation;
namespace Eychi.Services;

public static partial class UiTools
{
    /// <summary>The state a click should change, as Windows reports it. Null = cannot be known (then nothing is retried).</summary>
    private static string? StateOf(Node n, Recovery.Way way)
    {
        try
        {
            object p;
            return way switch
            {
                Recovery.Way.Toggle when n.El.TryGetCurrentPattern(TogglePattern.Pattern, out p) => ((TogglePattern)p).Current.ToggleState.ToString(),
                Recovery.Way.Select when n.El.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) => ((SelectionItemPattern)p).Current.IsSelected ? "selected" : "unselected",
                Recovery.Way.Expand when n.El.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p) => ((ExpandCollapsePattern)p).Current.ExpandCollapseState == ExpandCollapseState.Collapsed ? "collapsed" : "open",
                _ => null
            };
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { return null; }
    }

    private static async Task<string> RecoverClick(Node n, Recovery.Way way, string? before, ToolContext ctx)
    {
        if (before == null) return "";
        await WaitForSettle(450, ctx);
        string? framework;
        try { framework = n.El.Current.FrameworkId; }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { return ""; }
        if (!Recovery.Retry(way, framework, before, StateOf(n, way))) return "";
        var job = Task.Run(() =>
        {
            try
            {
                if (way == Recovery.Way.Toggle) ((TogglePattern)n.El.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
                else if (way == Recovery.Way.Select) ((SelectionItemPattern)n.El.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                else ((ExpandCollapsePattern)n.El.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException) { }
        }, ctx.Ct);
        await Task.WhenAny(job, Task.Delay(1500, ctx.Ct));
        var worked = StateOf(n, way) != before;
        ctx.Log?.Write("recover", $"{way} {Arg.Cut(n.Name, 50)}: {(worked ? "worked" : "no effect")}");
        return worked ? " The click had changed nothing, so it was done through Windows directly." : " The click changed nothing, and the direct way did not either.";
    }
}
