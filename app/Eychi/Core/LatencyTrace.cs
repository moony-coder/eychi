using System.Text;
namespace Eychi.Services;

/// <summary>
/// Measures what the user feels: how long from the first sound of a command to the first thing Eychi actually does.
/// The voice code calls <see cref="Mark"/> at each stage; when "action" is marked, one line is written (voice.log) such as
/// <c>trace speech→first-partial 480ms | →wake 520ms | →command(early) 700ms | →action 790ms</c>. Pure code, tested on any OS.
/// </summary>
public static class LatencyTrace
{
    private static readonly object Gate = new();
    private static readonly List<(string name, long at)> Marks = new();
    private static bool _open;
    /// <summary>Replaceable clock (milliseconds) so tests do not need to wait.</summary>
    public static Func<long> Clock { get; set; } = () => Environment.TickCount64;
    /// <summary>Where the finished line goes. Default: voice.log.</summary>
    public static Action<string> Sink { get; set; } = line => Diagnostics.Note("voice.log", line);
    /// <summary>The last finished line (for tests and for the status screen).</summary>
    public static string Last { get; private set; } = "";

    /// <summary>Begins a new measurement at the first sound of a phrase. An unfinished older one is dropped.</summary>
    public static void Begin()
    {
        lock (Gate) { Marks.Clear(); Marks.Add(("speech", Clock())); _open = true; }
    }

    /// <summary>The phrase was not a command: forget the measurement so a later typed task is not timed from old speech.</summary>
    public static void Abort() { lock (Gate) { _open = false; Marks.Clear(); } }

    /// <summary>Records a stage. Only the first mark of each name counts. "action" ends the measurement and writes the line.</summary>
    public static void Mark(string name)
    {
        string? line = null;
        lock (Gate)
        {
            if (!_open || Marks.Any(m => m.name == name)) return;
            Marks.Add((name, Clock()));
            if (name != "action") return;
            var t0 = Marks[0].at;
            var sb = new StringBuilder("trace");
            for (int i = 1; i < Marks.Count; i++) sb.Append(i == 1 ? " " : " | ").Append('→').Append(Marks[i].name).Append(' ').Append(Marks[i].at - t0).Append("ms");
            line = sb.ToString(); Last = line; _open = false;
        }
        Sink(line);
    }
}
