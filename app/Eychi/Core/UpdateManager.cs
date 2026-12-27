using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

public sealed record UpdateManifest(string Version, string Url, string Sha256, string Notes = "");

/// <summary>
/// Safe update verification, atomic swap with rollback, and opt-in crash-report sanitization (Part 25).
/// Never accepts plain HTTP URLs or missing/mismatched SHA-256 hashes.
/// </summary>
public static class UpdateManager
{
    private static readonly Regex Hex64 = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);

    public static UpdateManifest ParseManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = root.Str("version", true, 40).Trim().TrimStart('v', 'V');
        if (!System.Version.TryParse(version, out _))
            throw new ToolException($"Invalid update version: '{version}'.");
        var url = root.Str("url", true, 2000).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw new ToolException("Update URL must use https://.");
        var sha = root.Str("sha256", true, 80).Trim().ToLowerInvariant();
        if (!Hex64.IsMatch(sha))
            throw new ToolException("Update manifest must contain a valid 64-character SHA-256 hash.");
        var notes = root.Str("notes", false, 2000);
        return new UpdateManifest(version, url, sha, notes);
    }

    public static bool IsNewer(string currentVersion, string candidateVersion)
    {
        var cur = NormalizeVersion(currentVersion);
        var next = NormalizeVersion(candidateVersion);
        return cur != null && next != null && next > cur;
    }

    private static Version? NormalizeVersion(string s)
    {
        var clean = (s ?? "").Trim().TrimStart('v', 'V').Split('-')[0];
        return Version.TryParse(clean, out var v) ? v : null;
    }

    public static bool VerifySha256(string filePath, string? expectedHex)
    {
        var hex = (expectedHex ?? "").Trim();
        if (!File.Exists(filePath) || !Hex64.IsMatch(hex)) return false;
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actual = SHA256.HashData(fs);
        var expected = Convert.FromHexString(hex);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>Atomically swaps <paramref name="currentDir"/> with <paramref name="stagedDir"/>, keeping <paramref name="backupDir"/> for rollback.</summary>
    public static void ApplyWithRollback(string currentDir, string stagedDir, string backupDir)
    {
        if (!Directory.Exists(stagedDir) || !Directory.EnumerateFileSystemEntries(stagedDir).Any())
            throw new ToolException("Staged update folder is missing or empty.");
        if (!Directory.Exists(currentDir))
            throw new ToolException("Current installation folder does not exist.");

        if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true);
        Directory.Move(currentDir, backupDir);
        try
        {
            Directory.Move(stagedDir, currentDir);
        }
        catch
        {
            // Restore original immediately so the user never ends up with no app installed.
            if (!Directory.Exists(currentDir) && Directory.Exists(backupDir))
                Directory.Move(backupDir, currentDir);
            throw;
        }
    }

    /// <summary>Restores <paramref name="backupDir"/> back to <paramref name="currentDir"/> if the updated build fails health check.</summary>
    public static bool Rollback(string currentDir, string backupDir)
    {
        if (!Directory.Exists(backupDir)) return false;
        var failedDir = currentDir + ".failed-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        if (Directory.Exists(currentDir)) Directory.Move(currentDir, failedDir);
        try
        {
            Directory.Move(backupDir, currentDir);
            if (Directory.Exists(failedDir)) try { Directory.Delete(failedDir, true); } catch { }
            return true;
        }
        catch
        {
            if (!Directory.Exists(currentDir) && Directory.Exists(failedDir))
                Directory.Move(failedDir, currentDir);
            return false;
        }
    }

    /// <summary>Scrubs API keys, Bearer tokens, card numbers, user profile paths, and username before an opt-in crash report leaves the PC.</summary>
    public static string SanitizeCrashReport(string raw, string? userProfile = null, string? userName = null)
    {
        var s = Redact.Scrub(raw ?? "");
        s = ScreenText.Mask(s);
        if (!string.IsNullOrEmpty(userProfile))
            s = s.Replace(userProfile, "%USER%", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(userName) && userName.Length >= 3)
            s = Regex.Replace(s, @"(?<=[\\/])" + Regex.Escape(userName) + @"(?=[\\/]|$)", "<user>", RegexOptions.IgnoreCase);
        return s;
    }
}
