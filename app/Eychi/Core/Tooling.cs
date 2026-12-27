using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>What Eychi shows the user before doing something that needs permission.</summary>
/// <param name="Always">Sends, pays, shares or deletes something outside this PC: asked in every mode, even "full".</param>
public sealed record ApprovalRequest(string Title, string Detail, string? Code = null, bool Danger = false, bool Always = false);

/// <summary>The user interface implements this. Every risky tool goes through it; the AI cannot skip it.</summary>
public interface IUserGate
{
    Task<bool> ApproveAsync(ApprovalRequest request, CancellationToken ct);
}

/// <summary>A problem the AI can read and react to (it becomes the tool result).</summary>
public class ToolException(string message) : Exception(message);

/// <summary>The user said no. The AI is told not to try the same thing again.</summary>
public sealed class DeniedException() : ToolException("DENIED: the user refused this action. Do not retry it or try to get around it. Tell the user what you could not do.");

/// <summary>How much Eychi may do without asking. Set in Settings; read by every approval.</summary>
public static class Autonomy
{
    public const string Careful = "careful", Auto = "auto", Full = "full";
    public static string Level { get; set; } = Auto;
    public static string Normalize(string? s) => s is Careful or Full ? s : Auto;
    /// <summary>careful: ask for everything. auto: ask only for dangerous things. full: ask only before <see cref="ApprovalRequest.Always"/> actions.</summary>
    public static bool Skips(ApprovalRequest r) => !r.Always && (Level == Full || (Level == Auto && !r.Danger));
}

/// <summary>Tools are sent to the AI in groups: fewer tools per request means fewer tokens, lower cost and fewer wrong picks.</summary>
public static class ToolGroups
{
    public static readonly string[] Optional = ["office", "web", "webpage", "screen", "pixel", "shell", "teach"];

    public static string? Of(string name) => name switch
    {
        "read_file" or "list_folder" or "find_files" or "file_operation" or "open_item" => "files",
        "remember" or "forget" => "memory",
        "create_spreadsheet" or "create_document" or "create_presentation" or "create_certificates" or "create_text_file" or "office_read" or "office_write" or "office_do" => "office",
        "lesson_pack" or "gradebook" or "progress_report" or "check_tests" or "make_exam" or "journal_preview" => "teach",
        "app_discover" or "app_inventory" => "screen",
        "fetch_url" or "web_search" or "youtube_search" => "web",
        "run_powershell" => "shell",
        // pixel = rarely needed fallbacks (screenshots + raw mouse, older control tools, teach mode); screen = the everyday set built on screen_snapshot/act.
        "look_screen" or "mouse_click" or "mouse_move" or "mouse_scroll" or "mouse_drag" or "read_screen" or "click_control" or "highlight_control" or "guide_control" => "pixel",
        "list_windows" or "switch_window" or "wait_for_window" or "close_app" or "close_tab" or "type_text" or "press_keys" or "repeat_keys" or "clipboard_set" or "clipboard_get" or "read_window_text" or "screen_snapshot" or "screen_text" or "scroll_view" or "act" or "paste_text" or "wait_for" or "launch_app" or "wait" or "batch" or "app_skill" or "set_volume" or "set_brightness" or "system_control" or "screenshot" => "screen",
        "web_site_profile" => "web",
        _ when name.StartsWith("web_page_", StringComparison.Ordinal) => "webpage", // a separate, logged-out browser: not offered for ordinary web words
        _ => null // unknown tools are always sent
    };

