using Eychi.Models;
namespace Eychi.Services;

/// <summary>What the edge of the screen shows (colours from openSkydive's ring.rs).</summary>
public enum EdgeColor { None, Working, Dry, Waiting }

public static class ScreenEdge
{
    public static EdgeColor For(EychiState state, bool waiting, bool dry) =>
        waiting || state == EychiState.Approval ? EdgeColor.Waiting
        : state is EychiState.Thinking or EychiState.Working ? dry ? EdgeColor.Dry : EdgeColor.Working
        : EdgeColor.None;

    /// <summary>A click this soon after the question appeared was aimed at what was there before.</summary>
    public const int AllowDelayMs = 500;
}
