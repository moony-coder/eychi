using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// Files by spoken name. The tools keep the safety (approval, Recycle Bin, never overwrite); this code picks the RIGHT file
/// and proves the result. A file is changed only when the name the user said is exactly one file's name.
/// </summary>
public static class FileSkills
{
    private const string Folders = "(?<folder>downloads|yuklamalar|загрузки|documents|hujjatlar|документы|desktop|ish stoli|рабочий стол|pictures|rasmlar|картинки)";
    private const string InFolders = "(?<folder>downloads|yuklamalar|загрузки|загрузках|documents|hujjatlar|документы|документах|desktop|ish stoli|рабочий стол|рабочем столе|pictures|rasmlar|картинки|картинках)";
    private static readonly string[] Keys = ["faylini", "delete file", "rename file", "move file", "удали файл", "переименуй файл", "перемести файл"];

    private static string FolderName(string spoken) => spoken.ToLowerInvariant() switch
    {
        "downloads" or "yuklamalar" or "загрузки" => "Downloads",
        "documents" or "hujjatlar" or "документы" => "Documents",
        "desktop" or "ish stoli" or "рабочий стол" => "Desktop",
        _ => "Pictures",
    };

    private static string InFolderName(string spoken) => spoken.ToLowerInvariant() switch
    {
        "downloads" or "yuklamalar" or "загрузки" or "загрузках" => "Downloads",
        "documents" or "hujjatlar" or "документы" or "документах" => "Documents",
        "desktop" or "ish stoli" or "рабочий стол" or "рабочем столе" => "Desktop",
        _ => "Pictures",
    };

    /// <summary>One apostrophe and lower case, so a spoken name compares fairly with a file name.</summary>
    private static string Plain(string s) => Regex.Replace(s, "['’‘ʻ`´]", "'").Trim().ToLowerInvariant();

    public sealed record Found(string? Path, SkillResult? Answer);

    /// <summary>A file request ends here: the AI must never pick a "similar" file for one that was not found or did not work.</summary>
    private static SkillResult Stop(SkillRun run, Say s) => run.Denied ? run.Fail(s) : new(SkillStatus.Failed, s);

