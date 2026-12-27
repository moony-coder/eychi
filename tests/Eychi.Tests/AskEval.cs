using System.Text.Json.Nodes;
using Eychi;
using Eychi.Models;
using Eychi.Services;

/// <summary>Real DeepSeek, fake tools: does Eychi ask when a request is unclear and act when it is clear? Run: ask-eval.bat</summary>
public static class AskEval
{
    sealed class Yes : IUserGate { public Task<bool> ApproveAsync(ApprovalRequest r, CancellationToken ct) => Task.FromResult(true); }

    static readonly (string Say, bool ShouldAsk, string Found)[] Cases =
    [
        ("o‘sha faylni och", true, "No files found."),
        ("open the report", true, "report_5A.docx\nreport_7B.docx"),
        ("unga xabar yubor", true, "No files found."),
        ("o‘chirib tashla", true, "No files found."),
        ("test tayyorla", true, "No files found."),
        ("open Notepad", false, ""),
        ("Excelni och", false, ""),
        ("5-sinf kasrlar bo‘yicha 10 savollik test hujjati yarat", false, ""),
        ("make a Word document with 5 rules for classroom safety", false, ""),
        ("open budget.xlsx", false, "budget.xlsx"),
    ];

    public static async Task<int> Run(int rounds = 3, HttpMessageHandler? handler = null)
    {
        int right = 0, total = 0;
        for (int round = 0; round < rounds; round++)
            foreach (var c in Cases)
            {
                int acted = 0;
                var reg = new ToolRegistry();
                void Add(string name, string about, string reply, bool acts) => reg.Add(new ToolDef(name, about,
                    Arg.Schema("""{"type":"object","properties":{"target":{"type":"string"}}}"""), _ => name,
                    (a, ctx) => { if (acts) acted++; return Task.FromResult(reply); }));
                Add("find_files", "Find files by name.", c.Found, false);
                Add("open_item", "Open a file or web page.", "OK. Opened.", true);
                Add("launch_app", "Start a program.", "OK. Started.", true);
                Add("create_document", "Create a new Word document.", "OK. Created.", true);
                Add("file_operation", "Move, copy, rename or delete a file.", "OK.", true);
                var last = "";
                await foreach (var p in new AgentEngine(reg, new Yes(), true, handler).RunAsync(c.Say, default))
                {
                    if (p.Kind == ProgressKind.Error && p.Detail != LoopGuard.Question) { Console.WriteLine("Stopped, the AI was not reachable: " + p.Detail); return 2; }
                    if (p.Kind is ProgressKind.Done or ProgressKind.Error) last = p.Detail ?? "";
                }
                bool asked = acted == 0 && last.Contains('?');
                bool ok = c.ShouldAsk ? asked : acted > 0;
                total++; if (ok) right++;
                Console.WriteLine($"{(ok ? "OK  " : "BAD ")} {(c.ShouldAsk ? "should ask" : "should act")} | {c.Say} -> {last.Replace('\n', ' ')}");
            }
        Console.WriteLine($"\n{right}/{total} right");
        return right == total ? 0 : 1;
    }
}