    private static readonly string[] OfficeWords = ["excel", "word", "docx", "xlsx", "pptx", "powerpoint", "taqdimot", "prezent", "slayd", "slide", "jadval", "hujjat", "document", "spreadsheet", "presentation", "dars", "reja", "sertifikat", "certificate", "yarat", "tuz", "yasa", "tayyorla", "create", "fayl", "file", "baho", "ro‘yxat", "royxat", "xat ", "insho", "hisobot", "table", "report", "test"];
    private static readonly string[] TeachWords = ["tekshir", "jurnal", "maktab", "variant", "dars", "lesson", "worksheet", "mashq", "baho", "grade", "progress", "o‘sish", "o‘quvchi", "student"];
    private static readonly string[] WebWords = ["internet", "qidir", "izla", "search", "google", "sayt", "site", "http", "www", "yangilik", "news", "wikipedia", "maqola", "manba", "youtube", "haqida", "nima ", "kim "];
    private static readonly string[] ScreenWords = [ "screenshot", "skrinshot", "write", "yoz", "press", "bos", "this page", "here", "message", "xabar", "scroll", "ovoz", "volume", "yorug", "qorong", "brightness", "batareya", "battery", "zaryad", "dark mode", "light mode", "night light", "tungi", "wifi", "wi-fi", "bluetooth", "qulfla", "lock", "uyqu", "sleep", "kattalashtir", "kichraytir", "maximize", "minimize", "och", "open", "click", "chiq", "yop", "close", "telegram", "chrome", "brauzer", "browser", "oyna", "window", "ekran", "screen", "youtube", "video", "ilova", "dastur", "app", "type", "kiri", "pdf", "ijro", "play", "qo‘y", "qoy", "yoq", "o‘ch", "layk", "like"];
    private static readonly string[] PixelWords = ["screenshot", "skrinshot", "sichqoncha", "mouse", "ekranni ko", "look_screen", "zoom", "drag", "sudra"];
    private static readonly string[] ShellWords = ["powershell", "buyruq", "command", "install", "o‘rnat", "ornat", "tizim", "system", "wifi", "tartibga", "sort", "organi", "tozala", "papka"];

    /// <summary>Which optional groups a request probably needs. No clue = none: the AI gets the core tools and asks for more with need_tools (sending everything costs tokens at every step).</summary>
    public static HashSet<string> Pick(string request)
    {
        var t = request.ToLowerInvariant().Replace('’', '‘').Replace('ʻ', '‘');
        var g = new HashSet<string>();
        if (OfficeWords.Any(t.Contains)) g.Add("office");
        if (WebWords.Any(t.Contains)) g.Add("web");
        if (ScreenWords.Any(t.Contains)) g.Add("screen");
        if (PixelWords.Any(t.Contains)) g.Add("pixel");
        if (ShellWords.Any(t.Contains)) g.Add("shell");
        if (new[] { "alohida brauzer", "eychi brauzer", "separate browser", "fill the form", "fill in the form", "formani to‘ldir" }.Any(t.Contains)) g.Add("webpage");
        if (TeachWords.Any(t.Contains)) g.Add("teach");
        // "how do I / teach me": offer the tools that frame the button and wait for the teacher's own click
        var plain = LessonSession.Key(request);
        if (new[] { "orgat", "qayerga bos", "qayerni bos", "qanday qil", "qanday och", "teach me", "show me how", "qayerda", "qayerdan" }.Any(plain.Contains)) { g.Add("screen"); g.Add("pixel"); }
        return g;
    }

    public static JsonObject NeedToolsSchema() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = "need_tools",
            ["description"] = "You only have some of the tools at first. Call this to add more, BEFORE you say you cannot do something. Groups: office (create Excel, Word, PowerPoint, certificates, text files; read or edit the Excel/Word file the user has open), web (search, read web pages), webpage (a SEPARATE logged-out browser for filling web forms; never for what the user wants to see or has open), screen (apps and windows: snapshot, click, type, keys, clipboard, launch), pixel (screenshots and raw mouse - only when screen_snapshot finds no controls, plus teach/highlight mode), shell (PowerShell), teach (lesson packs, gradebooks, progress reports, checking tests, exam variants, eMaktab grades).",
            ["parameters"] = Arg.Schema("""{"type":"object","properties":{"groups":{"type":"array","items":{"type":"string","enum":["office","web","webpage","screen","pixel","shell","teach"]}}},"required":["groups"]}""")
        }
    };
}

/// <summary>A file this task made, with what re-opening it showed.</summary>
public sealed record CreatedFile(string Path, string Summary);

