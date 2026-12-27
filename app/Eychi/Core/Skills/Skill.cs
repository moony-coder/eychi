using System.Text.Json;
namespace Eychi.Services;

/// <summary>What really happened. Only <see cref="Verified"/> may be reported as done.</summary>
public enum SkillStatus
{
    Verified,   // the result was read back from the computer and is right
    Unverified, // the steps ran, but the result could not be read back
    Failed,     // something was touched, and it did not work
    NotStarted, // nothing was touched: the normal AI agent may take over
}

/// <summary>One sentence in the three user languages. The APP writes the answer, never the AI.</summary>
public sealed record Say(string En, string Uz, string Ru)
{
    public string In(string lang) => lang switch { "en" => En, "ru" => Ru, _ => Uz };
}

public sealed record SkillResult(SkillStatus Status, Say Message);

/// <summary>A spoken form. <paramref name="Pattern"/> is a regex for the WHOLE command; named groups become arguments.</summary>
/// <param name="Fixed">Arguments this wording implies (for example direction=up).</param>
public sealed record Phrase(string Lang, string Pattern, IReadOnlyDictionary<string, string>? Fixed = null);

/// <summary>One reliable action: how people say it, what the AI needs to know, and code that does it AND checks it.</summary>
/// <param name="Id">"area.verb", for example youtube.search.</param>
/// <param name="ForAi">One short line for the router. Every character is paid for.</param>
/// <param name="Args">Argument names; "?" at the end means optional.</param>
/// <param name="Keywords">The router is asked only when the command contains a keyword of some skill.</param>
public sealed record Skill(string Id, string ForAi, string[] Args, string[] Keywords, Phrase[] Phrases, Func<SkillRun, Task<SkillResult>> Run);

public sealed record SkillCall(Skill Skill, IReadOnlyDictionary<string, string> Args);
public sealed record SkillPlan(IReadOnlyList<SkillCall> Calls, string Lang);
