using System.Diagnostics;

namespace Eychi.Services;

public static partial class UiTools
{
    private static readonly object _appsGate = new();
    private static Task<List<AppMatch.App>>? _apps; // the Start menu list, read once: starting PowerShell for every launch was slow

    private static Task<List<AppMatch.App>> LoadApps(bool again)
    {
        lock (_appsGate)
        {
            if (_apps == null || _apps.IsFaulted || _apps.IsCanceled || (again && _apps.IsCompleted))
                _apps = Task.Run(async () => AppMatch.Parse(await RunPowerShell("Get-StartApps | ConvertTo-Json -Compress", 20, CancellationToken.None)));
            return _apps;
        }
    }

    /// <summary>Called at start-up, so the list is ready before the first "open ...".</summary>
    public static void WarmApps() => _ = LoadApps(false).ContinueWith(t => Diagnostics.Note("voice.log", "app list: " + t.Exception!.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted);

    private static async Task<List<AppMatch.App>> FindApps(string name, CancellationToken ct)
    {
        var hits = AppMatch.Find(await LoadApps(false).WaitAsync(ct), name);
        // not there: maybe it was installed after Eychi started
        return hits.Count > 0 ? hits : AppMatch.Find(await LoadApps(true).WaitAsync(ct), name);
    }

    private static string ProcessOf(IntPtr h)
    {
        GetWindowThreadProcessId(h, out int pid);
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    private static (IntPtr h, string title) AppWindow(string app) =>
        TopWindows().FirstOrDefault(w => AppMatch.IsAppWindow(app, w.title, ProcessOf(w.h)));
}
