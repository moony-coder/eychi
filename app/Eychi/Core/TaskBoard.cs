using System.Text;
namespace Eychi.Services;

public enum StepState { Running, Done, Failed, Denied }

/// <summary>One tool run of the current task, as it really happened.</summary>
public sealed record TaskStep(string Skill, string Label, StepState State);

/// <summary>
/// The steps of one task, written by ToolRunner (so fast path, replay, batch and run_plan steps are all here).
/// Nothing is listed before it starts; what is still to do comes only from the AI's own plan. Thread safe: reads can run together.
/// </summary>
public sealed class TaskBoard
{
    private const int Shown = 15;
    private readonly List<TaskStep> _steps = new();

    /// <summary>Plan steps and containers are not work on their own.</summary>
    private static bool Listed(string tool) => SkillCatalog.Of(tool).Skill != "Planning";

    public int Begin(string tool, string label)
    {
        if (!Listed(tool)) return -1;
        lock (_steps) { _steps.Add(new(SkillCatalog.Of(tool).Skill, label, StepState.Running)); return _steps.Count - 1; }
    }

    public void End(int index, StepState state)
    {
        if (index < 0) return;
        lock (_steps) _steps[index] = _steps[index] with { State = state };
    }

    public IReadOnlyList<TaskStep> Steps { get { lock (_steps) return _steps.ToList(); } }

    /// <summary>✓ done, ✗ failed or refused, … running, ○ planned and not done yet.</summary>
    public string Describe(IReadOnlyList<PlanStep>? plan = null)
    {
        var steps = Steps;
        var sb = new StringBuilder();
        if (steps.Count > Shown) sb.Append($"({steps.Count - Shown} ta oldingi qadam)\n");
        foreach (var s in steps.Skip(Math.Max(0, steps.Count - Shown)))
            sb.Append(s.State switch { StepState.Done => "✓ ", StepState.Running => "… ", _ => "✗ " }).Append(s.Label)
              .Append(s.State == StepState.Denied ? " (ruxsat berilmadi)" : "").Append('\n');
        if (plan != null)
            foreach (var p in plan.ToArray().Where(p => !p.Done)) sb.Append("○ ").Append(p.Text).Append('\n');
        return sb.ToString().TrimEnd();
    }
}
