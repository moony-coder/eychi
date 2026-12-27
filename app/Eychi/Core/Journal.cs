using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// Write-ahead record of what ONE task changed on disk, so the pill can offer "Bekor qilish" (undo).
/// Files Eychi created or copied go to the Recycle Bin, moved files go back, deleted files are restored from the Recycle Bin.
/// Things that left the computer (messages, web forms, PowerShell side effects) cannot be undone and are not recorded.
/// </summary>
public sealed class Journal
{
    public sealed record Entry(string Kind, string A, string B = "");

    private readonly List<Entry> _entries = new();
    private readonly string _file;

    public Journal() => _file = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}.json");

    public static string Folder => Path.Combine(Paths.DataFolder, "journal");
    public int Count { get { lock (_entries) return _entries.Count; } }

    /// <summary>kind: created | copied | folder | moved (a = old path, b = new path) | deleted</summary>
    public void Add(string kind, string a, string b = "")
    {
        lock (_entries)
        {
            _entries.Add(new Entry(kind, a, b));
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(_file, JsonSerializer.Serialize(_entries));
                Prune();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("undo record not saved", e); }
        }
    }

    private static void Prune()
    {
        foreach (var old in Directory.EnumerateFiles(Folder).OrderByDescending(f => f).Skip(20))
        {
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Undo the newest task that changed something and was not undone yet. Returns a short report, or null when there is nothing to undo.</summary>
    public static string? UndoLatest()
    {
        string? latest = null;
        try { latest = Directory.Exists(Folder) ? Directory.EnumerateFiles(Folder, "*.json").OrderByDescending(f => f).FirstOrDefault() : null; }
        catch (IOException e) { Diagnostics.Swallowed("undo records not listed", e); }
        if (latest is null) return null;

        List<Entry> entries;
        try { entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(latest)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Diagnostics.Swallowed("undo record not read", e); return null; }

        int done = 0;
        var notes = new List<string>();
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            try
            {
                var note = UndoOne(e);
                if (note is null) done++; else notes.Add(note);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                notes.Add($"{Path.GetFileName(e.A)}: {ex.Message}");
            }
        }
        try { File.Move(latest, Path.ChangeExtension(latest, ".undone"), true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("undo record not marked as used", e); }
        new ActivityLog().Write("undo", $"{done}/{entries.Count} ta amal qaytarildi");
        var text = $"{done} ta amal qaytarildi (fayllar Savatga tushdi, ko‘chirilganlari joyiga qaytdi).";
        if (notes.Count > 0) text += "\nQaytarilmadi: " + string.Join("; ", notes.Take(4));
        return text;
    }

    /// <summary>null = undone (or nothing left to undo); otherwise why it could not be undone.</summary>
    private static string? UndoOne(Entry e)
    {
        bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
        switch (e.Kind)
        {
            case "created" or "copied":
                if (Exists(e.A) && OperatingSystem.IsWindows()) RecycleBin.Send(e.A);
                return null;
            case "folder":
                if (Directory.Exists(e.A))
                {
                    if (Directory.EnumerateFileSystemEntries(e.A).Any()) return $"{Path.GetFileName(e.A)} papkasi bo‘sh emas";
                    Directory.Delete(e.A);
                }
                return null;
            case "moved":
                if (!Exists(e.B)) return null;
                if (Exists(e.A)) return $"{Path.GetFileName(e.A)}: eski joy band";
                Directory.CreateDirectory(Path.GetDirectoryName(e.A)!);
                if (Directory.Exists(e.B)) Directory.Move(e.B, e.A); else File.Move(e.B, e.A);
                return null;
            case "deleted":
                if (Exists(e.A)) return null;
                return OperatingSystem.IsWindows() && RecycleBin.Restore(e.A) ? null : $"{Path.GetFileName(e.A)}: Savatdan o‘zingiz tiklang";
            default:
                return null;
        }
    }
}
