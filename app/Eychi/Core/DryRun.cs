using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Dry run (after openSkydive's mode of the same name): the AI plans the steps, nothing on this computer changes.</summary>
public static class DryRun
{
    // not plain "sinov": to a teacher that is a test paper ("sinov ishi tuz")
    private static readonly Regex Prefix = new(@"^\s*(?:sinov rejimi(?:da)?|dry[ -]run)\b[\s:,.\-]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryStrip(string request, out string rest)
    {
        var m = Prefix.Match(request);
        rest = m.Success ? request[m.Length..].Trim() : request;
        if (m.Success && rest.Length > 0) return true;
        rest = request;
        return false;
    }

    /// <summary>Tools that only look. Everything else, including tools added later, is held back.</summary>
    public static bool MayRun(string tool) => tool is "read_file" or "list_folder" or "find_files" or "office_read" or "fetch_url"
        or "web_search" or "youtube_search" or "web_page_read" or "screen_snapshot" or "screen_text" or "read_screen"
        or "read_window_text" or "look_screen" or "list_windows" or "wait" or "wait_for" or "plan" or "plan_done"
        or "run_plan" or "batch" or "need_tools"; // run_plan and batch send every step back through this check

    public const string Note = "\n\n[DRY RUN: the user wants to see the steps only. Reading and looking work; every action is held back. " +
        "Call the actions you would take, in order, as if each had worked, then list them briefly. Never say anything was done.]";
}
