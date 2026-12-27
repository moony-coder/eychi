using System.IO;
using System.Collections.ObjectModel;
using System.Text.Json;
using Eychi.Models;

namespace Eychi.Services;

/// <summary>
/// Remembers the last tasks, in plain text on this computer only:
/// %LOCALAPPDATA%\Eychi\history.json  (the user can open or delete it at any time).
/// </summary>
public sealed class HistoryStore
{
    private const int MaxItems = 30;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Eychi", "history.json");

    public ObservableCollection<HistoryItem> Items { get; } = new();

    public HistoryStore()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var loaded = JsonSerializer.Deserialize<List<HistoryItem>>(File.ReadAllText(FilePath));
            if (loaded == null) return;
            foreach (var item in loaded.Take(MaxItems)) Items.Add(item);
        }
        catch (Exception e)
        {
            // A damaged history file must never stop the app from starting.
            if (e is JsonException) Diagnostics.Damaged(FilePath, e);
            else Diagnostics.Swallowed("history not read", e);
        }
    }

    public void Add(string text)
    {
        Items.Insert(0, new HistoryItem(text, DateTime.UtcNow, ""));
        while (Items.Count > MaxItems) Items.RemoveAt(Items.Count - 1);
        Save();
    }

    public void SetLatestOutcome(string outcome)
    {
        if (Items.Count == 0) return;
        Items[0] = Items[0] with { Outcome = outcome };
        Save();
    }

    public void Clear()
    {
        Items.Clear();
        Save();
    }

    private void Save()
    {
        try
        {
            AppSettings.WriteAtomic(FilePath, JsonSerializer.Serialize(Items.ToList()));
        }
        catch (Exception e)
        {
            // Not being able to save history is not worth interrupting the user.
            Diagnostics.Swallowed("history not saved", e);
        }
    }
}
