using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// Things the user wants Eychi to remember between sessions (their grade, subject, how they like documents).
/// Plain JSON in %LOCALAPPDATA%\Eychi\memory.json, on this computer only. Never sent anywhere except as part of the prompt of a task.
/// </summary>
public static class MemoryStore
{
    public const int MaxFacts = 40, MaxLength = 200;
    private static readonly object Lock = new();
    private static string FilePath => Path.Combine(Paths.DataFolder, "memory.json");

    public static List<string> Load()
    {
        lock (Lock)
        {
            try
            {
                if (!File.Exists(FilePath)) return [];
                return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? [];
            }
            catch (JsonException e) { Diagnostics.Damaged(FilePath, e); return []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("memory not read", e); return []; }
        }
    }

    /// <summary>Adds a fact. Returns false if it was already known. The oldest fact is dropped when the list is full.</summary>
    public static bool Add(string fact)
    {
        fact = Normalize(fact);
        lock (Lock)
        {
            var all = Load();
            if (all.Any(f => f.Equals(fact, StringComparison.OrdinalIgnoreCase))) return false;
            all.Add(fact);
            while (all.Count > MaxFacts) all.RemoveAt(0);
            Save(all);
            return true;
        }
    }

    /// <summary>Removes every fact that contains the given text. Returns how many were removed.</summary>
    public static int Remove(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return 0;
        lock (Lock)
        {
            var all = Load();
            int n = all.RemoveAll(f => f.Contains(text, StringComparison.OrdinalIgnoreCase));
            if (n > 0) Save(all);
            return n;
        }
    }

    public static void Clear() { lock (Lock) { try { File.Delete(FilePath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("memory not cleared", e); } } }

    internal static string Normalize(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > MaxLength ? s[..MaxLength] : s;
    }

    private static void Save(List<string> all)
    {
        Directory.CreateDirectory(Paths.DataFolder);
        var tmp = FilePath + "." + Environment.ProcessId + "." + Environment.CurrentManagedThreadId + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(all));
        // On Windows, AV scanners or rapid sequential saves can briefly lock the target, causing UnauthorizedAccessException/IOException.
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(tmp, FilePath, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 6) { try { File.Delete(tmp); } catch { } throw; }
                Thread.Sleep(25 * attempt);
            }
        }
    }
}

public static class MemoryTools
{
    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("remember",
            "Save one short, lasting fact about the user so you know it in future conversations (their name, grade or subject they teach, preferred language or document style). " +
            "Use it only when the user asks you to remember something, or states a clearly lasting preference. Never save passwords, ID or bank data, health data, or anything about other people.",
            Arg.Schema("""{"type":"object","properties":{"fact":{"type":"string","description":"One short sentence, in the user's language"}},"required":["fact"]}"""),
            a => "Eslab qolinmoqda",
            (a, ctx) =>
            {
                var fact = a.Str("fact", true, 400);
                if (System.Text.RegularExpressions.Regex.IsMatch(fact, @"(?i)parol|password|\bpin\b|karta raqam|card number|pasport|passport|\b\d{9,}\b"))
                    throw new ToolException("This looks like sensitive data. Eychi does not store it.");
                var added = MemoryStore.Add(fact);
                ctx.Log?.Write("memory", "saved");
                return Task.FromResult(added ? "Saved." : "Already known.");
            }));

        r.Add(new ToolDef("forget",
            "Delete remembered facts that contain the given text. Use when the user asks you to forget something.",
            Arg.Schema("""{"type":"object","properties":{"text":{"type":"string","description":"Part of the fact to delete"}},"required":["text"]}"""),
            a => "Unutilmoqda",
            (a, ctx) =>
            {
                int n = MemoryStore.Remove(a.Str("text", true, 200));
                ctx.Log?.Write("memory", $"forgot {n}");
                return Task.FromResult(n == 0 ? "Nothing matched." : $"Forgot {n} fact(s).");
            }));
    }
}
