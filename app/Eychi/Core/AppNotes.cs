namespace Eychi.Services;

/// <summary>Short, per-app shortcuts and trap warnings loaded ONLY when that app is in front (Part 13).</summary>
public static class AppNotes
{
    public const string Telegram =
        "APP NOTE (Telegram): Ctrl+0 = Saved Messages, Ctrl+F = search chats. To write a message click bottom [edit], never top search. Window title may be a chat name. Never send without approval.";

    public const string Browser =
        "APP NOTE (Browser): Ctrl+L = address bar, Ctrl+T = new tab, Ctrl+W = close tab (never close_app for a site), Ctrl+Shift+T = reopen tab, Ctrl+F = find, Alt+Left = back, F5 = refresh. On YouTube use '/', not Ctrl+L.";

    public const string Word =
        "APP NOTE (Word): Prefer office_read/office_write over clicking. Ctrl+S = save, Ctrl+End = document end, Ctrl+H = replace, Ctrl+P = print. For a brand-new file use create_document.";

    public const string Excel =
        "APP NOTE (Excel): Prefer office_read/office_write over clicking cells. Ctrl+G = Go To cell, Ctrl+S = save, F2 = edit cell, Ctrl+Home = A1. For a brand-new file use create_spreadsheet. Formulas use English names and commas.";

    public const string Explorer =
        "APP NOTE (Explorer): Prefer file_operation/find_files/list_folder over mouse dragging. Ctrl+L = address bar, Ctrl+Shift+N = new folder, F2 = rename, Alt+Up = parent folder, Alt+Left = back.";

    /// <summary>Matches "process|title" (process wins over title so "winword|telegram.docx" loads Word, not Telegram). Returns null for other apps.</summary>
    public static string? For(string? frontInfo)
    {
        if (string.IsNullOrWhiteSpace(frontInfo)) return null;
        string proc = "", title = frontInfo;
        int sep = frontInfo.IndexOf('|');
        if (sep >= 0) { proc = frontInfo[..sep].Trim().ToLowerInvariant(); title = frontInfo[(sep + 1)..].Trim().ToLowerInvariant(); }
        else title = frontInfo.Trim().ToLowerInvariant();

        if (proc.Length > 0)
        {
            var byProc = MatchProcess(proc);
            if (byProc != null) return byProc;
            // Known unrelated process (e.g. notepad editing "excel_notes.txt"): do not load the wrong app's notes.
            return null;
        }
        return MatchTitle(title);
    }

    private static string? MatchProcess(string p)
    {
        if (p.EndsWith(".exe", StringComparison.Ordinal)) p = p[..^4];
        return p switch
        {
            "telegram" or "ayugram" or "unigram" => Telegram,
            "chrome" or "msedge" or "firefox" or "brave" or "opera" => Browser,
            "winword" => Word,
            "excel" => Excel,
            "explorer" => Explorer,
            _ => null
        };
    }

    private static string? MatchTitle(string t)
    {
        if (t.Contains("telegram", StringComparison.Ordinal)) return Telegram;
        if (t.Contains("google chrome", StringComparison.Ordinal) || t.Contains("microsoft edge", StringComparison.Ordinal) || t.Contains("mozilla firefox", StringComparison.Ordinal)) return Browser;
        if (t.EndsWith(" - word", StringComparison.Ordinal) || t.Contains("microsoft word", StringComparison.Ordinal)) return Word;
        if (t.EndsWith(" - excel", StringComparison.Ordinal) || t.Contains("microsoft excel", StringComparison.Ordinal)) return Excel;
        if (t.Contains("file explorer", StringComparison.Ordinal) || t.Contains("проводник", StringComparison.Ordinal)) return Explorer;
        return null;
    }
}
