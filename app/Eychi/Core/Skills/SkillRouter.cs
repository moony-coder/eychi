using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// For wording the phrase list does not know: ONE small DeepSeek request that only chooses skills. No long rules, no screen, no history.
/// Anything it cannot express fully with skills goes to the normal agent.
/// </summary>
public static class SkillRouter
{
    public static JsonObject Payload(SkillRegistry skills, string request)
    {
        var list = string.Join("\n", skills.MatchingSkills(request).Select(s => $"{s.Id}({string.Join(",", s.Args)}): {s.ForAi}"));
        var system = "You turn a Windows voice command (English, Uzbek or Russian; may have recognition mistakes) into skill calls. " +
                     "Always call route. Use skills ONLY if together they do the WHOLE command; otherwise give steps: []. Never invent arguments.\nSkills:\n" + list;
        var tool = new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = "route",
                ["description"] = "The skills to run, in order.",
                ["parameters"] = Arg.Schema("""{"type":"object","properties":{"lang":{"type":"string","enum":["en","uz","ru"]},"steps":{"type":"array","items":{"type":"object","properties":{"skill":{"type":"string"},"args":{"type":"object"}},"required":["skill"]}}},"required":["lang","steps"]}""")
            }
        };
        var p = DeepSeek.Payload(system, [new JsonObject { ["role"] = "user", ["content"] = request }], new JsonArray(tool), null, false);
        p["max_tokens"] = 300;
        p["temperature"] = 0;
        return p;
    }

    /// <summary>The AI's choice, checked: unknown skill, missing argument or bad JSON means "not mine".</summary>
    public static SkillPlan? Read(SkillRegistry skills, JsonObject? message)
    {
        try
        {
            if (message?["tool_calls"] is not JsonArray { Count: 1 } calls || calls[0]?["function"]?["name"]?.GetValue<string>() != "route") return null;
            using var doc = JsonDocument.Parse(calls[0]!["function"]!["arguments"]!.GetValue<string>());
            var root = doc.RootElement;
            var lang = root.TryGetProperty("lang", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()! : "uz";
            var steps = new List<SkillCall>();
            foreach (var step in root.GetProperty("steps").EnumerateArray())
            {
                if (skills.Find(step.GetProperty("skill").GetString() ?? "") is not { } skill) return null;
                var args = new Dictionary<string, string>();
                if (step.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object)
                    foreach (var v in a.EnumerateObject())
                        args[v.Name] = v.Value.ValueKind == JsonValueKind.String ? v.Value.GetString()! : v.Value.GetRawText();
                if (skill.Args.Any(n => !n.EndsWith('?') && (!args.TryGetValue(n, out var x) || x.Length == 0 || x.Length > 500))) return null;
                steps.Add(new(skill, args));
            }
            return steps.Count is > 0 and <= 4 ? new(steps, lang) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { return null; }
    }
}
