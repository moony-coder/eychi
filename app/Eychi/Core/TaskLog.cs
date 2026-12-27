using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// One line per task: how long, how many AI calls and tools, what it cost and how it ended. Stays on this PC
/// (%LOCALAPPDATA%\Eychi\tasks.jsonl); tools\bench\report.ps1 reads it. "done" means Eychi SAID it was done: only a person can tell whether it was right.
/// </summary>
public static class TaskLog
{
    public sealed record Entry(string Time, string Request, string Path, string Outcome, double Seconds, int AiCalls, int Tools, int Errors, double Usd, int TokensIn, int TokensOut);

    public static string FilePath => System.IO.Path.Combine(Paths.DataFolder, "tasks.jsonl");
    private static readonly object Gate = new();

    public static void Write(Entry e)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataFolder);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 1_000_000) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, JsonSerializer.Serialize(e with { Request = Arg.Cut(Diagnostics.Mask(ScreenText.Mask(e.Request)), 200) }) + "\n");
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("tasks.jsonl not written", x); /* logging must never break a task */ }
    }

    public static void Clear()
    {
        try { File.Delete(FilePath); File.Delete(FilePath + ".old"); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("tasks.jsonl not cleared", x); }
    }
}
