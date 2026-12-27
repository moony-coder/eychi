// Ported from openSkydive/bridge/openskydive_bridge/hands_off.py at fdd52e9a4b2fffcce89407aaf7065aeb835677df. Modified for Eychi.
// Apache-2.0, see third_party/openSkydive-LICENSE.
using System.Runtime.InteropServices;
namespace Eychi.Services;

/// <summary>Tells whether the person is using the mouse or keyboard, so Eychi waits instead of fighting for them.
/// Input that started the task or answered a question, and Eychi's own input, do not count.</summary>
public sealed class HandsOff
{
    private const double ActiveWithin = 3.0, Grace = 2.0, Chain = 0.5, OwnSlack = 0.5; // seconds
    private readonly Func<double?> _idle;
    private readonly Func<double> _clock;
    private readonly object _lock = new();
    private readonly List<(double From, double To)> _own = new();
    private double _graceUntil = double.NegativeInfinity, _chainEnd = double.NegativeInfinity;
    private double? _actingSince;

    public HandsOff(Func<double?>? idle = null, Func<double>? clock = null)
    {
        _idle = idle ?? (() => null);
        _clock = clock ?? (() => Environment.TickCount64 / 1000.0);
        Started();
    }

    /// <summary>The tools that move the pointer, press keys or bring a window forward.</summary>
    public static bool SendsInput(string tool) => tool is "click_control" or "type_text" or "press_keys" or "repeat_keys" or "act" or "paste_text"
        or "mouse_click" or "mouse_move" or "mouse_scroll" or "mouse_drag" or "close_app" or "close_tab" or "switch_window" or "launch_app" or "screenshot";

    /// <summary>A task began or a question was answered: what was pressed to do that does not count.</summary>
    public void Started() { lock (_lock) { var now = _clock(); _graceUntil = now + Grace; _chainEnd = now; } }
    public void Acting() { lock (_lock) _actingSince = _clock(); }
    public void Acted()
    {
        lock (_lock)
        {
            if (_actingSince is { } from) { _own.Add((from, _clock())); _actingSince = null; }
            Forget();
        }
    }

    public bool UserActive()
    {
        lock (_lock)
        {
            Forget();
            if (_idle() is not { } idle || idle < 0 || idle >= ActiveWithin) return false;
            var last = _clock() - idle;
            if (FollowsStart(last)) return false;
            if (_own.Any(s => s.From - OwnSlack <= last && last <= s.To + OwnSlack)) return false;
            return !(_actingSince is { } since && last >= since - OwnSlack);
        }
    }

    /// <summary>true while a step is held back because the desk is in use, false when it goes on.</summary>
    public static event Action<bool>? Waiting;

    /// <summary>Returns once the desk has been quiet; true when it had to wait. Cancelling (Esc) ends the wait.</summary>
    public async Task<bool> WaitUntilFree(CancellationToken ct, Action? paused = null)
    {
        bool waited = false;
        try
        {
            while (UserActive())
            {
                if (!waited) { waited = true; paused?.Invoke(); Waiting?.Invoke(true); }
                await Task.Delay(200, ct);
            }
        }
        finally { if (waited) Waiting?.Invoke(false); }
        return waited;
    }

    private bool FollowsStart(double last)
    {
        if (last > _graceUntil || last - _chainEnd > Chain) return false;
        _chainEnd = Math.Max(_chainEnd, last);
        return true;
    }

    private void Forget() { var oldest = _clock() - ActiveWithin; _own.RemoveAll(s => s.To + OwnSlack < oldest); }

    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint Size; public uint Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>Seconds since the last real or synthetic input, or null where that cannot be read. EYCHI_NO_PAUSE=1 turns pausing off.</summary>
    public static double? DesktopIdle()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("EYCHI_NO_PAUSE") == "1") return null;
        var info = new LASTINPUTINFO { Size = 8 };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) / 1000.0 : null;
    }
}
