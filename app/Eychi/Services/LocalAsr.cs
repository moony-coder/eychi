using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// Speech to text that runs ON THIS COMPUTER: Telegram's TinyASR (Zipformer int4, ~39 MB) with its Uzbek model.
/// No internet, no account, no key, no fallback: audio never leaves the PC. Files live in <c>asr\</c> next to Eychi.exe:
///   tinyasr.dll, uz.tzf (en, uz-Latn, uz-Latin-Russian, uz-Cyrl), silero_vad.onnx.
/// Licence: TinyASR and its models are GPL-3.0-or-later (see docs/THIRD-PARTY.md).
/// </summary>
public static class LocalAsr
{
    public const int SampleRate = 16000;
    public static string Script { get; set; } = "uz-Latn";

    private static readonly object Gate = new();
    private static IntPtr _models;
    private static string? _problem;
    private static bool _tried;
    private static DateTime _retryAfter = DateTime.MinValue;
    private static string[] _langs = [];

    public static bool IsLoaded => _models != IntPtr.Zero;
    public static IReadOnlyList<string> Languages => _langs;
    public static long LastLoadMs { get; private set; }
    public static long LastTranscribeMs { get; private set; }

    public static string Folder => FindFolder();

    // EYCHI_ASR_DIR, then next to the exe, then %LOCALAPPDATA%\Eychi\asr (survives app updates).
    private static string FindFolder()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "asr");
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("EYCHI_ASR_DIR"),
            local,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Eychi", "asr"),
        };
        foreach (var dir in candidates)
            if (!string.IsNullOrWhiteSpace(dir) && new[] { "tinyasr.dll", "uz.tzf", "silero_vad.onnx" }.All(f => File.Exists(Path.Combine(dir, f))))
                return dir;
        return local;
    }

    private static string DllPath => Path.Combine(Folder, "tinyasr.dll");
    private static string ModelPath => Path.Combine(Folder, "uz.tzf");
    private static string VadPath => Path.Combine(Folder, "silero_vad.onnx");

    public static bool FilesPresent => File.Exists(DllPath) && File.Exists(ModelPath) && File.Exists(VadPath);
    public static string? Problem => _problem ?? (FilesPresent ? null : Strings.AsrMissing);
    // after a failed load it becomes available again once the retry pause is over
    public static bool Available => FilesPresent && (_problem == null || DateTime.UtcNow >= _retryAfter);

    private const CallingConvention Cc = CallingConvention.Cdecl;
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern IntPtr tinyasr_load_file(byte[] asr, byte[] vad, byte[] err, UIntPtr errLen);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern void tinyasr_free(IntPtr m);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern uint tinyasr_lang_count(IntPtr m);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern IntPtr tinyasr_lang(IntPtr m, uint i);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern void tinyasr_set_threads(IntPtr m, uint threads);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern IntPtr tinyasr_file_new(IntPtr m, byte[]? langs, uint beam);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern void tinyasr_file_push(IntPtr f, float[] pcm, UIntPtr n);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern void tinyasr_file_finish(IntPtr f);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern IntPtr tinyasr_file_next(IntPtr f);
    [DllImport("tinyasr", CallingConvention = Cc)] private static extern void tinyasr_file_free(IntPtr f);

    private static byte[] U8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    static LocalAsr()
    {
        NativeLibrary.SetDllImportResolver(typeof(LocalAsr).Assembly, (name, _, _) =>
        {
            if (name != "tinyasr") return IntPtr.Zero;
            return NativeLibrary.TryLoad(DllPath, out var h) ? h : IntPtr.Zero;
        });
    }

    /// <summary>Loads the model on a background thread at start-up so the first press of the microphone is instant.</summary>
    public static void Warmup() => Task.Run(() =>
    {
        try { lock (Gate) EnsureLoaded(); }
        catch (Exception ex) { Diagnostics.Note("asr.log", "warmup: " + ex.Message); }
    });

    /// <summary>Ensures the model is loaded immediately (used for diagnostics / status refresh).</summary>
    public static Task<bool> WarmupAsync() => Task.Run(() =>
    {
        try { lock (Gate) return EnsureLoaded(); }
        catch (Exception ex) { Diagnostics.Note("asr.log", "warmup: " + ex.Message); return false; }
    });

    private static bool EnsureLoaded()
    {
        if (_models != IntPtr.Zero) return true;
        if (_tried && _problem != null && DateTime.UtcNow < _retryAfter) return false;
        _tried = true;
        if (!FilesPresent) { _problem = null; return false; }
        try
        {
            var sw = Stopwatch.StartNew();
            var err = new byte[512];
            var m = tinyasr_load_file(U8(ModelPath), U8(VadPath), err, (UIntPtr)err.Length);
            if (m == IntPtr.Zero)
            {
                _problem = Strings.AsrLoadFail + " (" + Encoding.UTF8.GetString(err).TrimEnd('\0') + ")";
                _retryAfter = DateTime.UtcNow.AddSeconds(15);
                Diagnostics.Note("asr.log", _problem);
                return false;
            }
            tinyasr_set_threads(m, (uint)Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
            _models = m;
            _problem = null;
            LastLoadMs = sw.ElapsedMilliseconds;
            var langs = new List<string>();
            for (uint i = 0; i < tinyasr_lang_count(m); i++) langs.Add(Marshal.PtrToStringUTF8(tinyasr_lang(m, i)) ?? "");
            _langs = langs.ToArray();
            Diagnostics.Note("asr.log", $"loaded {ModelPath} in {LastLoadMs}ms langs=[{string.Join(", ", langs)}]");
            if (!langs.Contains(Script)) Script = langs.FirstOrDefault(l => l.StartsWith("uz", StringComparison.OrdinalIgnoreCase)) ?? "";
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            _problem = Strings.AsrLoadFail + " (" + ex.Message + ")";
            _retryAfter = DateTime.UtcNow.AddSeconds(15);
            Diagnostics.Note("asr.log", _problem);
            return false;
        }
    }

    public static string Transcribe(short[] pcm16)
    {
        if (pcm16.Length < SampleRate / 5) return "";
        if (!HasEnergy(pcm16)) return ""; // never feed pure digital silence into STT
        lock (Gate)
        {
            if (!EnsureLoaded()) throw new InvalidOperationException(Problem ?? Strings.AsrMissing);
            return DecodeLocked(pcm16);
        }
    }

    private static bool HasEnergy(short[] pcm16)
    {
        foreach (var v in pcm16)
            if (v > 60 || v < -60) return true;
        return false;
    }

    private static string DecodeLocked(short[] pcm16)
    {
        var sw = Stopwatch.StartNew();
        int pad = SampleRate / 3;
        var f32 = new float[pcm16.Length + 2 * pad];
        for (int i = 0; i < pcm16.Length; i++) f32[pad + i] = pcm16[i] / 32768f;

        AudioGain.Normalize(f32);

        var file = tinyasr_file_new(_models, string.IsNullOrEmpty(Script) ? null : U8(Script), 0);
        if (file == IntPtr.Zero) throw new InvalidOperationException(Strings.AsrLoadFail);
        try
        {
            tinyasr_file_push(file, f32, (UIntPtr)f32.Length);
            tinyasr_file_finish(file);
            var sb = new StringBuilder();
            for (int guard = 0; guard < 200; guard++)
            {
                var p = tinyasr_file_next(file);
                if (p == IntPtr.Zero) break;
                AppendPieces(Marshal.PtrToStringUTF8(p), sb);
            }
            LastTranscribeMs = sw.ElapsedMilliseconds;
            var result = UzText.Modern(Regex.Replace(sb.ToString(), @"\s+", " ").Trim());
            return result;
        }
        finally { tinyasr_file_free(file); }
    }

    public static string? TryTranscribePartial(short[] pcm16)
    {
        if (pcm16.Length < SampleRate / 3 || !HasEnergy(pcm16)) return null;
        if (!Monitor.TryEnter(Gate)) return null;
        try
        {
            if (!EnsureLoaded()) return null;
            return DecodeLocked(pcm16);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        { return null; }
        finally { Monitor.Exit(Gate); }
    }

    public static void ProbeIncremental(short[] pcm16)
    {
        if (Environment.GetEnvironmentVariable("EYCHI_ASR_PROBE") != "1" || pcm16.Length < SampleRate) return;
        var t = new Thread(() =>
        {
            try
            {
                lock (Gate)
                {
                    if (!EnsureLoaded()) return;
                    var file = tinyasr_file_new(_models, string.IsNullOrEmpty(Script) ? null : U8(Script), 0);
                    if (file == IntPtr.Zero) return;
                    try
                    {
                        var f32 = new float[pcm16.Length]; for (int i = 0; i < f32.Length; i++) f32[i] = pcm16[i] / 32768f; AudioGain.Normalize(f32);
                        int before = 0, step = SampleRate * 3 / 10;
                        var early = new StringBuilder();
                        for (int off = 0; off < f32.Length; off += step)
                        {
                            var chunk = f32.Skip(off).Take(step).ToArray();
                            tinyasr_file_push(file, chunk, (UIntPtr)chunk.Length);
                            for (int g = 0; g < 20; g++) { var p = tinyasr_file_next(file); if (p == IntPtr.Zero) break; AppendPieces(Marshal.PtrToStringUTF8(p), early); before++; }
                        }
                        tinyasr_file_finish(file);
                        var late = new StringBuilder(); int after = 0;
                        for (int g = 0; g < 200; g++) { var p = tinyasr_file_next(file); if (p == IntPtr.Zero) break; AppendPieces(Marshal.PtrToStringUTF8(p), late); after++; }
                        Diagnostics.Note("asr.log", $"probe: before={before} («{early}»), after={after} («{late}»).");
                    }
                    finally { tinyasr_file_free(file); }
                }
            }
            catch (Exception ex) { Diagnostics.Note("asr.log", "probe failed: " + ex.Message); }
        }) { IsBackground = true, Name = "asr-probe" };
        t.Start();
        t.Join(15_000);
    }

    public static string TranscribeWav(byte[] wav)
    {
        int data = 44;
        for (int i = 12; i + 8 < wav.Length;)
        {
            int size = BitConverter.ToInt32(wav, i + 4);
            if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a') { data = i + 8; break; }
            i += 8 + Math.Max(size, 0);
        }
        int n = Math.Max(0, (wav.Length - data) / 2);
        var pcm = new short[n];
        Buffer.BlockCopy(wav, data, pcm, 0, n * 2);
        return Transcribe(pcm);
    }

    private static void AppendPieces(string? json, StringBuilder sb)
    {
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var piece in doc.RootElement.EnumerateArray())
                if (piece.TryGetProperty("text", out var t) && t.GetString() is { Length: > 0 } s) { if (sb.Length > 0) sb.Append(' '); sb.Append(s.Trim()); }
        }
        catch (JsonException e) { Diagnostics.Swallowed("speech engine answer not understood", e); }
    }

    public static void Shutdown()
    {
        lock (Gate) { if (_models != IntPtr.Zero) { tinyasr_free(_models); _models = IntPtr.Zero; } }
    }
}
