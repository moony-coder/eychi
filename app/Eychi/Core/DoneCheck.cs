using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Machine-checked success condition for a multi-step task (file_exists, file_contains, tool_succeeded, text_in_trace).</summary>
public sealed record TaskGoal(string Kind, string Target, string? Contains = null);

/// <summary>The AI's "done" is checked against what the tools really did. The AI's words alone prove nothing.</summary>
public static class DoneCheck
{
    private static readonly HashSet<string> MetaTools = new(StringComparer.OrdinalIgnoreCase) { "plan", "plan_done", "need_tools", "remember", "forget" };

    private static bool FailedResult(string r) =>
        r.StartsWith("ERROR", StringComparison.Ordinal) || r.StartsWith("DENIED", StringComparison.Ordinal) || r.Contains("[no-change]", StringComparison.Ordinal);

    private static string Norm(string s) =>
        Regex.Replace(s.Replace('\'', '‘').Replace('’', '‘').Replace('ʻ', '‘').Replace('ʼ', '‘'), @"\s+", " ").Trim().ToLowerInvariant();

    /// <summary>Checks one stated goal against disk or tool trace. Returns null when proven, or the failure reason.</summary>
    public static string? CheckGoal(TaskGoal goal, IReadOnlyList<(string Tool, string Args, string Result)> trace, string? outputFolder = null)
    {
        var kind = (goal.Kind ?? "").Trim().ToLowerInvariant();
        var target = (goal.Target ?? "").Trim();
        switch (kind)
        {
            case "file_exists":
            case "file_contains":
            {
                if (target.Length == 0) return "goal target file path is empty";
                var resolved = !string.IsNullOrWhiteSpace(outputFolder) && !Path.IsPathRooted(target) && File.Exists(Path.Combine(outputFolder, target))
                    ? Path.GetFullPath(Path.Combine(outputFolder, target))
                    : Paths.Resolve(target);
                if (Paths.IsSecret(resolved)) return "goal refused: protected or secret path";
                var check = FileVerifier.Inspect(resolved);
                if (!check.Ok) return $"file '{target}' failed check: {check.Problem}";
                if (kind == "file_contains" && string.IsNullOrWhiteSpace(goal.Contains))
                    return $"file_contains goal for '{target}' has no 'contains' text";
                if (!string.IsNullOrWhiteSpace(goal.Contains) && !FileVerifier.ContainsText(check, goal.Contains))
                    return $"file '{target}' does not contain «{Arg.Cut(goal.Contains, 60)}»";
                return null;
            }
            case "tool_succeeded":
            {
                if (target.Length == 0 || MetaTools.Contains(target)) return $"invalid tool_succeeded target '{target}'";
                var calls = trace.Where(t => t.Tool.Equals(target, StringComparison.OrdinalIgnoreCase)).ToList();
                if (calls.Count == 0) return $"tool '{target}' never ran";
                if (!string.IsNullOrWhiteSpace(goal.Contains))
                {
                    var needle = Norm(goal.Contains);
                    bool matched = calls.Any(t => !FailedResult(t.Result) && (Norm(t.Result).Contains(needle, StringComparison.Ordinal) || Norm(t.Args).Contains(needle, StringComparison.Ordinal)));
                    return matched ? null : $"no successful '{target}' call matched «{Arg.Cut(goal.Contains, 60)}»";
                }
                return FailedResult(calls[^1].Result) ? $"last '{target}' call did not succeed" : null;
            }
            case "text_in_trace":
            {
                var needle = !string.IsNullOrWhiteSpace(goal.Contains) ? goal.Contains : target;
                if (string.IsNullOrWhiteSpace(needle)) return "text_in_trace goal has no text";
                var filterTool = !string.IsNullOrWhiteSpace(goal.Contains) && target.Length > 0 ? target : null;
                if (filterTool != null && MetaTools.Contains(filterTool)) return $"invalid text_in_trace tool '{filterTool}'";
                var normNeedle = Norm(needle);
                bool found = trace.Any(t =>
                    !MetaTools.Contains(t.Tool)
                    && (filterTool == null || t.Tool.Equals(filterTool, StringComparison.OrdinalIgnoreCase))
                    && !FailedResult(t.Result)
                    && Norm(t.Result).Contains(normNeedle, StringComparison.Ordinal));
                return found ? null : $"«{Arg.Cut(needle, 60)}» was not observed in any successful tool result";
            }
            default:
                return $"unknown goal kind '{goal.Kind}'";
        }
    }

    public static List<string> CheckGoals(IReadOnlyList<TaskGoal> goals, IReadOnlyList<(string Tool, string Args, string Result)> trace, string? outputFolder = null)
    {
        var fails = new List<string>();
        foreach (var g in goals)
            if (CheckGoal(g, trace, outputFolder) is { } why) fails.Add(why);
        return fails;
    }

