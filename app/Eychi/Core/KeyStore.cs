using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
namespace Eychi.Services;

/// <summary>
/// The API key files in the data folder. On Windows they are encrypted with DPAPI for the current Windows account, so a copied file,
/// backup or other user cannot read the key. (A program already running as this user still can: DPAPI cannot prevent that.)
/// The setup scripts still write a key as plain text; it is encrypted the first time the app reads it.
/// </summary>
public static class KeyStore
{
    private const string Prefix = "dpapi:";

    /// <summary>Encrypt and decrypt for the current user. Null = not available (not Windows): keys stay plain. Replaceable in tests.</summary>
    internal static (Func<byte[], byte[]> Protect, Func<byte[], byte[]> Unprotect)? Cipher { get; set; } =
        OperatingSystem.IsWindows() ? (b => Dpapi(b, protect: true), b => Dpapi(b, protect: false)) : null;

    private static string _lastProblem = "";

    /// <summary>The key in this file, or null when there is none or it cannot be read.</summary>
    public static string? Read(string file)
    {
        var path = Path.Combine(Paths.DataFolder, file);
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            if (text.StartsWith(Prefix, StringComparison.Ordinal))
                return Cipher is { } c ? Valid(Encoding.UTF8.GetString(c.Unprotect(Convert.FromBase64String(text[Prefix.Length..])))) : null;
            if (Valid(text) is not { } plain) return null;
            if (Cipher != null)
                try { Write(file, plain); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem(file, "not encrypted yet: " + e.Message); }
            return plain;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or Win32Exception)
        {   // for example the data folder was copied from another PC or account: the person has to enter the key again
            Problem(file, "cannot be read, enter the key again: " + e.Message);
            return null;
        }
    }

    public static void Write(string file, string key)
    {
        string stored;
        try { stored = Cipher is { } c ? Prefix + Convert.ToBase64String(c.Protect(Encoding.UTF8.GetBytes(key))) : key; }
        catch (Win32Exception e) { throw new IOException("Kalitni shifrlab bo‘lmadi: " + e.Message, e); }
        AppSettings.WriteAtomic(Path.Combine(Paths.DataFolder, file), stored);
    }

    // "ECHO is off." from an empty script prompt is not a key
    private static string? Valid(string key) => key.Length > 0 && !key.Any(char.IsWhiteSpace) ? key : null;

    private static void Problem(string file, string what)
    {
        var line = file + " " + what;
        if (line == _lastProblem) return; // the key is read before every request: say it once
        _lastProblem = line;
        Diagnostics.Note("errors.log", line);
    }

    // ───────────── Windows DPAPI (crypt32.dll), no extra package needed ─────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    private const int UiForbidden = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Dpapi(byte[] data, bool protect)
    {
        var input = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        var output = default(Blob);
        try
        {
            Marshal.Copy(data, 0, input.Data, data.Length);
            bool ok = protect
                ? CryptProtectData(ref input, "Eychi", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }
}
