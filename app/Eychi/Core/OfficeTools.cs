using System.Text;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>Tools that create new files (Excel, Word, PowerPoint, certificates, text files). They never overwrite anything.</summary>
public static class OfficeTools
{
    private static readonly string[] BlockedExt = [".exe", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".msi", ".scr", ".lnk", ".reg", ".hta", ".dll", ".com", ".pif", ".jar", ".sh"];

    /// <summary>
    /// "Created" is only said after the file was opened again at its real path: it exists, is not empty, opens, and holds what was asked for.
    /// A file that fails the check is removed and the AI gets the reason, so it retries instead of reporting success.
    /// </summary>
    internal static string Done(ToolContext ctx, string path, string what, Func<FileCheck, string?>? expect = null)
    {
        var check = FileVerifier.Inspect(path);
        var problem = check.Ok ? expect?.Invoke(check) : check.Problem;
        if (problem != null)
        {
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Swallowed("broken file not removed", e); }
            ctx.Log?.Write("verify-fail", $"{what}: {problem}");
            throw new ToolException($"CHECK FAILED after writing the {what}: {problem}. The file was removed. Fix the content and call the tool again. Do not tell the user it is done.");
        }
        ctx.LastOutput = path;
        ctx.Created.Add(new CreatedFile(path, check.Summary));
        ctx.Journal.Add("created", path);
        ctx.Log?.Write("file", $"{what}: {path}");
        return $"OK. Created {what}: {path}\nVERIFIED by opening the file again: {check.Summary}";
    }

    /// <summary>The file must hold at least the number the user asked for ("10 ta savol"). Checked once per kind: if the AI sends the same number again, it is accepted.</summary>
    private static string? AskedFor(ToolContext ctx, string kind, int actual, string unit)
    {
        if (RequestCounts.For(ctx.Request, kind) is not { } asked || actual >= asked) return null;
        if (!ctx.CountRetried.Add(kind)) return null;
        return $"the user asked for {asked} {unit} but the file has {actual}";
    }

    public static void Register(ToolRegistry r)
    {
        r.Add(new ToolDef("create_spreadsheet",
            "Create a new Excel (.xlsx) file in the user's Eychi folder. Use for tables, grade sheets, schedules, budgets, class lists, trackers. " +
            "Each sheet has columns and rows. A cell is text, a number (use real JSON numbers), or a formula string starting with '=' (e.g. \"=SUM(B2:B10)\", \"=AVERAGE(C2:C20)\"). " +
            "Formulas must use English function names and commas. Add a totals/average row with formulas when it helps. Never invent personal data.",
            Arg.Schema("""
            {"type":"object","properties":{
              "title":{"type":"string","description":"File name without extension"},
              "sheets":{"type":"array","items":{"type":"object","properties":{
                 "name":{"type":"string"},
                 "columns":{"type":"array","items":{"type":"string"}},
                 "rows":{"type":"array","items":{"type":"array","items":{}}},
                 "chart":{"type":"string","enum":["bar","line","pie"],"description":"optional: first column = labels, numeric columns = series"}},
                 "required":["name","columns","rows"]}}},
              "required":["title","sheets"]}
            """),
            a => "Excel fayli yaratilmoqda: " + a.Str("title", false, 80),
            (a, ctx) =>
            {
                var sheets = a.Items("sheets", 20).Select(s => new SheetData(
                    s.Str("name", false, 60),
                    s.Strings("columns", Xlsx.MaxCols),
                    s.Items("rows", Xlsx.MaxRows).Select(row => row.ValueKind == JsonValueKind.Array ? row.EnumerateArray().Take(Xlsx.MaxCols).ToArray() : [row]).ToArray(),
                    s.Str("chart", false, 10))).ToList();
                var path = Xml.Guard(Paths.NewFile(ctx.OutputFolder, a.Str("title"), ".xlsx"), p => Xlsx.Save(p, sheets));
                int wantSheets = sheets.Count, wantRows = sheets.Sum(x => x.Rows.Length + 1);
                return Task.FromResult(Done(ctx, path, "Excel file", c =>
                    c.Sheets != wantSheets ? $"expected {wantSheets} sheet(s), the file has {c.Sheets}" :
                    c.Rows != wantRows ? $"expected {wantRows} rows (header included), the file has {c.Rows}" : null));
            }));

        r.Add(new ToolDef("create_document",
            "Create a new Word (.docx) document in the user's Eychi folder: lesson plans, tests, worksheets, letters, reports, schedules, handouts. " +
            "Write the COMPLETE, finished content (a real lesson plan has objectives, stages with timings, materials, assessment, homework). " +
            "A test or worksheet starts with a line for name, class and date, numbers every question, and puts the answer key on a separate last page (pagebreak). " +
            "blocks is an ordered list. Types: heading (level 1-3, text), paragraph (text; **bold** allowed), bullets (items), numbered (items), table (columns, rows), pagebreak.",
            Arg.Schema("""
            {"type":"object","properties":{
              "title":{"type":"string"},"subtitle":{"type":"string"},
              "blocks":{"type":"array","items":{"type":"object","properties":{
                 "type":{"type":"string","enum":["heading","paragraph","bullets","numbered","table","pagebreak"]},
                 "level":{"type":"integer"},"text":{"type":"string"},
                 "items":{"type":"array","items":{"type":"string"}},
                 "columns":{"type":"array","items":{"type":"string"}},
                 "rows":{"type":"array","items":{"type":"array","items":{}}}},
                 "required":["type"]}}},
              "required":["title","blocks"]}
            """),
            a => "Word hujjati yaratilmoqda: " + a.Str("title", false, 80),
            (a, ctx) =>
            {
                var b = new Docx.Builder();
                var title = a.Str("title");
                b.Body.Append(Docx.Para(title, "Title"));
                var sub = a.Str("subtitle", false, 300);
                if (sub.Length > 0) b.Body.Append(Docx.Para(sub, "Subtitle"));
                var blocks = a.Items("blocks", 600);
                if (blocks.Length == 0) throw new ToolException("'blocks' is empty. Write the content.");
                int nNumbered = 0, nBullets = 0, nTables = 0, nTableRows = 0;
                foreach (var blk in blocks)
                {
                    switch (blk.Str("type", false, 20).ToLowerInvariant())
                    {
                        case "heading": b.Body.Append(Docx.Para(blk.Str("text"), "Heading" + blk.Int("level", 1, 1, 3))); break;
                        case "paragraph": b.Body.Append(Docx.Para(blk.Str("text"))); break;
                        case "bullets": foreach (var i in blk.Strings("items", 200)) { b.Body.Append(Docx.Bullet(i)); nBullets++; } break;
                        case "numbered":
                            var id = b.NewNumbered();
                            foreach (var i in blk.Strings("items", 200)) { b.Body.Append(Docx.Numbered(i, id)); nNumbered++; }
                            break;
                        case "table":
                        {
                            var trows = blk.Items("rows", 500).Select(x => x.ValueKind == JsonValueKind.Array ? x.EnumerateArray().ToArray() : [x]).ToArray();
                            b.Body.Append(Docx.Table(blk.Strings("columns", 12), trows));
                            nTables++; nTableRows += trows.Length + 1;
                            break;
                        }
                        case "pagebreak": b.Body.Append(Docx.PageBreak()); break;
                        default: throw new ToolException("Unknown block type: " + blk.Str("type", false, 40));
                    }
                }
                var path = Xml.Guard(Paths.NewFile(ctx.OutputFolder, title, ".docx"), p => Docx.Save(p, title, b, Docx.PortraitSection()));
                return Task.FromResult(Done(ctx, path, "Word document", c =>
                    c.Numbered != nNumbered ? $"expected {nNumbered} numbered items, the file has {c.Numbered}" :
                    c.Bullets != nBullets ? $"expected {nBullets} bullets, the file has {c.Bullets}" :
                    c.Tables != nTables ? $"expected {nTables} table(s), the file has {c.Tables}" :
                    c.TableRows != nTableRows ? $"expected {nTableRows} table rows (header included), the file has {c.TableRows}" :
                    AskedFor(ctx, RequestCounts.Question, Math.Max(nNumbered, Math.Max(nTableRows - nTables, 0)), "questions")));
            }));

        r.Add(new ToolDef("create_presentation",
            "Create a new PowerPoint (.pptx) file (16:9) in the user's Eychi folder. A title slide is added automatically from title/subtitle. " +
            "Each slide has a short title and 3-6 SHORT bullets (a few words each, not paragraphs), or a table (columns, rows). At most 40 slides.",
            Arg.Schema("""
            {"type":"object","properties":{
              "title":{"type":"string"},"subtitle":{"type":"string"},
              "slides":{"type":"array","items":{"type":"object","properties":{
                 "title":{"type":"string"},
                 "bullets":{"type":"array","items":{"type":"string"}},
                 "table_columns":{"type":"array","items":{"type":"string"}},
                 "table_rows":{"type":"array","items":{"type":"array","items":{}}}},
                 "required":["title"]}}},
              "required":["title","slides"]}
            """),
            a => "Taqdimot yaratilmoqda: " + a.Str("title", false, 80),
            (a, ctx) =>
            {
                var slides = a.Items("slides", 40).Select(s =>
                {
                    var cols = s.Strings("table_columns", 8);
                    return new SlideData(s.Str("title"), s.Strings("bullets", 12), cols.Length > 0 ? cols : null,
                        cols.Length > 0 ? s.Items("table_rows", 12).Select(x => x.ValueKind == JsonValueKind.Array ? x.EnumerateArray().ToArray() : [x]).ToArray() : null);
                }).ToList();
                var title = a.Str("title");
                var path = Xml.Guard(Paths.NewFile(ctx.OutputFolder, title, ".pptx"), p => Pptx.Save(p, title, a.Str("subtitle", false, 200), slides));
                return Task.FromResult(Done(ctx, path, "PowerPoint presentation", c =>
                    c.Slides != slides.Count + 1 ? $"expected {slides.Count + 1} slides (title slide + {slides.Count}), the file has {c.Slides}" :
                    AskedFor(ctx, RequestCounts.Slide, c.Slides, "slides")));
            }));

        r.Add(new ToolDef("create_certificates",
            "Create a Word (.docx) file of printable landscape certificates, one page per recipient, with a decorative border. " +
            "Use the recipient names exactly as given by the user. Never invent names.",
            Arg.Schema("""
            {"type":"object","properties":{
              "heading":{"type":"string","description":"Big word at the top, e.g. SERTIFIKAT"},
              "title":{"type":"string","description":"What it is for, e.g. Olimpiadada faol ishtirok uchun"},
              "issuer":{"type":"string","description":"School or organisation name"},
              "intro":{"type":"string","description":"Line above the name, e.g. Ushbu sertifikat quyidagi o‘quvchiga beriladi"},
              "recipients":{"type":"array","items":{"type":"object","properties":{
                 "name":{"type":"string"},"lines":{"type":"array","items":{"type":"string"}}},"required":["name"]}},
              "date":{"type":"string"},"signer":{"type":"string","description":"Name and position of the person who signs"}},
              "required":["title","recipients"]}
            """),
            a => "Sertifikatlar yaratilmoqda",
            (a, ctx) =>
            {
                var people = a.Items("recipients", 300);
                if (people.Length == 0) throw new ToolException("No recipients given. Ask the user for the names.");
                var b = new Docx.Builder();
                string heading = a.Str("heading", false, 60); if (heading.Length == 0) heading = "SERTIFIKAT";
                string issuer = a.Str("issuer", false, 150), intro = a.Str("intro", false, 200), date = a.Str("date", false, 60), signer = a.Str("signer", false, 150);
                const string Teal = "0B7A75";
                for (int i = 0; i < people.Length; i++)
                {
                    string brk = i > 0 ? "<w:pageBreakBefore/>" : "";
                    string C(string after) => $"<w:jc w:val=\"center\"/><w:spacing w:before=\"0\" w:after=\"{after}\"/>";
                    if (issuer.Length > 0) b.Body.Append(Docx.Para(issuer.ToUpperInvariant(), null, brk + C("200"), $"<w:b/><w:color w:val=\"{Teal}\"/><w:spacing w:val=\"60\"/><w:sz w:val=\"26\"/>"));
                    b.Body.Append(Docx.Para(heading, null, (issuer.Length > 0 ? "" : brk) + C("160"), "<w:b/><w:color w:val=\"1D1D1F\"/><w:spacing w:val=\"80\"/><w:sz w:val=\"88\"/>"));
                    b.Body.Append(Docx.Para("—   ✦   —", null, C("240"), $"<w:color w:val=\"{Teal}\"/><w:sz w:val=\"28\"/>"));
                    if (intro.Length > 0) b.Body.Append(Docx.Para(intro, null, C("160"), "<w:color w:val=\"6E6E73\"/><w:sz w:val=\"28\"/>"));
                    b.Body.Append(Docx.Para(people[i].Str("name"), null, C("200"), $"<w:b/><w:color w:val=\"{Teal}\"/><w:sz w:val=\"72\"/>"));
                    b.Body.Append(Docx.Para(a.Str("title"), null, C("200"), "<w:color w:val=\"1D1D1F\"/><w:sz w:val=\"32\"/>"));
                    foreach (var line in people[i].Strings("lines", 6))
                        b.Body.Append(Docx.Para(line, null, C("100"), "<w:color w:val=\"444444\"/><w:sz w:val=\"26\"/>"));
                    if (date.Length > 0 || signer.Length > 0)
                        b.Body.Append(Docx.Para(string.Join("          ", new[] { date, signer }.Where(x => x.Length > 0)), null, "<w:jc w:val=\"center\"/><w:spacing w:before=\"480\" w:after=\"0\"/>", "<w:color w:val=\"6E6E73\"/><w:sz w:val=\"24\"/>"));
                }
                var path = Xml.Guard(Paths.NewFile(ctx.OutputFolder, a.Str("title") + " sertifikatlar", ".docx"), p => Docx.Save(p, a.Str("title"), b, Docx.CertificateSection()));
                return Task.FromResult(Done(ctx, path, $"{people.Length} certificate(s) (Word)", c =>
                {
                    if (c.PageBreaks != people.Length - 1) return $"expected {people.Length} certificate pages, the file has {c.PageBreaks + 1}";
                    var missing = people.Select(x => x.Str("name")).Where(n => !c.Text.Contains(n, StringComparison.Ordinal)).Take(3).ToList();
                    if (missing.Count > 0) return "these names are not in the file: " + string.Join(", ", missing);
                    return AskedFor(ctx, RequestCounts.Certificate, people.Length, "certificates");
                }));
            }));

        r.Add(new ToolDef("create_text_file",
            "Create a new plain text file in the user's Eychi folder: .txt, .md, .csv, .html, .json, .xml, .rtf-free text, .srt, .py, etc. " +
            "Executable or script types (.exe .bat .ps1 .js .vbs …) are not allowed. For web pages write complete, self-contained HTML.",
            Arg.Schema("""{"type":"object","properties":{"file_name":{"type":"string","description":"e.g. notes.txt, page.html, students.csv"},"content":{"type":"string"}},"required":["file_name","content"]}"""),
            a => "Fayl yaratilmoqda: " + a.Str("file_name", false, 80),
            (a, ctx) =>
            {
                var name = Paths.SafeName(Path.GetFileNameWithoutExtension(a.Str("file_name")), "Eychi");
                var ext = Path.GetExtension(a.Str("file_name")).ToLowerInvariant();
                if (ext.Length == 0) ext = ".txt";
                if (BlockedExt.Contains(ext)) throw new ToolException($"{ext} files are not allowed. Choose a document or data type.");
                if (ext.Length > 8 || !ext.Skip(1).All(char.IsLetterOrDigit)) throw new ToolException("Bad file extension.");
                var path = Paths.NewFile(ctx.OutputFolder, name, ext);
                var enc = ext is ".csv" ? new UTF8Encoding(true) : new UTF8Encoding(false); // BOM so Excel reads Uzbek letters in csv
                File.WriteAllText(path, a.Str("content"), enc);
                return Task.FromResult(Done(ctx, path, "text file", c => c.Bytes < Encoding.UTF8.GetByteCount(a.Str("content")) ? "the file is shorter than the text that was written (cut off?)" : null));
            }));
    }
}
