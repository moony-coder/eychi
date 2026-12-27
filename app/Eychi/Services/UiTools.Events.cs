using System.Runtime.InteropServices;
using System.Windows.Automation;
namespace Eychi.Services;

public static partial class UiTools
{
    private static readonly UiPulse Pulse = new();
    private static readonly object WatchLock = new();
    private static IntPtr _watched;
    private static Task _watchJob = Task.CompletedTask;
    private static AutomationElement? _watchedRoot;
    private static readonly StructureChangedEventHandler OnStructure = (_, _) => Pulse.Signal();

    /// <summary>Listens for changes in the target window. Runs in the background (subscribing can be slow or hang in a busy app) and never throws:
    /// without events everything still works by polling.</summary>
    private static void WatchTarget()
    {
        lock (WatchLock)
        {
            var target = _target;
            if (target == _watched || !HasTarget) return;
            _watched = target;
            // one after another, on a pool thread: UI Automation forbids adding and removing handlers from the UI thread
            _watchJob = _watchJob.ContinueWith(_ =>
            {
                try
                {
                    if (_watchedRoot != null) Automation.RemoveStructureChangedEventHandler(_watchedRoot, OnStructure);
                }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or ArgumentException or COMException) { }
                _watchedRoot = null;
                try
                {
                    var root = AutomationElement.FromHandle(target);
                    Automation.AddStructureChangedEventHandler(root, TreeScope.Subtree, OnStructure);
                    _watchedRoot = root;
                }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or ArgumentException or COMException) { }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Is a control whose name contains <paramref name="name"/> in the front window right now?</summary>
    private static async Task<bool> Present(string name, CancellationToken ct)
    {
        TrackForeground();
        WatchTarget();
        var job = Task.Run(() => TakeSnapshot(true, name, 20, ct), ct);
        if (await Task.WhenAny(job, Task.Delay(6000, ct)) != job) throw new ToolException("The window is too slow to describe itself. Use look_screen to check.");
        return (await job).Any(n => n.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Puts text into a native field through UI Automation and reads it back. False = nothing was confirmed, type it the ordinary way.</summary>
    private static async Task<bool> TrySetText(Node n, string text, bool replace, CancellationToken ct)
    {
        var job = Task.Run(() =>
        {
            try
            {
                if (n.El.Current.IsPassword || !n.El.TryGetCurrentPattern(ValuePattern.Pattern, out var p)) return false;
                var value = (ValuePattern)p;
                if (!ActionChecks.MaySetDirectly(n.El.Current.FrameworkId, n.Role, replace, value.Current.IsReadOnly)) return false;
                value.SetValue(text);
                return ActionChecks.SameText(value.Current.Value, text);
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or ArgumentException or COMException) { return false; }
        }, ct);
        return await Task.WhenAny(job, Task.Delay(2000, ct)) == job && await job;
    }
}