public sealed class ToolContext
{
    public int LooksInRow, SameErrors;
    public string LastError = "";
    /// <summary>What this task changed on disk (for the undo button).</summary>
    public Journal Journal { get; } = new();
    /// <summary>The steps that really ran (see ToolRunner), for the user to inspect.</summary>
    public TaskBoard Board { get; } = new();
    /// <summary>The AI's own checklist for this task (see PlanTools). The engine does not accept "done" while a step is open.</summary>
    public List<PlanStep> Plan { get; } = new();
    /// <summary>Machine-checked success conditions declared with plan (see DoneCheck.CheckGoal).</summary>
    public List<TaskGoal> Goals { get; } = new();
    public required IUserGate Gate { get; init; }
    /// <summary>Every pointer action that ran in this task, with the screen region its coordinates refer to (see <see cref="LoopGuard"/>).</summary>
    public List<(string Tool, string Args, (int, int, int, int) View)> Pointers { get; } = new();
    /// <summary>Every tool run of this task, for <see cref="Replay"/>.</summary>
    public List<(string Tool, string Args, string Result)> Trace { get; } = new();
    /// <summary>Set by a tool whose arguments hold temporary refs: the same call written by name.</summary>
    /// <summary>Set once journal grades are being entered: Save buttons are refused.</summary>
    public bool NoSave { get; set; }
    public string? StableArgs { get; set; }
    public required string OutputFolder { get; init; }
    /// <summary>Set for a dry run: actions are listed in <see cref="Held"/> and not carried out.</summary>
    public bool Dry { get; init; }
    public List<string> Held { get; } = new();
    /// <summary>Waits while the person uses the mouse or keyboard. Never waits unless the app gives it a real idle reading.</summary>
    public HandsOff Hands { get; init; } = new();
    /// <summary>The terminal window whose command was just allowed: the Enter that follows is not asked again.</summary>
    public IntPtr TerminalEnterOk { get; set; }
    /// <summary>Set by the Telegram skill only (never from a tool argument): the next plain Enter picks a search result. See ActionChecks.IsChatSearchWindow.</summary>
    public bool SearchEnter { get; set; }
    public required CancellationToken Ct { get; init; }
    public ActivityLog? Log { get; init; }
    /// <summary>The newest file Eychi made. The "Open file" button uses it.</summary>
    public string? LastOutput { get; set; }
    /// <summary>Long jobs (see JobStore): items closed in this task, and files already handed out by wait_for_file.</summary>
    public int ItemsClosed { get; set; }
    public bool UsedJob { get; set; }
    public HashSet<string> FilesGiven { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every file this task made and verified by re-opening it. The engine re-opens them once more before it accepts "done".</summary>
    public List<CreatedFile> Created { get; } = new();
    /// <summary>The user's request (so a finished file can be checked against "10 questions", "8 slides").</summary>
    public string Request { get; set; } = "";
    /// <summary>Kinds whose count did not match the request once already: the second time the AI's own number is accepted (the user's number may mean something else).</summary>
    public HashSet<string> CountRetried { get; } = new();
    /// <summary>Permissions the user granted for this one task only, such as "ui".</summary>
    public HashSet<string> Grants { get; } = new();
    /// <summary>Set by the Windows layer when a control was pointed at.</summary>
    public bool Pointed { get; set; }
    /// <summary>A screenshot (as a data: URL) a tool wants the AI to see. The agent loop attaches it to the conversation after the tool results.</summary>
    public string? PendingImage { get; set; }
    /// <summary>The signature that goes with <see cref="PendingImage"/>.</summary>
    public ScreenFrame? PendingFrame { get; private set; }
    /// <summary>Set by the engine: the screenshot the AI still has in the conversation (null = none).</summary>
    public ScreenFrame? ShownFrame { get; set; }
    /// <summary>Active OCR numbered screenshot boxes for this task (Part 9); cleared after clicking.</summary>
    public ScreenMarkSet? Marks { get; set; }

    /// <summary>Attaches a screenshot unless the AI already has this exact picture. False = not attached.</summary>
    public bool OfferScreenshot(string dataUrl, ScreenFrame frame)
    {
        // a picture already waiting to be sent is always replaced by the newer one
        if (PendingImage == null && frame.SameAs(ShownFrame)) return false;
        PendingImage = dataUrl; PendingFrame = frame;
        return true;
    }
    /// <summary>How many tools have run in this task (an empty final answer after real work is not an error).</summary>
    public int Actions { get; set; }
    /// <summary>Lets a tool end the whole task at once (for example when the user presses Esc while Eychi controls the mouse).</summary>
    public Action? Stop { get; init; }
    /// <summary>True when the user has added new words that the AI has not seen yet: remaining actions are out of date.</summary>
    public Func<bool>? Redirected { get; init; }
    /// <summary>Steps of earlier plans in this task that succeeded.</summary>
    public HashSet<string> Completed { get; } = new();
    /// <summary>True once this task has read a web page, a file or an open document.</summary>
    public bool ReadOutsideText { get; set; }
    /// <summary>Short progress lines from a long tool, shown while it is still running.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Notes { get; } = new();

    /// <summary>Plugged in by the Windows layer: shows a short countdown, false = the user cancelled.</summary>
    public static Func<ApprovalRequest, CancellationToken, Task<bool>>? Countdown { get; set; }
    /// <summary>The user just answered a card (so moving the mouse was expected).</summary>
    public static Action? Approved { get; set; }

    public async Task Ask(ApprovalRequest r)
    {
        if (Autonomy.Skips(r))
        {   // the user chose "Just do it" in Settings; risky actions still wait a moment so they can be cancelled
            if (r.Danger && Countdown is { } wait && !await wait(r, Ct)) throw new DeniedException();
            Log?.Write("auto", Arg.Cut(r.Title + ": " + r.Detail, 160));
            return;
        }
        if (!await Gate.ApproveAsync(r, Ct)) throw new DeniedException();
        Hands.Started(); // the click that answered is not "the person took the mouse"
        Approved?.Invoke();
    }

    /// <summary>Asks once per task for a whole group of actions (for example controlling another app).</summary>
    public async Task AskOnce(string grant, ApprovalRequest r)
    {
        if (Grants.Contains(grant)) return;
        await Ask(r);
        Grants.Add(grant);
    }
}

public sealed record ToolDef(string Name, string Description, JsonObject Schema, Func<JsonElement, string> Label, Func<JsonElement, ToolContext, Task<string>> Run);

public sealed class ToolRegistry
{
    private readonly Dictionary<string, ToolDef> _tools = new();
    public IEnumerable<ToolDef> All => _tools.Values;

