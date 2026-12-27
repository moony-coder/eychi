// Ported from openSkydive/bridge/openskydive_bridge/runs_commands_windows.py and runs_commands_fixed.py at fdd52e9a4b2fffcce89407aaf7065aeb835677df. Modified for Eychi.
// Apache-2.0, see third_party/openSkydive-LICENSE.
namespace Eychi.Services;

/// <summary>Which windows run what is typed into them as a command. Typing there always asks, in every autonomy level:
/// otherwise a terminal is a way around the run_powershell approval.</summary>
public static class TerminalGuard
{
    private static readonly HashSet<string> Classes = new(StringComparer.OrdinalIgnoreCase)
        { "ConsoleWindowClass", "PseudoConsoleWindow", "CASCADIA_HOSTING_WINDOW_CLASS", "mintty", "PuTTY", "VirtualConsoleClass" };
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
        { "cmd", "powershell", "pwsh", "powershell_ise", "wt", "WindowsTerminal", "conhost", "OpenConsole", "wsl", "bash",
          "ubuntu", "debian", "kali-linux", "git-bash", "mintty", "putty", "ConEmu", "ConEmu64", "alacritty", "wezterm-gui",
          "tabby", "hyper", "MobaXterm", "python", "pythonw", "py", "node", "ssh", "nu", "kitty", "warp", "ghostty", "wezterm", "cmder", "git-cmd" };

    public static bool RunsCommands(string windowClass, string process) =>
        Classes.Contains(windowClass) || Programs.Contains(process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process)
        // the Run box is one of Explorer's dialogs; its other dialogs share the class and are asked about too
        || windowClass == "#32770" && process.Equals("explorer", StringComparison.OrdinalIgnoreCase);

    private static string[] Keys(string combo) => combo.ToLowerInvariant().Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A key press that runs or pastes, in any order: Enter, ctrl+m, ctrl+j, ctrl+v, shift+insert.</summary>
    public static bool RunsOrPastes(string combo)
    {
        var p = Keys(combo);
        return p.Any(x => x is "enter" or "return") || Pastes(combo) || Ctrl(p) && p.Any(x => x is "m" or "j");
    }

    /// <summary>Puts in text that Eychi has not seen (the clipboard).</summary>
    public static bool Pastes(string combo)
    {
        var p = Keys(combo);
        return Ctrl(p) && p.Contains("v") || p.Contains("shift") && p.Any(x => x is "insert" or "ins");
    }

    private static bool Ctrl(string[] p) => p.Any(x => x is "ctrl" or "control");

    public static bool IsPlainEnter(string combo) => combo.Trim().ToLowerInvariant() is "enter" or "return";
}
