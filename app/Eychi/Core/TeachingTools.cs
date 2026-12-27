using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>Subject-independent teaching operations, built on the ordinary document and spreadsheet tools.</summary>
public static class TeachingTools
{
    private static readonly (string Key, string Title)[] Parts =
        [("plan", "Lesson plan"), ("support", "Worksheet A (support)"), ("core", "Worksheet B (core)"), ("extension", "Worksheet C (extension)"), ("answers", "Answer key and rubric")];

    private static async Task<string> Make(ToolRegistry r, string tool, JsonObject args, ToolContext ctx) =>
        await ToolRunner.Run(r.Find(tool) ?? throw new ToolException(tool + " is not available."), JsonSerializer.SerializeToElement(args), ctx);

    public static void Register(ToolRegistry r)
    {
        var blocks = """{"type":"array","items":{"type":"object","properties":{"type":{"type":"string","enum":["heading","paragraph","bullets","numbered","table","pagebreak"]},"level":{"type":"integer"},"text":{"type":"string"},"items":{"type":"array","items":{"type":"string"}},"columns":{"type":"array","items":{"type":"string"}},"rows":{"type":"array","items":{"type":"array","items":{"type":"string"}}}},"required":["type"]}}""";
        r.Add(new ToolDef("lesson_pack",
            "A full lesson in any subject as 5 Word files: plan (objectives, timed stages, activities), three worksheets (support, core, extension) and an answer key with a marking rubric. Write complete content for every part.",
            Arg.Schema("{\"type\":\"object\",\"properties\":{\"topic\":{\"type\":\"string\"}," + string.Join(",", Parts.Select(p => $"\"{p.Key}\":{blocks}")) + "},\"required\":[\"topic\",\"plan\",\"support\",\"core\",\"extension\",\"answers\"]}"),
            a => "Dars to‘plami: " + a.Str("topic", false, 60),
            async (a, ctx) =>
            {
                var topic = a.Str("topic", true, 80).Trim();
                foreach (var p in Parts)
                    if (a.Items(p.Key, 200).Length == 0) throw new ToolException($"'{p.Key}' is empty: write all five parts.");
                var made = new List<string>();
                foreach (var p in Parts)
                {
                    var doc = new JsonObject { ["title"] = $"{topic} - {p.Title}", ["blocks"] = JsonNode.Parse(a.GetProperty(p.Key).GetRawText()) };
                    var result = await Make(r, "create_document", doc, ctx);
                    if (result.StartsWith("ERROR") || result.StartsWith("DENIED")) return $"{result}\nAlready made: {string.Join(", ", made)}";
                    made.Add(p.Title);
                }
                return "OK. Made: " + string.Join(", ", made) + ".";
            }));

        r.Add(new ToolDef("progress_report",
            "Excel report of how each student's percentages changed across tests (oldest first), with average and change as formulas. Use only results the user gave.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"tests":{"type":"array","items":{"type":"string"}},"students":{"type":"array","items":{"type":"object","properties":{"name":{"type":"string"},"percents":{"type":"array","items":{"type":"number"}}},"required":["name","percents"]}}},"required":["title","tests","students"]}"""),
            a => "O‘sish hisoboti",
            async (a, ctx) =>
            {
                var tests = a.Strings("tests", 20); var students = a.Items("students", 200);
                if (tests.Length < 2 || students.Length == 0) throw new ToolException("Give at least two tests and one student.");
                string last = ((char)('A' + tests.Length)).ToString();
                var rows = new JsonArray();
                foreach (var s in students)
                {
                    var marks = s.Items("percents", 20); int n = rows.Count + 2;
                    if (marks.Length != tests.Length) throw new ToolException($"{s.Str("name")}: needs {tests.Length} results.");
                    var row = new JsonArray(JsonValue.Create(s.Str("name", true, 80)));
                    foreach (var m in marks) row.Add(m.GetDouble());
                    row.Add($"=ROUND(AVERAGE(B{n}:{last}{n}),1)");
                    row.Add($"={last}{n}-B{n}");
                    rows.Add(row);
                }
                var columns = new JsonArray(new[] { "Student" }.Concat(tests).Append("Average").Append("Change").Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
                return await Make(r, "create_spreadsheet", new JsonObject { ["title"] = a.Str("title", true, 80), ["sheets"] = new JsonArray(new JsonObject { ["name"] = "Progress", ["columns"] = columns, ["rows"] = rows }) }, ctx);
            }));

        r.Add(new ToolDef("gradebook",
            "Make an Excel gradebook from marks the user gave: totals, percentages and the class average are formulas. Never invent students or marks.",
            Arg.Schema("""{"type":"object","properties":{"title":{"type":"string"},"tasks":{"type":"array","items":{"type":"string"}},"max":{"type":"array","items":{"type":"number"}},"students":{"type":"array","items":{"type":"object","properties":{"name":{"type":"string"},"marks":{"type":"array","items":{"type":"number"}}},"required":["name","marks"]}}},"required":["title","tasks","max","students"]}"""),
            a => "Baholar jadvali",
            async (a, ctx) =>
            {
                var tasks = a.Strings("tasks", 20); var max = a.Items("max", 20); var students = a.Items("students", 200);
                if (tasks.Length == 0 || max.Length != tasks.Length || students.Length == 0) throw new ToolException("Give tasks, one max per task, and students.");
                double full = max.Sum(m => m.GetDouble());
                if (full <= 0) throw new ToolException("Maximum marks must be above zero.");
                string Col(int i) => ((char)('A' + i)).ToString();
                string last = Col(tasks.Length), total = Col(tasks.Length + 1), percent = Col(tasks.Length + 2);
                var rows = new JsonArray();
                foreach (var s in students)
                {
                    var marks = s.Items("marks", 20); int n = rows.Count + 2;
                    if (marks.Length != tasks.Length) throw new ToolException($"{s.Str("name")}: needs {tasks.Length} marks.");
                    var row = new JsonArray(JsonValue.Create(s.Str("name", true, 80)));
                    foreach (var m in marks) row.Add(m.GetDouble());
                    row.Add($"=SUM(B{n}:{last}{n})");
                    row.Add($"=ROUND({total}{n}/{full.ToString(System.Globalization.CultureInfo.InvariantCulture)}*100,1)");
                    rows.Add(row);
                }
                rows.Add(new JsonArray(new[] { "Class average" }.Concat(tasks.Select(_ => "")).Append("").Append($"=AVERAGE({percent}2:{percent}{rows.Count + 1})").Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()));
                var columns = new JsonArray(new[] { "Student" }.Concat(tasks).Append("Total").Append("%").Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
                return await Make(r, "create_spreadsheet", new JsonObject { ["title"] = a.Str("title", true, 80), ["sheets"] = new JsonArray(new JsonObject { ["name"] = "Marks", ["columns"] = columns, ["rows"] = rows }) }, ctx);
            }));
    }
}
