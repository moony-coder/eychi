namespace Eychi.Services;

/// <summary>
/// Which tool calls of ONE AI turn may run at the same time. The AI often asks for several independent reads in one turn ("read these three files",
/// "search two things"); running them one after another makes the user wait for the sum, running them together makes them wait for the slowest.
///
/// The rule is deliberately narrow, because a wrong guess here would mean two actions fighting over the one mouse and keyboard:
///  - only READ-ONLY tools that never touch the screen, the clipboard, the browser session or the task state (see <see cref="SkillCatalog"/>);
///  - only a run of at least two such calls standing next to each other (a read that comes AFTER a file-writing call might depend on it, so it is
///    never started early, and it is never started before the calls in front of it have finished);
///  - never in "careful" mode, where every read may ask the user for permission and several questions at once would be confusing.
/// Results are still handed back to the AI in the order it asked. Pure code, tested on any OS.
/// </summary>
public static class ParallelTools
{
    public static bool IsReadOnly(string name) => SkillCatalog.Of(name).Parallel;

    /// <summary>
    /// The runs that may be started together: (first index, how many). <paramref name="names"/> holds the tool name of every call of the turn, or an
    /// empty string for a call that must not be started early (unknown tool, broken arguments...). Runs shorter than 2 are left out.
    /// </summary>
    public static List<(int Start, int Count)> Runs(IReadOnlyList<string> names, bool allowed)
    {
        var runs = new List<(int, int)>();
        if (!allowed) return runs;
        int i = 0;
        while (i < names.Count)
        {
            if (!IsReadOnly(names[i])) { i++; continue; }
            int j = i;
            while (j < names.Count && IsReadOnly(names[j])) j++;
            if (j - i >= 2) runs.Add((i, j - i));
            i = j;
        }
        return runs;
    }
}
