using System.Windows;
namespace Eychi.Services;

/// <summary>
/// Intentionally invisible. Eychi drives the user's own mouse pointer and nothing is drawn on top of or around it:
/// no second cursor, no aura, no trail, no click rings, no coloured screen edge.
/// What Eychi is doing is shown in the glass bar at the top of the screen (<see cref="ControlBanner"/>).
/// The members stay so the pointer code that calls them keeps working.
/// </summary>
public static class AgentOverlay
{
    public static void Show() { }
    public static void Close() { }
    public static void Pointer(double x, double y) { }
    public static void Ripple(double x, double y) { }
    public static void Dim(bool on) { }

    /// <summary>What Eychi is doing right now: goes to the top bar.</summary>
    public static void Say(string text) => ControlBanner.Say(text);
}
