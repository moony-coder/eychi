namespace Eychi.Services;

public enum OrbMode { Hidden, Starting, Listening, Hearing, Recognizing, Awake, Busy, Paused }

/// <summary>The microphone's genuine state, shown on the shared OpenSky <see cref="Island"/>.</summary>
public sealed class ListeningOrb
{
    private volatile bool _hidden = true;

    public void SetLevel(double v)
    {
        if (_hidden) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Island.Level(v));
    }

    public void SetPartial(string? text)
    {
        if (_hidden || string.IsNullOrWhiteSpace(text)) return;
        Island.Voice(text);
    }

    public void ClearPartial()
    {
        if (_hidden) return;
        Island.Voice(Strings.ListeningWord, "#66D7FF");
    }

    public void Set(OrbMode mode, string text = "")
    {
        if (mode is OrbMode.Hidden or OrbMode.Paused)
        {
            _hidden = true;
            Island.Voice(null);
            return;
        }
        _hidden = false;
        var label = text.Length > 0 ? text : mode switch
        {
            OrbMode.Starting    => "Mikrofon ochilmoqda…",
            OrbMode.Recognizing => "Tushunyapman…",
            OrbMode.Busy        => "Ishlayapman…",
            _                   => Strings.ListeningWord
        };
        Island.Voice(
            label,
            mode is OrbMode.Hearing or OrbMode.Awake ? "#FFC861" : "#66D7FF",
            starting: mode == OrbMode.Starting);
    }

    public void Close()
    {
        _hidden = true;
        Island.Voice(null);
    }
}
