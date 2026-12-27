namespace Eychi.Services;

public enum OfficeAsk { No, Yes, Danger }

/// <summary>What a command does in ONE program. <paramref name="Do"/> gets the running Office application and returns
/// a Func&lt;bool&gt; that reads the result back (proof), a string that IS the answer, or null when nothing can be read back.</summary>
public sealed record OfficeImpl(string App, Func<dynamic, OfficeArgs, object?> Do);

/// <summary>One command = one row. See OfficeCatalog.</summary>
public sealed record OfficeOp(string Id, string[] Keywords, Phrase[] Phrases, Say Done, OfficeImpl[] Apps)
{
    public OfficeAsk Ask { get; init; } = OfficeAsk.No;
    /// <summary>Arguments the self-test uses on a scratch file. Every named group of the phrases needs one.</summary>
    public Dictionary<string, string> Sample { get; init; } = new();
    /// <summary>False for commands that write files to disk or start a slideshow.</summary>
    public bool InSelfTest { get; init; } = true;
}

public sealed class OfficeArgs(IReadOnlyDictionary<string, string> values)
{
    public string Text(string name) =>
        values.TryGetValue(name, out var v) && v.Trim().Length is > 0 and <= 2000 ? v.Trim() : throw new ToolException($"'{name}' is missing or too long.");

    public int Int(string name, int min, int max) =>
        int.TryParse(Text(name), out var n) && n >= min && n <= max ? n : throw new ToolException($"'{name}' must be a number from {min} to {max}.");
}
