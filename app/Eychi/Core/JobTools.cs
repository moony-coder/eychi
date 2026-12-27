using System.Text.Json;
namespace Eychi.Services;

public sealed class JobItem { public string Text { get; set; } = ""; public string Status { get; set; } = "todo"; public string Note { get; set; } = ""; }
public sealed class Job { public string Title { get; set; } = ""; public string How { get; set; } = ""; public List<JobItem> Items { get; set; } = new(); }

/// <summary>
/// Long work over many items (songs, students, files, messages). The list lives on disk, so a stop, a cost limit or a restart loses nothing:
/// "davom et" goes on from the next item. Nothing here knows what the items are.
/// </summary>
public static class JobStore
{
    public const int MaxItems = 300;
    private static string File_ => Path.Combine(Paths.DataFolder, "job.json");

    public static Job? Load()
    {
        try { return File.Exists(File_) ? JsonSerializer.Deserialize<Job>(File.ReadAllText(File_)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(Job job) { Directory.CreateDirectory(Paths.DataFolder); AppSettings.WriteAtomic(File_, JsonSerializer.Serialize(job)); }
    public static void Clear() { if (File.Exists(File_)) File.Delete(File_); }
    public static int Left() => Load()?.Items.Count(i => i.Status == "todo") ?? 0;

    public static string Describe(Job job)
    {
        int done = job.Items.Count(i => i.Status == "done"), failed = job.Items.Count(i => i.Status == "failed");
        var head = $"«{job.Title}»: {done} done, {failed} failed, {job.Items.Count - done - failed} left of {job.Items.Count}.";
        var next = job.Items.FindIndex(i => i.Status == "todo");
        if (next < 0)
            return head + " FINISHED." + (failed > 0 ? " Failed: " + string.Join("; ", job.Items.Where(i => i.Status == "failed").Take(20).Select(i => i.Text + " (" + i.Note + ")")) : "");
        return head + $"\nNEXT #{next + 1}: {job.Items[next].Text}\nSTEPS FOR EACH ITEM: {job.How}";
    }

    /// <summary>Added to the instructions while the job is being worked on.</summary>
    public static string Note() => Load() is { } j && j.Items.Any(i => i.Status == "todo") ? "\nUNFINISHED JOB (data):\n" + Arg.Cut(Describe(j), 1500) : "";
}

public static class JobTools
{
    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("job",
            "Long work over many items. start (title, how, items: EVERY item), add (items), done or fail (n, note) after each item, status, cancel. The list is kept on disk and can be resumed.",
            Arg.Schema("""{"type":"object","properties":{"action":{"type":"string","enum":["start","add","done","fail","status","cancel"]},"title":{"type":"string"},"how":{"type":"string","description":"exact steps for ONE item"},"items":{"type":"array","items":{"type":"string"}},"n":{"type":"integer"},"note":{"type":"string"}},"required":["action"]}"""),
            a => "Ro‘yxat: " + a.Str("action", false, 10),
            (a, ctx) => Task.FromResult(Run(a, ctx))));

        r.Add(new ToolDef("wait_for_file",
            "Wait until a new file has finished downloading or saving (Downloads by default, one subfolder deep). Returns its full path. contains = part of the name.",
            Arg.Schema("""{"type":"object","properties":{"folder":{"type":"string"},"contains":{"type":"string"},"seconds":{"type":"integer","description":"default 90, up to 300"}}}"""),
            a => "Fayl kutilmoqda",
            WaitForFile));

        r.Add(new ToolDef("list_drives",
            "Disks and USB flash drives that are plugged in, with their letters and free space. Copy files there with file_operation.",
            Arg.Schema("""{"type":"object","properties":{}}"""),
            a => "Disklar",
            (a, ctx) => Task.FromResult(string.Join("\n", DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Removable or DriveType.Fixed)
                .Select(d => $"{d.Name}  {(d.DriveType == DriveType.Removable ? "USB/removable" : "disk")} «{d.VolumeLabel}», {d.AvailableFreeSpace / 1024 / 1024} MB free")))));
    }

    private static string Run(JsonElement a, ToolContext ctx)
    {
        var action = a.Str("action", true, 10);
        if (action == "cancel") { JobStore.Clear(); return "OK. Job cancelled."; }
        var items = a.Strings("items", JobStore.MaxItems).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => new JobItem { Text = s.Trim() }).ToList();
        var job = JobStore.Load();
        if (action == "start")
        {
            if (items.Count == 0) throw new ToolException("Give every item in 'items'.");
            job = new Job { Title = a.Str("title", false, 200), How = a.Str("how", true, 1200), Items = items };
        }
        if (job == null) throw new ToolException("There is no job. Use start.");
        if (action == "add") job.Items.AddRange(items.Take(Math.Max(0, JobStore.MaxItems - job.Items.Count)));
        if (action is "done" or "fail")
        {
            int n = a.Int("n", 0, 0, JobStore.MaxItems);
            if (n < 1 || n > job.Items.Count || job.Items[n - 1].Status != "todo") throw new ToolException("Give n: the number of an item that is still open.");
            job.Items[n - 1].Status = action == "done" ? "done" : "failed";
            job.Items[n - 1].Note = a.Str("note", false, 200);
            ctx.ItemsClosed++; // the engine gives the next item a fresh step and cost allowance
        }
        ctx.UsedJob = true;
        JobStore.Save(job);
        return "OK. " + JobStore.Describe(job);
    }

    private static async Task<string> WaitForFile(JsonElement a, ToolContext ctx)
    {
        var folder = a.Str("folder", false, 500) is { Length: > 0 } f ? Paths.Resolve(f) : Paths.Downloads;
        if (Paths.IsSecret(folder) || !Paths.InFriendlyFolder(folder)) throw new ToolException("Only Downloads, Documents, Desktop or Pictures can be watched.");
        var part = a.Str("contains", false, 200);
        var started = DateTime.UtcNow;
        var until = started.AddSeconds(a.Int("seconds", 90, 1, 300));
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true };
        var sizes = new Dictionary<string, long>();
        while (true)
        {
            if (Directory.Exists(folder))
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
                {
                    // a download may have ended just before this call: look back two minutes, but never give the same file twice
                    var touched = file.CreationTimeUtc > file.LastWriteTimeUtc ? file.CreationTimeUtc : file.LastWriteTimeUtc;
                    if (touched < started.AddMinutes(-2) || ctx.FilesGiven.Contains(file.FullName) || file.Extension.ToLowerInvariant() is ".tmp" or ".part" or ".crdownload" or ".partial") continue;
                    if (part.Length > 0 && !file.Name.Contains(part, StringComparison.OrdinalIgnoreCase)) continue;
                    if (file.Length > 0 && sizes.TryGetValue(file.FullName, out var before) && before == file.Length)
                    {
                        ctx.FilesGiven.Add(file.FullName);
                        return FileTools.Untrusted("a file name", file.FullName);
                    }
                    sizes[file.FullName] = file.Length;
                }
            if (DateTime.UtcNow >= until) return "ERROR: no new file appeared in time. Check that the download really started.";
            await Task.Delay(1000, ctx.Ct);
        }
    }
}
