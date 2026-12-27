using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// The "can do anything" tool: run a PowerShell script on this computer.
/// The user always sees the exact script and must approve it. Some clearly destructive scripts are refused outright.
/// </summary>
public static class ShellTools
{
    private static readonly Regex Blocked = new(
        @"Format-Volume|\bdiskpart\b|\bbcdedit\b|vssadmin\s+delete|cipher\s+/w|Clear-Disk|Remove-Partition|Initialize-Disk|" +
        @"(Invoke-WebRequest|iwr|curl|wget|Invoke-RestMethod|irm)\b[^\n]*\|\s*(iex|Invoke-Expression)|FromBase64String[^\n]*(iex|Invoke-Expression)|-EncodedCommand|" +
        @"Set-MpPreference|Add-MpPreference|Disable-WindowsDefender|\bnetsh(\.exe)?\s+advfirewall|\bformat(\.com)?\s+[A-Z]:|" +
        // deleting a whole drive, with or without quotes and switches
        @"\b(Remove-Item|ri|rm|rd|rmdir|del|erase)\b[^\n;|]*[\s""'](([A-Z]:\\?)|(\$env:SystemDrive\\?))\*?(\.\*)?[""']?\s*($|;|\||-|/)|" +
        // a second PowerShell with an encoded command
        @"\b(powershell|pwsh)(\.exe)?\b[^\n]*\s-e[a-z]*\s+[A-Za-z0-9+/=]{16,}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex Downloads = new(@"\b(Invoke-WebRequest|iwr|curl|wget|Invoke-RestMethod|irm|DownloadString|DownloadData|Net\.WebClient)\b", RegexOptions.IgnoreCase);
    private static readonly Regex RunsText = new(@"\b(iex|Invoke-Expression)\b|\[scriptblock\]::Create", RegexOptions.IgnoreCase);

    /// <summary>Sends data away or touches password and key files: asks in every mode, "full" included.</summary>
    private static readonly Regex Sends = new(
        @"Send-MailMessage|SmtpClient|-Method\s+['""]?(Post|Put|Patch|Delete)|-Body\b|-InFile\b|-Form\b|Upload(File|String|Data|Values)|PostAsync|PutAsync|" +
        @"\bcurl(\.exe)?\b[^\n]*\s(-d|-F|-T|--data\S*|--upload-file|--form)\b|" +
        @"\.ssh\b|\.aws\b|\.gnupg\b|id_rsa|id_ed25519|deepseek\.key|gemini\.key|DEEPSEEK_API_KEY|\.env\b|\.kdbx\b|Login Data|\.git-credentials",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ReadCommand = new(
        @"^(Get-(?!Credential\b)[A-Za-z]+|Select-Object|Sort-Object|Where-Object|Measure-Object|Group-Object|Format-(Table|List|Wide)|Out-String|Test-Path|Resolve-Path|" +
        @"select|sort|where|measure|group|ft|fl|gci|gc|dir|ls|cat|type|echo|Write-Output|hostname|whoami|systeminfo|tasklist)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A backtick is PowerShell's escape character and can split any word, so the checks look at the text without it.</summary>
    private static string Plain(string script) => script.Replace("`\r\n", " ").Replace("`\n", " ").Replace("`", "");

    public static bool IsBlocked(string script)
    {
        var s = Plain(script);
        return Blocked.IsMatch(s) || Downloads.IsMatch(s) && RunsText.IsMatch(s);
    }

    /// <summary>Only plain reading commands joined by pipes or new lines: no variables, blocks, redirects or .NET calls.</summary>
    public static bool IsReadOnly(string script) =>
        script.IndexOfAny(['>', '<', '&', '$', '(', ')', '{', '}', '[', ']', '@', '`']) < 0
        && script.Split(new[] { ';', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is { Length: > 0 } parts
        && parts.All(p => ReadCommand.IsMatch(p.Split([' ', '\t'], 2)[0]));

    /// <summary>Anything not clearly read-only is "danger" (asks in auto mode); sending data or touching secrets asks always.</summary>
    public static (bool Danger, bool Always) Classify(string script)
    {
        var s = Plain(script);
        bool always = Sends.IsMatch(s);
        return (always || Risky.IsMatch(s) || !IsReadOnly(script), always);
    }

    private static readonly Regex Risky = new(
        @"\b(Remove-Item|ri|rm|del|erase|rd|rmdir|Move-Item|Rename-Item|Set-Content|Out-File|Clear-Content|Set-ItemProperty|New-ItemProperty|Remove-ItemProperty|reg|regedit|Stop-Process|taskkill|Stop-Service|Start-Service|Restart-Computer|Stop-Computer|shutdown|Invoke-Expression|iex|Invoke-WebRequest|iwr|curl|wget|Start-BitsTransfer|Install-Module|Install-Package|winget|choco|msiexec|schtasks|Register-ScheduledTask|New-Service|net|Send-MailMessage|Disable-|Enable-|Uninstall-|Set-ExecutionPolicy|takeown|icacls|attrib)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("run_powershell",
            "Run a PowerShell script on the user's Windows computer for anything the other tools cannot do: rename many files, sort a folder, system info, change settings, " +
            "automate Word/Excel through COM, install a program with winget, etc. The user SEES the script and must approve it, so write a short plain 'purpose' in Uzbek and keep the script clear and minimal. " +
            "Prefer the dedicated tools when one fits. Never use it to hide what you do. Output is returned to you (max 12000 characters).",
            Arg.Schema("""{"type":"object","properties":{"purpose":{"type":"string","description":"One plain Uzbek sentence: what this does and why"},"script":{"type":"string"},"timeout_seconds":{"type":"integer","description":"default 60, max 180"}},"required":["purpose","script"]}"""),
            a =>
            {
                var p = a.Str("purpose", false, 200).Trim();
                if (p.Length == 0) p = Arg.Cut(a.Str("script", false, 200).Replace('\r', ' ').Replace('\n', ' ').Trim(), 60);
                return "Buyruq: " + (p.Length > 0 ? Arg.Cut(p, 70) : "Kompyuterda buyruq bajarish");
            },
            async (a, ctx) =>
            {
                var script = a.Str("script", false, 20000);
                if (string.IsNullOrWhiteSpace(script)) script = a.Str("command", false, 20000);
                if (string.IsNullOrWhiteSpace(script)) script = a.Str("cmd", false, 20000);
                if (string.IsNullOrWhiteSpace(script)) script = a.Str("code", false, 20000);
                if (string.IsNullOrWhiteSpace(script)) script = a.Str("script", true, 20000); // throws standard missing-arg message
                var purpose = a.Str("purpose", false, 400);
                if (string.IsNullOrWhiteSpace(purpose)) purpose = "Kompyuterda buyruq bajarish"; // the script itself is shown for approval
                if (IsBlocked(script)) throw new ToolException("BLOCKED: this script contains something Eychi never runs (disk formatting, security changes, hidden or downloaded code). Do not retry. Use a safer approach or tell the user it is not possible.");
                if (!OperatingSystem.IsWindows()) throw new ToolException("PowerShell is only available on Windows.");
                // mail or data sent from a script cannot be taken back
                var (danger, always) = Classify(script);
                await ctx.Ask(new ApprovalRequest("Eychi buyruq bajarmoqchi", purpose, script, danger, always));
                ctx.Log?.Write("powershell", purpose);
                return await Run(script, a.Int("timeout_seconds", 60, 5, 180), ctx);
            }));
    }

    private static async Task<string> Run(string script, int timeout, ToolContext ctx)
    {
        Directory.CreateDirectory(ctx.OutputFolder);
        var full = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[System.Text.Encoding]::UTF8; $OutputEncoding=[System.Text.Encoding]::UTF8; " + script;
        var psi = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(full)) },
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = ctx.OutputFolder
        };
        using var p = new Process { StartInfo = psi };
        var outp = new StringBuilder(); var err = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null && outp.Length < 40000) outp.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null && err.Length < 20000) err.AppendLine(e.Data); };
        try { p.Start(); }
        catch (System.ComponentModel.Win32Exception e) { throw new ToolException("Could not start PowerShell: " + e.Message); }
        p.StandardInput.Close();
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ctx.Ct);
        timer.CancelAfter(TimeSpan.FromSeconds(timeout));
        try { await p.WaitForExitAsync(timer.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (Exception e) { Diagnostics.Swallowed("PowerShell not stopped", e); }
            if (ctx.Ct.IsCancellationRequested) throw;
            // "ERROR:" first, so plans, batches and the loop do not count this as success; the partial output stays marked as untrusted.
            return $"ERROR: TIMEOUT after {timeout} s; the script was stopped.\n" + FileTools.Untrusted("PowerShell output", Arg.Cut(outp.ToString(), 4000));
        }
        p.WaitForExit(); // flush async output
        var failed = p.ExitCode == 0 ? "" : $"ERROR: the script ended with exit code {p.ExitCode}.\n";
        return failed + FileTools.Untrusted("PowerShell output",
            $"exit code {p.ExitCode}\n--- output ---\n{Arg.Cut(outp.ToString().Trim(), 12000)}" + (err.Length > 0 ? $"\n--- errors ---\n{Arg.Cut(err.ToString().Trim(), 3000)}" : ""));
    }
}