    public ToolRegistry Add(ToolDef t) { _tools[t.Name] = t; return this; }
    public ToolDef? Find(string name) => _tools.GetValueOrDefault(name);

    /// <summary>Tool list in the OpenAI-compatible shape that DeepSeek accepts.</summary>
    public JsonArray Schema(ISet<string>? groups = null)
    {
        var a = new JsonArray();
        foreach (var t in _tools.Values)
        {
            var g = ToolGroups.Of(t.Name);
            if (groups != null && g != null && Array.IndexOf(ToolGroups.Optional, g) >= 0 && !groups.Contains(g) && !(t.Name == "batch" && groups.Contains("web"))) continue;
            a.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = t.Schema.DeepClone() }
            });
        }
        if (groups != null) a.Add(ToolGroups.NeedToolsSchema());
        return a;
    }

    public static ToolRegistry Standard()
    {
        var r = new ToolRegistry();
        OfficeTools.Register(r);
        FileTools.Register(r);
        WebTools.Register(r);
        BrowserTools.Register(r);
        ShellTools.Register(r);
        MemoryTools.Register(r);
        PlanTools.Register(r);
        BatchTools.Register(r);
        AppRepository.Register(r);
        TeachingTools.Register(r);
        TeacherTools.Register(r);
        PlanRunner.Register(r);
        AppDiscovery.Register(r);
        AppInventory.Register(r);
        JobTools.Register(r);
        return r;
    }
}

/// <summary>Small helpers for reading the AI's tool arguments safely.</summary>
public static class Arg
{
    public static JsonObject Schema(string json) => JsonNode.Parse(json)!.AsObject();

    public static string Str(this JsonElement a, string name, bool required = true, int max = 400_000)
    {
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString() ?? "";
            if (s.Length > max) throw new ToolException($"'{name}' is too long (max {max} characters).");
            if (required && s.Trim().Length == 0) throw new ToolException($"'{name}' is empty.");
            return s;
        }
        if (required) throw new ToolException($"Missing text argument '{name}'.");
        return "";
    }

    public static int Int(this JsonElement a, string name, int fallback, int min, int max)
    {
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v))
        {
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return Math.Clamp(n, min, max);
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out n)) return Math.Clamp(n, min, max);
        }
        return fallback;
    }

    public static bool Bool(this JsonElement a, string name, bool fallback = false) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : fallback;

    public static JsonElement[] Items(this JsonElement a, string name, int max)
    {
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
        {
            if (v.GetArrayLength() > max) throw new ToolException($"'{name}' has too many items (max {max}).");
            return v.EnumerateArray().ToArray();
        }
        return [];
    }

    public static string[] Strings(this JsonElement a, string name, int max) =>
        a.Items(name, max).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToArray();

    public static string Cut(string s, int max) => s.Length <= max ? s : s[..max] + $"\n[…cut: {s.Length - max} more characters]";
}
