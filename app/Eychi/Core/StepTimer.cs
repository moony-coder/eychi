using System.Globalization;
using System.Text;
namespace Eychi.Services;

/// <summary>
/// Where the time of a task goes, step by step: how long the AI thought (model) and how long the tools ran (tools).
/// With this the "per-step latency" can be measured on a real laptop instead of guessed:
/// <c>timing steps 4 | model 1.9 1.2 1.1 0.9 = 5.1s | tools 0.4 0.5 0.3 = 1.2s | parallel runs 1</c>.
/// One timer per task. Pure code with a replaceable clock, tested on any OS.
/// </summary>
public sealed class StepTimer
{
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;

    private readonly List<long> _model = new(), _tools = new();
    private long _since;
    private int _parallelRuns;

    public int Steps => _model.Count;

    /// <summary>The request for the next AI turn goes out now.</summary>
    public void ModelStart() => _since = Clock();
    /// <summary>The AI's answer is complete.</summary>
    public void ModelEnd() => _model.Add(Math.Max(0, Clock() - _since));
    /// <summary>The tools of this turn start now.</summary>
    public void ToolsStart() => _since = Clock();
    /// <summary>The tools of this turn are done. <paramref name="parallelRuns"/> = how many groups of calls ran at the same time.</summary>
    public void ToolsEnd(int parallelRuns = 0) { _tools.Add(Math.Max(0, Clock() - _since)); _parallelRuns += parallelRuns; }

    public long ModelMs => _model.Sum();
    public long ToolsMs => _tools.Sum();

    private static string Sec(long ms) => (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>One line for the activity log. Empty when no AI turn happened.</summary>
    public string Summary()
    {
        if (_model.Count == 0) return "";
        var sb = new StringBuilder($"timing steps {_model.Count} | model ");
        sb.Append(string.Join(' ', _model.Select(Sec))).Append(" = ").Append(Sec(ModelMs)).Append('s');
        sb.Append(" | tools ").Append(_tools.Count == 0 ? "-" : string.Join(' ', _tools.Select(Sec)) + " = " + Sec(ToolsMs) + "s");
        if (_parallelRuns > 0) sb.Append(" | parallel runs ").Append(_parallelRuns);
        return sb.ToString();
    }
}
