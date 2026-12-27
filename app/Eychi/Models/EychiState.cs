namespace Eychi.Models;

/// <summary>What Eychi is doing right now. The pill's look is driven entirely by this.</summary>
public enum EychiState
{
    Idle,       // waiting for a command
    Listening,  // microphone open
    Thinking,   // understanding the request / planning
    Working,    // performing real actions
    Done,       // finished successfully
    Stopped,    // user pressed Stop
    Error,      // something failed
    Approval    // waiting for the user's permission
}

/// <summary>Partial = the answer is being written right now (Detail holds the text so far; the final Done carries the full text).</summary>
public enum ProgressKind { Thinking, Working, Done, Error, Partial }

/// <summary>One honest progress update from an engine. Never report a step that has not happened.</summary>
public sealed record TaskProgress(ProgressKind Kind, string Title, string Detail = "", string? OutputPath = null, bool Pointed = false, bool CanUndo = false);

public sealed record HistoryItem(string Text, DateTime WhenUtc, string Outcome)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string TimeLabel => WhenUtc.ToLocalTime().ToString("dd.MM  HH:mm");
}
