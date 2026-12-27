using System.Text.Json;
namespace Eychi.Services;

/// <summary>Small settings file: %LOCALAPPDATA%\Eychi\settings.json (plain text, only on this computer).</summary>
public sealed class AppSettings
{
    public bool Onboarded { get; set; }
    public string AcceptedPrivacyVersion { get; set; } = "";
    /// <summary>Onboarding role: "teacher" | "general" | "" (not answered yet).</summary>
    public string UserRole { get; set; } = "";
    public bool IsTeacher => string.Equals(UserRole, "teacher", StringComparison.OrdinalIgnoreCase);
    /// <summary>careful = ask for everything | auto = ask only for dangerous things | full = never ask</summary>
    public string AutonomyLevel { get; set; } = "auto";
    /// <summary>Uzbek output of the local speech model: uz-Latn (Latin, default), uz-Latin-Russian (mixed) or uz-Cyrl (Cyrillic). The wake word "Eychi" is matched best in Latin.</summary>
    public string VoiceScript { get; set; } = "uz-Latn";
    /// <summary>Listen all the time for the wake word "Eychi" (off by default; the on-screen orb shows it is on).</summary>
    public bool AlwaysListen { get; set; }
    /// <summary>true = the old behaviour: Ctrl+Alt records one command. false = Ctrl+Alt starts a conversation that lasts until Esc.</summary>
    public bool PushToTalk { get; set; }
    public bool HotkeyWithSpace { get; set; }
    /// <summary>End a conversation after this many quiet minutes; 0 = only Esc or "stop listening" ends it.</summary>
    public int SessionIdleMinutes { get; set; }
    /// <summary>One-time switch to push-to-talk: an older saved "always listen" is turned off once; Settings can turn it on again.</summary>
    public bool PushToTalkApplied { get; set; }
    /// <summary>Start simple commands ("Chrome'ni och") while the sentence is still being spoken, as soon as they are clear and stable.</summary>
    public bool EarlyAct { get; set; } = true;
    /// <summary>When the wake word is heard, read the front window and warm up the AI connection in the background, so the first step is faster.</summary>
    public bool Precapture { get; set; } = true;
    /// <summary>The mouse pointer moves about twice as fast.</summary>
    public bool FastPointer { get; set; }
    /// <summary>Atmospheric sky scene behind windows: auto | night | space | twilight | clouds.</summary>
    public string SkyTheme { get; set; } = "auto";
    /// <summary>Preferred microphone product name; empty = Windows default input device.</summary>
    public string MicDeviceName { get; set; } = "";
    /// <summary>Use on-demand Gemini Vision (REST, no Live audio) for "what is this?" / "guide me" screen questions.</summary>
    public bool GeminiVisionEnabled { get; set; } = true;
    /// <summary>Gemini Vision model for on-demand screen help (default gemini-3.5-flash-lite).</summary>
    public string GeminiVisionModel { get; set; } = "gemini-3.5-flash-lite";

    public const string PrivacyVersion = "2026-12-b"; // bumped when screenshots (screen control) were added: everyone is asked again
    /// <summary>True until the person has accepted the CURRENT privacy text.</summary>
    public bool NeedsConsent => !Onboarded || AcceptedPrivacyVersion != PrivacyVersion;
    private static string FilePath => Path.Combine(Paths.DataFolder, "settings.json");

    public static AppSettings Load()
    {
        AppSettings? s = null;
        try { if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)); }
        catch (Exception e) // a damaged settings file means: start fresh
        {
            if (e is JsonException) Diagnostics.Damaged(FilePath, e);
            else Diagnostics.Swallowed("settings not read", e);
        }
        if (s == null) return new() { PushToTalkApplied = true };
        // Preserve a user's saved AlwaysListen choice on upgrade instead of silently turning it off.
        if (!s.PushToTalkApplied) { s.PushToTalkApplied = true; s.Save(); }
        return s;
    }

    /// <summary>Atomic temp-file write with brief retry on transient Windows file locks (AV/indexer).</summary>
    public static void WriteAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + "." + Environment.ProcessId + "." + Environment.CurrentManagedThreadId + ".tmp";
        File.WriteAllText(tmp, content);
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(tmp, path, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 6) { try { File.Delete(tmp); } catch { } throw; }
                Thread.Sleep(25 * attempt);
            }
        }
    }

    public void Save()
    {
        try
        {
            WriteAtomic(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("settings not saved", e); }
    }

    /// <summary>False when something could not be removed, so the screen does not claim everything is gone.</summary>
    public static bool DeleteAll()
    {
        var all = true;
        void Failed(string path, Exception e) { all = false; Diagnostics.Swallowed("delete all: " + Path.GetFileName(path), e); }
        try
        {
            if (!Directory.Exists(Paths.DataFolder)) return true;
            // Preserve the local voice model folder (asr/) so resetting personal data does not break offline speech.
            foreach (var f in Directory.EnumerateFiles(Paths.DataFolder))
                try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failed(f, e); }
            foreach (var d in Directory.EnumerateDirectories(Paths.DataFolder))
                if (!string.Equals(Path.GetFileName(d), "asr", StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failed(d, e); }
        }
        catch (Exception e) { Failed(Paths.DataFolder, e); }
        return all;
    }
}