    private static readonly Regex Claims = new(
        @"\b(saved|opened|closed|sent|created|deleted|taken|captured|renamed|moved|copied|liked|unliked|removed|muted|unmuted|adjusted|changed|set|pressed|clicked|" +
        @"bajarildi|bajardim|saqlandi|saqladim|ochildi|ochdim|yopildi|yopdim|yuborildi|yubordim|yaratildi|yaratdim|" +
        @"o‘chirildi|o‘chirdim|olindi|oldim|yozildi|yozdim|qo‘shildi|qo‘shdim|" +
        @"bosildi|bosdim|qo‘yildi|qo‘ydim|olib tashlandi|olib tashladim|o‘zgartirildi|o‘zgartirdim|" +
        @"ko‘tarildi|ko‘tardim|pasaytirildi|pasaytirdim|pasaydi|balandlatildi|balandlatdim|balandlantirildi|balandlantirdim|balandladi|kamaytirildi|kamaytirdim|oshirildi|oshirdim|oshdi|" +
        @"to‘xtatildi|to‘xtatdim|to‘xtadi|pauza qilindi|pauza qildim|pauzaga qo‘yildi|pauzaga qo‘ydim|davom ettirildi|davom ettirdim|" +
        @"yoqildi|yoqdim|tushirildi|tushirdim|kiritildi|kiritdim|joylashtirildi|joylashtirdim|" +
        @"belgilandi|tanlandi|qulflandi|qulfladim|kattalashtirildi|kichraytirildi|" +
        @"ijro etilmoqda|ijro etilyapti|bosilgan|\d+\s*%\s*(?:ga\s*)?qilindi|" +
        @"paused|stopped|resumed|dimmed|brightened|raised|lowered|typed|searched|played|" +
        @"открыл|сохранил|отправил|создал|нажал|убрал|изменил|поставил|уменьшил|увеличил)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "done" and "tayyor" also mean "here is your answer", so they are only doubted when an action actually failed
    private static readonly Regex General = new(@"\b(done|tayyor|qilindi|qildim|сделано|готово)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Tools that only look. They cannot make anything "done".</summary>
    internal static readonly HashSet<string> Looks = new(StringComparer.Ordinal)
    {
        "look_screen", "screen_snapshot", "screen_text", "read_screen", "read_window_text", "list_windows", "wait", "wait_for", "wait_for_window",
        "read_file", "list_folder", "find_files", "list_drives", "web_search", "fetch_url", "youtube_search", "office_read", "web_page_read",
        "app_discover", "app_inventory", "clipboard_get", "plan", "plan_done",
    };

    public enum Doubt { None, NothingDone, LastFailed, Promised }

    // "I will start" with no tool run: an empty promise
    private static readonly Regex Promises = new(
        @"\b(boshlayman|yozaman|ochaman|yopaman|bosaman|o‘ynayman|qilaman|kutaman|boshlaymiz|i will|i‘ll|i am going to|i‘m going to|начну|открою|закрою|напишу|нажму)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // the person said they will start, or to wait or stop: answering "I will wait" without acting is right then
    private static readonly Regex AskedToWait = new(@"\b(o‘zim|kut|kutib|to‘xta|to‘xtat|hech narsa|boshlagan paytim|wait|don‘t|подожди|жди|стоп)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Doubt Check(string answer, IReadOnlyList<(string Tool, string Args, string Result)> trace, string? request = null)
    {
        bool mayWait = request != null && AskedToWait.IsMatch(request.Replace('\'', '‘').Replace('’', '‘').Replace('ʻ', '‘').Replace('ʼ', '‘'));
        var text = answer.Replace('\'', '‘').Replace('’', '‘').Replace('ʻ', '‘');
        bool specific = Claims.IsMatch(text);
        var actions = trace.Where(t => !Looks.Contains(t.Tool)).ToList();
        if (!specific && !mayWait && actions.Count == 0 && Promises.IsMatch(text)) return Doubt.Promised;
        if (!specific && !General.IsMatch(text)) return Doubt.None;
        if (actions.Count == 0) return specific ? Doubt.NothingDone : Doubt.None;
        var last = actions[^1].Result;
        return last.StartsWith("ERROR", StringComparison.Ordinal) || last.StartsWith("DENIED", StringComparison.Ordinal) || last.Contains("[no-change]", StringComparison.Ordinal)
            ? Doubt.LastFailed : Doubt.None;
    }

    /// <summary>Sent to the AI once, so it can still do the work or say honestly that it did not.</summary>
    public static string Nudge(Doubt d) => d == Doubt.Promised
        ? "[Eychi: you only promised to do it. Call the tool NOW. If you must wait for something to start, use wait_for (enabled:true) and then act in the same batch. If you cannot do it, say so plainly.]"
        : "[Eychi: you say it is done, but " +
        (d == Doubt.NothingDone ? "no tool that does anything has run for this request" : "the last action failed or changed nothing") +
        ". Do it now with the tools and check the result, or tell the user plainly that it was not done. If it was done in an earlier turn, say so.]";

    /// <summary>Added to the answer by the program when the AI insists.</summary>
    public static string Warning(Doubt d) => d is Doubt.NothingDone or Doubt.Promised
        ? "⚠ Tekshiruv: bu safar hech qanday amal bajarilmadi."
        : "⚠ Tekshiruv: oxirgi amal bajarilmadi yoki hech narsani o‘zgartirmadi.";
}
