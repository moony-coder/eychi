namespace Eychi.Services;

/// <summary>
/// What Eychi knows about each tool, in one place: which skill it belongs to and how it must be treated.
/// ToolRunner (confirmation after outside text), ParallelTools (what may run together) and TaskBoard (step names) all read this,
/// so a new tool is classified once. A test fails when a registered tool is missing here.
/// The tool's inputs are its JSON schema (ToolDef); errors are always "ERROR: …" or "DENIED: …" and cancellation is the task's token (ToolRunner).
/// </summary>
/// <param name="Outside">Its result carries text written by others (files, pages, screens).</param>
/// <param name="Guarded">Runs code, changes files or persists: needs a yes once outside text has been read.</param>
/// <param name="Parallel">Pure read, safe to run beside other such reads.</param>
public sealed record ToolInfo(string Skill, bool Outside = false, bool Guarded = false, bool Parallel = false);

public static class SkillCatalog
{
    private static readonly Dictionary<string, ToolInfo> Map = Build();

    private static Dictionary<string, ToolInfo> Build()
    {
        var d = new Dictionary<string, ToolInfo>(StringComparer.Ordinal);
        void Add(ToolInfo info, params string[] names) { foreach (var n in names) d.Add(n, info); }

        Add(new("Files", Outside: true, Parallel: true), "read_file");
        Add(new("Files", Parallel: true), "list_folder", "find_files");
        Add(new("Files", Guarded: true), "file_operation");
        Add(new("Files"), "open_item", "list_drives"); // open_item asks by itself, see ToolRunner.CanCarryOut
        Add(new("Files", Outside: true), "wait_for_file");
        Add(new("Office"), "create_spreadsheet", "create_document", "create_presentation", "create_certificates", "create_text_file");
        Add(new("Office", Outside: true), "office_read");
        Add(new("Office", Guarded: true), "office_write", "office_do");
        Add(new("Teaching"), "lesson_pack", "gradebook", "progress_report", "make_exam");
        Add(new("Teaching", Outside: true), "check_tests", "journal_preview"); // names and answers come from files
        Add(new("Web", Outside: true, Parallel: true), "fetch_url", "web_search", "youtube_search");
        Add(new("Browser", Outside: true), "web_page_open", "web_page_read", "web_page_tabs", "web_page_site_tools", "web_page_click",
            "web_page_type", "web_page_key", "web_page_text", "web_page_guide");
        Add(new("Browser", Outside: true, Guarded: true), "web_page_upload"); // sends a local file to a website
        Add(new("Browser"), "web_page_wait", "web_site_profile");
        Add(new("Screen", Outside: true), "look_screen", "screen_snapshot", "screen_text", "read_screen", "read_window_text");
        Add(new("Desktop", Guarded: true), "app_skill"); // saves or replays actions
        // these answer with control names, window titles or copied text written by others
        Add(new("Desktop", Outside: true), "act", "click_control", "list_windows", "paste_text", "wait_for", "wait_for_window");
        Add(new("Desktop"), "app_discover", "app_inventory", "close_app", "close_tab", "guide_control", "highlight_control",
            "launch_app", "screenshot", "mouse_click", "mouse_drag", "mouse_move", "mouse_scroll", "press_keys", "repeat_keys",
            "set_volume", "set_brightness", "system_control",
            "switch_window", "type_text", "wait");
        Add(new("Desktop", Outside: true), "clipboard_get");
        Add(new("Desktop", Guarded: true), "clipboard_set");
        Add(new("Shell", Guarded: true), "run_powershell");
        Add(new("Memory", Guarded: true), "remember", "forget");
        Add(new("Planning"), "job", "plan", "plan_done", "run_plan", "batch", "need_tools");
        return d;
    }

    // a tool nobody classified gets the careful treatment
    private static readonly ToolInfo Unknown = new("Other", Outside: true, Guarded: true);
    public static ToolInfo Of(string name) => Map.GetValueOrDefault(name, Unknown);
    public static bool Knows(string name) => Map.ContainsKey(name);
}
