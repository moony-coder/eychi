using Eychi.Services;

/// <summary>Production phase 1: what gets written to disk.</summary>
static class Phase1Tests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }

    public static void Run()
    {
        // its own data folder: these tests delete and rotate logs
        var home = Environment.GetEnvironmentVariable("EYCHI_HOME");
        var own = Directory.CreateTempSubdirectory("eychi-phase1-").FullName;
        Environment.SetEnvironmentVariable("EYCHI_HOME", own);
        try
        {
            OnlySpeechForEychiIsWritten();
            LogsAreCapped();
            KeysAreStoredEncrypted();
            SilentFailuresAreRecorded();
        }
        finally
        {
            Environment.SetEnvironmentVariable("EYCHI_HOME", home);
            try { Directory.Delete(own, true); } catch (IOException) { }
        }
    }

    private static void OnlySpeechForEychiIsWritten()
    {
        bool Used(string text, bool session, bool busy = false)
        {
            var b = new VoiceBrain { IsBusy = () => busy, Session = session, EarlyAct = false };
            return b.OnFinal(b.BeginPhrase(), text);
        }
        Check(!Used("ertaga soat beshda kelaman", session: false), "log: talk without the name is not for Eychi");
        Check(!Used("Aka.", session: true), "log: noise in a conversation is not for Eychi");
        Check(!Used("bugun havo issiq", session: true, busy: true), "log: talk during a task is not for Eychi");
        Check(!Used("", session: true), "log: silence is not for Eychi");
        Check(Used("Eychi, Chrome'ni och", session: false), "log: a command with the name is");
        Check(Used("Eychi", session: false), "log: the name alone is");
        Check(Used("Chrome'ni och", session: true), "log: a command in a conversation is");
        Check(Used("Eychi, qizil qil", session: true, busy: true) && Used("yo‘q, qizil qil", session: true, busy: true), "log: what changes a task is");
        Check(Used("stop", session: true, busy: true), "log: a stop is");

        var line = VoiceBrain.LogLine("ertaga soat beshda kelaman", used: false, ms: 120);
        Check(!line.Contains("ertaga") && !line.Contains("kelaman") && line.Contains("4 words"), "log: overheard talk is counted, never written: " + line);
        Check(VoiceBrain.LogLine("Chrome'ni och", used: true, ms: 90) == "«Chrome'ni och» (90ms)", "log: a command is written as heard");
        Check(VoiceBrain.LogLine("ertaga", used: false, ms: 1, keepAll: true).Contains("ertaga"), "log: EYCHI_LOG_SPEECH keeps everything, for recogniser tests");

        Diagnostics.Note("voice.log", "«maxfiy gap» (10ms) [standby: no wake word]"); // a line left by an older version
        Diagnostics.Note("voice.log", "«Chrome'ni och» (10ms)");
        var report = Diagnostics.Report();
        Check(!report.Contains("maxfiy gap") && report.Contains("Chrome'ni och"), "report: overheard talk from an older version is left out");
    }

    private static void KeysAreStoredEncrypted()
    {
        const string key = "sk-test-0123456789abcdef";
        var path = Path.Combine(Paths.DataFolder, "deepseek.key");
        Directory.CreateDirectory(Paths.DataFolder);
        var real = KeyStore.Cipher;
        try
        {
            if (OperatingSystem.IsWindows())
            {   // the real DPAPI (runs in the Windows CI job)
                KeyStore.Write("deepseek.key", key);
                Check(!File.ReadAllText(path).Contains(key) && KeyStore.Read("deepseek.key") == key, "key: DPAPI round trip, not readable in the file");
            }
            else Console.WriteLine("SKIP key: real DPAPI round trip (Windows only)");

            // a stand-in cipher, so the file handling is tested on every OS
            Func<byte[], byte[]> flip = b => b.Select(x => (byte)(x ^ 0x5A)).ToArray();
            KeyStore.Cipher = (flip, flip);
            File.WriteAllText(path, key + "\r\n"); // what the setup scripts write
            Check(KeyStore.Read("deepseek.key") == key, "key: a plain key from the setup scripts is read");
            var stored = File.ReadAllText(path);
            Check(stored.StartsWith("dpapi:") && !stored.Contains(key), "key: and is encrypted from then on");
            Check(KeyStore.Read("deepseek.key") == key && DeepSeek.Key() == key, "key: the encrypted key is read back");

            File.WriteAllText(path, "dpapi:not base64 !!");
            Check(KeyStore.Read("deepseek.key") == null && DeepSeek.Key() == "test-key", "key: a damaged file is not a key (the environment variable is used)");
            File.WriteAllText(path, "ECHO is off.");
            Check(KeyStore.Read("deepseek.key") == null && File.ReadAllText(path) == "ECHO is off.", "key: script junk is neither used nor encrypted");

            KeyStore.Write("gemini.key", key);
            Check(!File.ReadAllText(Path.Combine(Paths.DataFolder, "gemini.key")).Contains(key) && GeminiVision.Key() == key, "key: the Gemini key is stored the same way");
        }
        finally
        {
            KeyStore.Cipher = real;
            File.Delete(path);
            File.Delete(Path.Combine(Paths.DataFolder, "gemini.key"));
        }
    }

    private static void SilentFailuresAreRecorded()
    {
        var errors = Path.Combine(Paths.DataFolder, "errors.log");
        Directory.CreateDirectory(Paths.DataFolder);
        Diagnostics.ClearNotes();

        Diagnostics.Swallowed("same problem", new IOException("disk\nfull sk-abcdefgh12345678abcd"));
        Diagnostics.Swallowed("same problem", new IOException("disk\nfull sk-abcdefgh12345678abcd"));
        var lines = File.ReadAllLines(errors);
        Check(lines.Length == 1 && lines[0].Contains("disk full") && !lines[0].Contains("abcdefgh12345678"), "errors: one line per problem, on one line, keys masked");

        foreach (var (file, load) in new (string, Action)[]
        {
            ("memory.json", () => MemoryStore.Load()),
            ("spend.json", () => CostMeter.Load()),
            ("settings.json", () => AppSettings.Load()),
        })
        {
            var path = Path.Combine(Paths.DataFolder, file);
            File.WriteAllText(path, "{ damaged");
            load();
            Check(File.Exists(path + ".bad") && File.ReadAllText(path + ".bad") == "{ damaged" && File.ReadAllText(errors).Contains(file), "errors: a damaged " + file + " is recorded and a copy kept");
            File.Delete(path); File.Delete(path + ".bad");
        }

        Diagnostics.ClearNotes();
        CostMeter.Load(); MemoryStore.Load(); AppSettings.Load();
        Check(!File.Exists(errors), "errors: a file that simply does not exist yet is not an error");

        File.WriteAllText(Path.Combine(Paths.DataFolder, "memory.json"), "[]");
        Check(AppSettings.DeleteAll(), "delete all: reports success when everything went");
    }

    private static void LogsAreCapped()
    {
        Directory.CreateDirectory(Paths.DataFolder);
        var path = Path.Combine(Paths.DataFolder, "asr.log");
        File.WriteAllText(path, new string('x', (int)Diagnostics.MaxLogBytes + 1));
        Diagnostics.Note("asr.log", "after-rotation");
        Check(File.Exists(path + ".old") && new FileInfo(path).Length < 200 && File.ReadAllText(path).Contains("after-rotation"), "log: a full log moves to .old and starts again");
        File.WriteAllText(path, new string('y', (int)Diagnostics.MaxLogBytes + 1));
        Diagnostics.Note("asr.log", "again");
        Check(File.ReadAllText(path + ".old")[0] == 'y', "log: only one old copy is kept");

        Diagnostics.Note("voice.log", "«salom» (1ms)"); Diagnostics.Note("mic.log", "m");
        ActivityLog.Clear();
        Check(new[] { "voice.log", "asr.log", "asr.log.old", "mic.log" }.All(n => !File.Exists(Path.Combine(Paths.DataFolder, n))), "log: clearing the journal removes the speech logs too");
    }
}
