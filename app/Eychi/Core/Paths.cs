namespace Eychi.Services;

/// <summary>Where things live, and which places Eychi may read or must never touch.</summary>
public static class Paths
{
    // EYCHI_HOME is only for tests; on a real PC it is empty and the real Windows folders are used.
    private static string? Home => Environment.GetEnvironmentVariable("EYCHI_HOME");

    public static string UserProfile => Home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Documents => Home is null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.Combine(Home, "Documents");
    public static string Desktop => Home is null ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.Combine(Home, "Desktop");
    public static string Downloads => Path.Combine(UserProfile, "Downloads");
    public static string Output => Path.Combine(Documents, "Eychi");
    public static string DataFolder => Home is null
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Eychi")
        : Path.Combine(Home, "AppData-Eychi");

    /// <summary>Folders that Eychi may read without asking (the user's own documents).</summary>
    public static IEnumerable<string> FriendlyFolders => new[] { Documents, Desktop, Downloads, Path.Combine(UserProfile, "Pictures") }
        .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);

    public static bool IsInside(string path, string root)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var r = Path.GetFullPath(root).TrimEnd('\\', '/');
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return p.Equals(r, cmp) || p.StartsWith(r + Path.DirectorySeparatorChar, cmp) || p.StartsWith(r + Path.AltDirectorySeparatorChar, cmp);
    }

    // judged by where the path really leads, so a link inside Documents cannot stand for a folder elsewhere
    public static bool InFriendlyFolder(string path)
    {
        if (RealPath(path) is not { } real) return false;
        return FriendlyFolders.Any(f => IsInside(real, RealPath(f) ?? f));
    }

    /// <summary>Removes the other spellings Windows accepts for one file: \\?\ and \\.\ prefixes, \\localhost\c$, and ":stream" suffixes.</summary>
    public static string StripWindowsTricks(string path)
    {
        var s = path.Replace('/', '\\');
        if (s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) s = @"\\" + s[8..];
        else if (s.StartsWith(@"\\?\") || s.StartsWith(@"\\.\")) s = s[4..];
        var share = System.Text.RegularExpressions.Regex.Match(s, @"^\\\\(localhost|127\.0\.0\.1|\.)\\([A-Za-z])\$(?=\\|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (share.Success) s = share.Groups[2].Value + ":" + s[share.Length..];
        int root = s.Length > 1 && s[1] == ':' ? 2 : 0;
        return s[..root] + string.Join('\\', s[root..].Split('\\').Select(p => p.Split(':')[0]));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetLongPathNameW(string shortPath, System.Text.StringBuilder longPath, uint size);

    /// <summary>The full path with short (8.3) names expanded and links followed. Null = it cannot be worked out.</summary>
    public static string? RealPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(OperatingSystem.IsWindows() ? StripWindowsTricks(path) : path);
            if (OperatingSystem.IsWindows() && full.Contains('~'))
            {
                var buffer = new System.Text.StringBuilder(32768);
                var n = GetLongPathNameW(full, buffer, (uint)buffer.Capacity);
                if (n > 0 && n < buffer.Capacity) full = buffer.ToString();
            }
            for (int pass = 0; pass < 8; pass++)
            {
                var root = Path.GetPathRoot(full) ?? "";
                var current = root;
                var followed = false;
                var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    current = Path.Combine(current, parts[i]);
                    FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                    if (info.LinkTarget == null || info.ResolveLinkTarget(true) is not { } target) continue;
                    full = Path.GetFullPath(Path.Combine(new[] { target.FullName }.Concat(parts.Skip(i + 1)).ToArray()));
                    followed = true;
                    break;
                }
                if (!followed) return full;
            }
            return null; // links that never end
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return null; }
    }

    private static readonly string[] SecretFolders = [".ssh", ".aws", ".azure", ".gnupg", ".kube", ".docker", "AppData", "ProgramData", "$Recycle.Bin", "System Volume Information"];
    private static readonly string[] SecretNames = ["id_rsa", "id_ed25519", ".env", "deepseek.key", "gemini.key", "groq.key", "azure.key", "Login Data", "Cookies", "Web Data", "NTUSER.DAT", "SAM", "SYSTEM", "SECURITY",
        ".git-credentials", ".npmrc", ".pypirc", ".netrc", "credentials.json", "wallet.dat", "key4.db", "logins.json", "cookies.sqlite"];
    private static readonly string[] SecretExt = [".kdbx", ".pfx", ".p12", ".pem", ".key", ".ppk", ".keychain", ".ovpn", ".jks", ".keystore"];

    /// <summary>Passwords, keys, browser data, system files: Eychi refuses to read these, whatever the AI asks.</summary>
    public static bool IsSecret(string path)
    {
        // checked as written and again as the place it really leads to
        var real = RealPath(path);
        return real == null || LooksSecret(Path.GetFullPath(path)) || LooksSecret(real);
    }

    private static bool LooksSecret(string full)
    {
        if (IsInside(full, DataFolder) && Home != null) return true; // without EYCHI_HOME it is under AppData, caught below
        var parts = full.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => SecretFolders.Contains(p, StringComparer.OrdinalIgnoreCase))) return true;
        foreach (var env in new[] { "SystemRoot", "ProgramFiles", "ProgramFiles(x86)" })
        {
            var dir = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(dir) && IsInside(full, dir)) return true;
        }
        var name = Path.GetFileName(full);
        return SecretNames.Contains(name, StringComparer.OrdinalIgnoreCase) || SecretExt.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Turns what the AI wrote into a real path. Accepts full paths, "Desktop\file.docx", "Downloads\x.pdf",
    /// "Documents\x", "Eychi\x", ~\x and a bare file name (looked up in Eychi's folder, then the other friendly folders).
    /// </summary>
    public static string Resolve(string input)
    {
        var s = input.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        s = Environment.ExpandEnvironmentVariables(s);
        if (s.StartsWith("~")) s = Path.Combine(UserProfile, s.TrimStart('~', Path.DirectorySeparatorChar));
        if (Path.IsPathRooted(s)) return Path.GetFullPath(s);

        var first = s.Split(Path.DirectorySeparatorChar, 2);
        string? root = first[0].ToLowerInvariant() switch
        {
            "desktop" or "ish stoli" => Desktop,
            "documents" or "hujjatlar" => Documents,
            "downloads" or "yuklamalar" => Downloads,
            "eychi" => Output,
            "pictures" or "rasmlar" => Path.Combine(UserProfile, "Pictures"),
            _ => null
        };
        if (root != null) return Path.GetFullPath(first.Length > 1 ? Path.Combine(root, first[1]) : root);

        foreach (var folder in new[] { Output }.Concat(FriendlyFolders))
        {
            var candidate = Path.GetFullPath(Path.Combine(folder, s));
            if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
        }
        return Path.GetFullPath(Path.Combine(Output, s));
    }

    /// <summary>A safe file name from any text (letters of any language, digits, space . _ -).</summary>
    public static string SafeName(string? text, string fallback = "Eychi")
    {
        var name = string.Concat((text ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.')).Trim(' ', '.');
        if (name.Length == 0) name = fallback;
        return name.Length > 70 ? name[..70].Trim() : name;
    }

    /// <summary>A new, never-existing path in the output folder, so Eychi can never overwrite anything.</summary>
    public static string NewFile(string folder, string title, string ext)
    {
        Directory.CreateDirectory(folder);
        var name = SafeName(title);
        var path = Path.Combine(folder, name + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}){ext}");
        return path;
    }
}
