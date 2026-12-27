namespace Eychi.Services;

/// <summary>Runs a plan step by step, stops at the first problem, and builds the answer from what was really checked.</summary>
public static class SkillExecutor
{
    /// <summary>EYCHI_SKILLS=0 switches the whole skill layer off (to compare, or if something goes wrong).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("EYCHI_SKILLS") != "0";

    /// <returns>Null when nothing was touched and the normal agent should handle the request.</returns>
    public static async Task<string?> Run(SkillPlan plan, ToolRegistry tools, ToolContext ctx, Func<int, CancellationToken, Task>? delay = null)
    {
        var said = new List<string>();
        foreach (var call in plan.Calls)
        {
            var run = new SkillRun(tools, ctx, call.Args) { Delay = delay ?? Task.Delay };
            SkillResult result;
            try { result = await call.Skill.Run(run); }
            catch (ToolException e) { result = run.Fail(new(e.Message, e.Message, e.Message)); }
            ctx.Log?.Write("skill", $"{call.Skill.Id}: {result.Status}");
            if (result.Status == SkillStatus.NotStarted && said.Count == 0) return null;
            said.Add(result.Message.In(plan.Lang));
            if (result.Status is SkillStatus.Failed or SkillStatus.NotStarted) break;
        }
        return string.Join(" ", said);
    }
}
