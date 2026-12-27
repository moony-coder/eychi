namespace Eychi.Services;

/// <summary>
/// Ctrl + left Alt (optionally with Space) tapped with nothing else. Fires once, on release. The right Alt is AltGr on many layouts and never counts.
/// </summary>
public sealed class HotkeyChord
{
    public bool NeedsSpace { get; set; }
    private bool _armed, _spoiled, _space;
    private long _at;

    /// <param name="other">Any key or mouse button besides Ctrl, Alt and Space is down (Shift counts).</param>
    public bool Feed(bool ctrl, bool alt, bool leftAlt, bool space, bool other, long nowMs)
    {
        if (ctrl && leftAlt && !_armed) { _armed = true; _at = nowMs; }
        if (_armed)
        {
            if (space) _space = true;
            if (other || (space && !NeedsSpace)) _spoiled = true;
        }
        if (ctrl || alt) return false;
        bool fire = _armed && !_spoiled && (!NeedsSpace || _space) && nowMs - _at <= 1500;
        _armed = _spoiled = _space = false;
        return fire;
    }
}
