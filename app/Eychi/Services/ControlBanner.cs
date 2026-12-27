namespace Eychi.Services;

/// <summary>While Eychi controls the mouse and keyboard: what it is doing, on the shared <see cref="Island"/>.</summary>
public static class ControlBanner
{
    public static void Show() => Island.Task(Strings.ControlBannerText);
    public static void Say(string text) { if (UiTools.Active && !string.IsNullOrWhiteSpace(text)) Island.Task(text); }
    public static void Close() => Island.Task(null);
}