    /// <summary>The one file meant, or what to answer instead. Use this in every skill that takes a file name.</summary>
    public static async Task<Found> One(SkillRun run, string spoken)
    {
        // search by the longest plain word, then compare the whole name ourselves (apostrophes differ between speech and disk)
        var word = Regex.Split(Plain(spoken), @"[^\p{L}\p{N}]+").OrderByDescending(w => w.Length).FirstOrDefault() ?? "";
        var none = new Say($"I did not find a file called “{spoken}”.", $"“{spoken}” nomli fayl topilmadi.", $"Файл «{spoken}» не найден.");
        if (word.Length == 0) return new(null, Stop(run, none));
        var r = await run.Call("find_files", new { query = word });
        if (!r.Ok) return new(null, run.Fail(none)); // the search itself is broken: the AI may help
        var all = r.Text.Split('\n').Select(l => Regex.Match(l.TrimEnd(), @"^(.+?)  \((?!folder)[^()]*\)$"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        var want = Plain(spoken);
        var exact = all.Where(p => Plain(Path.GetFileName(p)) == want || Plain(Path.GetFileNameWithoutExtension(p)) == want).ToList();
        if (exact.Count == 1) return new(exact[0], null);
        var near = exact.Count > 1 ? exact : all.Where(p => Plain(Path.GetFileName(p)).Contains(want)).ToList();
        if (near.Count == 0) return new(null, Stop(run, none));
        var names = string.Join(", ", near.Take(3).Select(Path.GetFileName));
        return new(null, Stop(run, new($"I changed nothing. Say the exact name: {names}", $"Hech narsani o‘zgartirmadim. Aniq nomini ayting: {names}", $"Ничего не изменил. Назовите точное имя: {names}")));
    }

    public static IEnumerable<Skill> All()
    {
        yield return new Skill("files.open", "open a file found by its name", ["name"], Keys,
            [
                new("en", @"open (?:the )?file (?!explorer|manager)(?<name>.+)"),
                new("uz", "(?<name>.+?) faylini och"),
                new("ru", "открой файл (?<name>.+)"),
            ],
            async run =>
            {
                var file = await One(run, run.Arg("name"));
                if (file.Path == null) return file.Answer!;
                var name = Path.GetFileName(file.Path);
                if (!(await run.Call("open_item", new { target = file.Path })).Ok)
                    return run.Fail(new($"I could not open {name}.", $"{name} faylini ocha olmadim.", $"Не удалось открыть {name}."));
                var stem = Path.GetFileNameWithoutExtension(file.Path);
                return await run.Until(async () => (await run.Windows()).Any(t => t.Contains(stem, StringComparison.OrdinalIgnoreCase)), 6000, 400)
                    ? run.Verified(new($"{name} is open.", $"{name} ochildi.", $"{name} открыт."))
                    : run.Unverified(new($"I asked Windows to open {name}, but do not see its window yet.", $"{name} ni ochishni so‘radim, lekin oynasi hali ko‘rinmayapti.", $"Запросил открытие {name}, но окна пока не вижу."));
            });

        yield return new Skill("files.delete", "move a file to the Recycle Bin", ["name"], Keys,
            [
                new("en", "delete (?:the )?file (?<name>.+)"),
                new("uz", "(?<name>.+?) faylini (?:o‘chir(?:ib tashla)?|savatga tashla)"),
                new("ru", "удали файл (?<name>.+)"),
            ],
            async run =>
            {
                var file = await One(run, run.Arg("name"));
                if (file.Path == null) return file.Answer!;
                var name = Path.GetFileName(file.Path);
                var r = await run.Call("file_operation", new { action = "delete", path = file.Path });
                return r.Ok && !File.Exists(file.Path)
                    ? run.Verified(new($"{name} is in the Recycle Bin.", $"{name} savatga tashlandi.", $"{name} в корзине."))
                    : run.Fail(new($"I could not delete {name}.", $"{name} faylini o‘chira olmadim.", $"Не удалось удалить {name}."));
            });

        yield return new Skill("files.rename", "rename a file", ["name", "to"], Keys,
            [
                new("en", "rename (?:the )?file (?<name>.+?) to (?<to>.+)"),
                new("uz", "(?<name>.+?) faylini (?<to>.+?) deb (?:nomla|o‘zgartir)"),
                new("ru", "переименуй файл (?<name>.+?) в (?<to>.+)"),
            ],
            async run =>
            {
                var file = await One(run, run.Arg("name"));
                if (file.Path == null) return file.Answer!;
                var name = Path.GetFileName(file.Path);
                var to = Paths.SafeName(run.Arg("to"));
                var ext = Path.GetExtension(file.Path);
                if (!to.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) to += ext; // keep the file type
                var target = Path.Combine(Path.GetDirectoryName(file.Path)!, to);
                var r = await run.Call("file_operation", new { action = "rename", path = file.Path, target = to });
                return r.Ok && File.Exists(target)
                    ? run.Verified(new($"{name} is now {to}.", $"{name} nomi {to} bo‘ldi.", $"{name} теперь {to}."))
                    : run.Fail(new($"I could not rename {name}.", $"{name} nomini o‘zgartira olmadim.", $"Не удалось переименовать {name}."));
            });

        yield return new Skill("files.move", "move a file to Downloads, Documents, Desktop or Pictures", ["name", "folder"], Keys,
            [
                new("en", "move (?:the )?file (?<name>.+?) to (?:the )?" + Folders),
                new("uz", "(?<name>.+?) faylini " + Folders + "(?: papkasi)?ga (?:ko‘chir|o‘tkaz)"),
                new("ru", "перемести файл (?<name>.+?) (?:в|на) " + Folders),
            ],
            async run =>
            {
                var file = await One(run, run.Arg("name"));
                if (file.Path == null) return file.Answer!;
                var name = Path.GetFileName(file.Path);
                var folder = FolderName(run.Arg("folder"));
                var target = Path.Combine(Paths.Resolve(folder), name);
                var r = await run.Call("file_operation", new { action = "move", path = file.Path, target });
                return r.Ok && File.Exists(target)
                    ? run.Verified(new($"{name} moved to {folder}.", $"{name} {folder} papkasiga ko‘chirildi.", $"{name} перемещён в {folder}."))
                    : run.Fail(new($"I could not move {name}; a file with that name may already be there.", $"{name} faylini ko‘chira olmadim; u yerda shunday fayl bo‘lishi mumkin.", $"Не удалось переместить {name}; возможно, такой файл там уже есть."));
            });

        yield return new Skill("files.copy", "copy a file to Downloads, Documents, Desktop or Pictures", ["name", "folder"],
            ["copy file", "copy the file", "faylini nusxala", "kopiya qil", "скопируй файл", "копируй файл"],
            [
                new("en", "copy (?:the )?file (?<name>.+?) to (?:the )?" + Folders),
                new("uz", "(?<name>.+?) faylini " + Folders + "(?: papkasi)?ga (?:nusxala|ko‘chirib qo‘y|kopiya qil)"),
                new("ru", "(?:скопируй|копируй) файл (?<name>.+?) (?:в|на) " + Folders),
            ],
            async run =>
            {
                var file = await One(run, run.Arg("name"));
                if (file.Path == null) return file.Answer!;
                var name = Path.GetFileName(file.Path);
                var folder = FolderName(run.Arg("folder"));
                var target = Path.Combine(Paths.Resolve(folder), name);
                var r = await run.Call("file_operation", new { action = "copy", path = file.Path, target });
                return r.Ok && File.Exists(target) && File.Exists(file.Path)
                    ? run.Verified(new($"{name} copied to {folder}.", $"{name} {folder} papkasiga nusxalandi.", $"{name} скопирован в {folder}."))
                    : run.Fail(new($"I could not copy {name}; a file with that name may already be there.", $"{name} faylini nusxalab bo‘lmadi; u yerda shunday fayl bo‘lishi mumkin.", $"Не удалось скопировать {name}; возможно, такой файл там уже есть."));
            });

        yield return new Skill("files.new_folder", "create a folder in Downloads, Documents, Desktop or Pictures", ["name", "folder"],
            ["create folder", "create a folder", "create a new folder", "new folder", "make a folder", "make a new folder", "papka yarat", "papkasini yarat", "papka tuz", "создай папку", "новую папку", "сделай папку"],
            [
                new("en", "(?:create|make) (?:a )?(?:new )?folder (?:called |named )?(?<name>.+?) (?:in|on) (?:the )?" + InFolders),
                new("en", "new folder (?:called |named )?(?<name>.+?) (?:in|on) (?:the )?" + InFolders),
                new("uz", InFolders + "(?: papkasi)?da (?<name>(?!yangi\\s+(?:nomli\\s+|deb\\s+)?papka(?:sini)?\\s+(?:yarat|tuz)$).+?) (?:nomli |deb )?(?:yangi )?papka(?:sini)? (?:yarat|tuz)"),
                new("uz", "(?<name>(?!yangi\\s+(?:nomli\\s+|deb\\s+)?papka(?:sini)?\\s+).+?) (?:nomli )?(?:yangi )?papka(?:sini)? " + InFolders + "(?: papkasi)?da (?:yarat|tuz)"),
                new("ru", "(?:создай|сделай) (?:новую )?папку (?<name>.+?) (?:в|на) " + InFolders),
                new("ru", "(?:в|на) " + InFolders + " (?:создай|сделай) (?:новую )?папку (?<name>.+)"),
            ],
            async run =>
            {
                var folder = InFolderName(run.Arg("folder"));
                var name = Paths.SafeName(run.Arg("name"), "");
                if (name.Length == 0)
                    return run.Fail(new("Tell me the folder name.", "Papka nomini ayting.", "Назовите имя папки."));
                var target = Path.Combine(Paths.Resolve(folder), name);
                var r = await run.Call("file_operation", new { action = "create_folder", path = target });
                if (!r.Ok || !Directory.Exists(target))
                    return run.Fail(new($"I could not create folder {name} in {folder}.", $"{folder} ichida {name} papkasini yarata olmadim.", $"Не удалось создать папку {name} в {folder}."));
                return r.Text.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                    ? run.Verified(new($"Folder {name} already exists in {folder}.", $"{name} papkasi {folder} ichida allaqachon bor.", $"Папка {name} уже есть в {folder}."))
                    : run.Verified(new($"Folder {name} created in {folder}.", $"{name} papkasi {folder} ichida yaratildi.", $"Папка {name} создана в {folder}."));
            });

        yield return new Skill("files.find", "find files by name and say up to 3 names", ["name"],
            ["find file", "find the file", "search for file", "search for the file", "faylini top", "faylini qidir", "faylini izla", "найди файл", "поищи файл"],
            [
                new("en", "(?:find|search for) (?:the )?file (?<name>.+)"),
                new("uz", "(?<name>.+?) faylini (?:top|qidir|izla)(?:ib ber)?"),
                new("ru", "(?:найди|поищи) файл (?<name>.+)"),
            ],
            async run =>
            {
                var spoken = run.Arg("name").Trim();
                var none = new Say($"I did not find a file called “{spoken}”.", $"“{spoken}” nomli fayl topilmadi.", $"Файл «{spoken}» не найден.");
                var files = new List<string>();
                // as heard, then with the spaces out: speech writes "ASR" as "A SR"
                foreach (var want in new[] { Plain(spoken), Plain(spoken).Replace(" ", "") }.Distinct())
                {
                    var words = Regex.Split(want, @"[^\p{L}\p{N}']+").Where(w => w.Length > 0).ToList();
                    var longest = words.SelectMany(w => w.Split('\'')).OrderByDescending(w => w.Length).FirstOrDefault() ?? "";
                    if (longest.Length == 0) continue;
                    var r = await run.Call("find_files", new { query = longest });
                    if (!r.Ok) return run.Fail(none);
                    files = r.Text.Split('\n')
                        .Select(l => Regex.Match(l.TrimEnd(), @"^(.+?)  \([^()]*\)$"))
                        .Where(m => m.Success)
                        .Select(m => Path.GetFileName(m.Groups[1].Value))
                        .Where(n => words.All(Plain(n).Contains))
                        .Take(3)
                        .ToList();
                    if (files.Count > 0) break;
                }
                if (files.Count == 0) return run.Verified(none);
                var names = string.Join(", ", files);
                return run.Verified(new($"Found: {names}.", $"Topildi: {names}.", $"Найдено: {names}."));
            });

        yield return new Skill("files.recent", "list the newest 3 files in Downloads, Documents, Desktop or Pictures", ["folder"],
            ["recent files", "newest files", "latest files", "oxirgi fayllar", "so‘nggi fayllar", "yangi fayllar", "последние файлы", "новые файлы", "недавние файлы"],
            [
                new("en", "(?:show |list )?(?:the )?(?:recent|newest|latest) files (?:in|on) (?:the )?" + InFolders),
                new("uz", InFolders + "(?: papkasi)?dagi (?:oxirgi|so‘nggi|yangi) fayllar(?:ni ko‘rsat)?"),
                new("ru", "(?:покажи )?(?:последние|новые|недавние) файлы (?:в|на) " + InFolders),
            ],
            async run =>
            {
                var folder = InFolderName(run.Arg("folder"));
                var r = await run.Call("list_folder", new { path = folder });
                if (!r.Ok) return run.Fail(new($"I could not read {folder}.", $"{folder} papkasini o‘qiy olmadim.", $"Не удалось прочитать {folder}."));
                var newest = r.Text.Split('\n')
                    .Select(l => Regex.Match(l.TrimEnd(), @"^(?<name>.+?)  \([^()]*,\s*(?<date>\d{4}-\d{2}-\d{2}(?: \d{2}:\d{2})?)\)$"))
                    .Where(m => m.Success)
                    .Select(m => (Name: m.Groups["name"].Value, Date: m.Groups["date"].Value))
                    .OrderByDescending(f => f.Date, StringComparer.Ordinal)
                    .Take(3)
                    .Select(f => f.Name)
                    .ToList();
                if (newest.Count == 0)
                    return r.Text.Contains("Folder:", StringComparison.Ordinal) || r.Text.Contains("(empty)", StringComparison.OrdinalIgnoreCase)
                        ? run.Verified(new($"There are no files in {folder}.", $"{folder} papkasida fayl yo‘q.", $"В {folder} нет файлов."))
                        : run.Unverified(new($"I listed {folder}, but could not read the file dates.", $"{folder} papkasini ochdim, lekin fayl sanalarini o‘qiy olmadim.", $"Открыл {folder}, но не удалось прочитать даты файлов."));
                var names = string.Join(", ", newest);
                return run.Verified(new($"Newest in {folder}: {names}.", $"{folder} ichidagi eng yangi fayllar: {names}.", $"Новые файлы в {folder}: {names}."));
            });
    }
}
