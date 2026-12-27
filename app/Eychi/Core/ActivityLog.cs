using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// A plain-text record of what Eychi did on this computer (one JSON line per action).
/// Lives at %LOCALAPPDATA%\Eychi\activity.log. It never stores file contents, only what was done.
/// </summary>
public sealed class ActivityLog
{
    public static string FilePath => Path.Combine(Paths.DataFolder, "activity.log");
    private static readonly object Gate = new();

    public void Write(string kind, string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataFolder);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 1_000_000) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, JsonSerializer.Serialize(new { t = DateTime.Now.ToString("s"), kind, text = Arg.Cut(Redact.Scrub(text), 300) }) + "\n");
            }
        }
        catch (Exception e) { Diagnostics.Swallowed("activity.log not written", e); /* logging must never break a task */ }
    }

    public static List<(string When, string Kind, string Text)> Recent(int count)
    {
        var list = new List<(string, string, string)>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadLines(FilePath).Reverse().Take(count))
            {
                try
                {
                    using var d = JsonDocument.Parse(line);
                    var r = d.RootElement;
                    list.Add((r.GetProperty("t").GetString() ?? "", r.GetProperty("kind").GetString() ?? "", r.GetProperty("text").GetString() ?? ""));
                }
                catch { }
            }
        }
        catch { }
        return list;
    }

    public static void Clear() { TaskLog.Clear(); Diagnostics.ClearNotes(); try { File.Delete(FilePath); File.Delete(FilePath + ".old"); } catch (Exception e) { Diagnostics.Swallowed("activity.log not cleared", e); } }
}
