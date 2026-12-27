using System.Runtime.InteropServices;
using System.Windows;

namespace Eychi.Services;

/// <summary>Ctrl+Alt pressed and released with no other key. Windows cannot register a modifier-only hotkey, so we poll.</summary>
public sealed class HotkeyService : IDisposable
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private readonly System.Windows.Threading.DispatcherTimer _timer = new(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private bool _escWas;
    private readonly HotkeyChord _chord = new();
    /// <summary>Ctrl+Alt+Space instead of Ctrl+Alt, for systems where the modifier-only tap misfires.</summary>
    public bool NeedsSpace { set => _chord.NeedsSpace = value; }

    public event Action? Pressed;
    /// <summary>Esc went down, in any window.</summary>
    public event Action? EscPressed;
    public bool Registered { get; private set; }

    public HotkeyService(Window window) { }

    private static bool Down(int k) => (GetAsyncKeyState(k) & 0x8000) != 0;

    private bool _hooked;
    public void Register()
    {
        if (!_hooked) { _timer.Tick += OnTick; _hooked = true; }
        _timer.Start();
        Registered = true;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        bool esc = Down(0x1B);
        if (esc && !_escWas && !UiTools.OwnEsc) EscPressed?.Invoke();
        _escWas = esc;
        bool other = false; // includes Shift, so switching the keyboard layout never wakes Eychi
        for (int k = 1; k < 255 && !other; k++)
            if (k is not (0x11 or 0x12 or 0x20 or >= 0xA2 and <= 0xA5) && Down(k)) other = true;
        if (_chord.Feed(Down(0x11), Down(0x12), Down(0xA4), Down(0x20), other, Environment.TickCount64)) Pressed?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        if (_hooked) { _timer.Tick -= OnTick; _hooked = false; }
        Registered = false;
    }
}
