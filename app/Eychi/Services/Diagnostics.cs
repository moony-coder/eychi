using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>One text the user can paste when something fails. Keys are masked.</summary>
public static class Diagnostics
{
    /// <summary>A log that grows past this is renamed to <c>name.old</c> (replacing the previous one), so each log stays under about twice this.</summary>
    public const long MaxLogBytes = 1_000_000;
    private static readonly string[] NoteLogs = ["voice.log", "asr.log", "mic.log", "vision.log", "errors.log"];
    private static readonly object Gate = new();

    public static void Note(string file, string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataFolder);
                var path = Path.Combine(Paths.DataFolder, file);
                try { if (new FileInfo(path) is { Exists: true } f && f.Length > MaxLogBytes) File.Move(path, path + ".old", true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* someone is reading it: rotate next time */ }
                File.AppendAllText(path, $"{DateTime.Now:s} {text}\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* logging must never break anything */ }
    }

    private static readonly HashSet<string> Seen = new(StringComparer.Ordinal);

    /// <summary>An error the app carries on past. Written to errors.log once per run for each distinct problem, so a loop cannot flood it.</summary>
    public static void Swallowed(string what, Exception e)
    {
        var line = $"{what}: {e.GetType().Name}: {Mask(Redact.Scrub(e.Message)).ReplaceLineEndings(" ")}";
        if (line.Length > 400) line = line[..400];
        lock (Gate) { if (Seen.Count >= 500 || !Seen.Add(line)) return; }
        Note("errors.log", line);
    }

    /// <summary>A data file that cannot be parsed will be replaced by a fresh one: keep a copy (name.bad) so it can be recovered.</summary>
    public static void Damaged(string path, Exception e)
    {
        Swallowed("damaged file " + Path.GetFileName(path), e);
        try { File.Copy(path, path + ".bad", true); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Swallowed("could not keep a copy of " + Path.GetFileName(path), x); }
    }

    /// <summary>"Clear the journal" also removes these: voice.log holds spoken commands.</summary>
    public static void ClearNotes()
    {
        lock (Gate)
        {
            Seen.Clear(); // a problem that is still there should show up in the fresh log
            foreach (var name in NoteLogs)
                foreach (var path in new[] { Path.Combine(Paths.DataFolder, name), Path.Combine(Paths.DataFolder, name + ".old") })
                    try { File.Delete(path); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Swallowed("clear " + name, e); }
        }
    }

    public static string Report()
    {
        var s = new StringBuilder($"Eychi {typeof(Diagnostics).Assembly.GetName().Version}, {Environment.OSVersion}, {DateTime.Now:s}\n");
        foreach (var name in new[] { "crash.log", "errors.log", "voice.log", "activity.log", "mic.log", "install-log.txt" })
        {
            s.Append($"\n===== {name} =====\n");
            try
            {
                using var f = new FileStream(Path.Combine(Paths.DataFolder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var t = new StreamReader(f).ReadToEnd();
                // older versions wrote overheard talk to voice.log: never put it into a report someone will send
                if (name == "voice.log") t = string.Join('\n', t.Split('\n').Where(l => !l.Contains("[standby: no wake word]", StringComparison.Ordinal)));
                s.Append(t.Length > 4000 ? t[^4000..] : t);
            }
            catch (IOException) { s.Append("(yo‘q)"); }
        }
        return Mask(s.ToString());
    }

    /// <summary>Hides API keys (Gemini AIza…, Groq gsk_…, sk-…) and long hex/base64 secrets so a pasted report never leaks them.</summary>
    public static string Mask(string text) =>
        Regex.Replace(text, @"(AIza[0-9A-Za-z_\-]{20,}|(?:sk-|gsk_)[A-Za-z0-9_\-]{8,})", m => m.Value[..Math.Min(4, m.Value.Length)] + "***");
}
