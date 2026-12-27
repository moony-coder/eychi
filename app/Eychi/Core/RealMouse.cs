namespace Eychi.Services;

/// <summary>How far the PERSON moved the mouse since Eychi last placed the pointer. Movement made by programs is ignored,
/// so a pointer that jumps for another reason is no longer taken for "you touched the mouse".</summary>
public sealed class RealMouse
{
    private readonly object _lock = new();
    private long _dx, _dy;

    /// <summary>False when real movement cannot be told apart; then the old pointer-position rule is used alone.</summary>
    public bool Watching { get; set; }

    public void Moved(int dx, int dy, bool injected)
    {
        if (injected) return;
        lock (_lock) { _dx += dx; _dy += dy; }
    }

    public void Mark() { lock (_lock) _dx = _dy = 0; }

    public long Distance { get { lock (_lock) return Math.Max(Math.Abs(_dx), Math.Abs(_dy)); } }

    public bool Took(int pixels) => !Watching || Distance > pixels;
}
