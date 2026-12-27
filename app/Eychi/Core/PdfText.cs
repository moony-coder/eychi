using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>
/// Reads the text of a PDF with no extra libraries: parses objects, page tree, fonts (ToUnicode) and text operators.
/// Works for normal text PDFs (Word, LibreOffice, Chrome, most generators). It cannot read scanned pages
/// (those are pictures), password-protected files, or unusual encodings; it says so instead of guessing.
/// </summary>
public static class PdfText
{
    // ── PDF values ──
    private sealed record PName(string V);
    private sealed record PRef(int Num);
    private sealed class PStr(byte[] bytes) { public byte[] Bytes { get; } = bytes; }
    private sealed class PObj { public object? Value; public byte[]? Stream; public bool Decoded; public byte[]? Data; }
    private sealed class PDict : Dictionary<string, object?> { }

    private sealed class Font { public Dictionary<int, string>? Map; public int CodeBytes = 1; }

    private sealed class Doc
    {
        public readonly Dictionary<int, PObj> Objs = new();
        public readonly Dictionary<int, Font> Fonts = new();
        public bool Unreadable;
    }

    public static string Extract(string path, int maxPages, out int pageCount, out bool hadUnreadable)
    {
        var info = new FileInfo(path);
        if (info.Length > 60_000_000) throw new ToolException("PDF is too large to read (over 60 MB).");
        var bytes = File.ReadAllBytes(path);
        var text = Encoding.Latin1.GetString(bytes);
        if (!text.StartsWith("%PDF", StringComparison.Ordinal) && !text[..Math.Min(1024, text.Length)].Contains("%PDF")) throw new ToolException("This is not a valid PDF file.");

        var doc = new Doc();
        ParseObjects(doc, text, bytes);
        if (Regex.IsMatch(text, @"/Encrypt\s*(\d+\s+\d+\s+R|<<)")) throw new ToolException("This PDF is password-protected. Ask the user for an unprotected copy.");

        var pages = FindPages(doc);
        pageCount = pages.Count;
        var sb = new StringBuilder();
        int n = 0;
        foreach (var (page, inheritedRes) in pages)
        {
            if (++n > maxPages) { sb.Append($"\n[…stopped after {maxPages} pages of {pages.Count}]"); break; }
            var content = new StringBuilder();
            var res = Dict(doc, page.GetValueOrDefault("Resources")) ?? inheritedRes;
            var raw = page.GetValueOrDefault("Contents");
            IEnumerable<object?> refs = raw switch
            {
                List<object?> l => l,
                PRef r when doc.Objs.TryGetValue(r.Num, out var po) && po.Value is List<object?> l2 => l2,
                _ => [raw]
            };
            foreach (var item in refs)
                if (item is PRef r2 && doc.Objs.TryGetValue(r2.Num, out var o2) && Decode(doc, o2) is { } d)
                    content.Append(Encoding.Latin1.GetString(d)).Append('\n');
            var pageText = new StringBuilder();
            Interpret(doc, content.ToString(), res, pageText, 0);
            sb.Append($"\n--- Page {n} ---\n").Append(Regex.Replace(pageText.ToString().Trim(), @"\n{3,}", "\n\n"));
        }
        hadUnreadable = doc.Unreadable;
        return sb.ToString().Trim();
    }

    // ═════════ object parsing ═════════

    private static readonly Regex ObjStart = new(@"(?<![0-9])(\d{1,8})\s+(\d{1,5})\s+obj\b", RegexOptions.Compiled);

    private static void ParseObjects(Doc doc, string s, byte[] bytes)
    {
        var starts = ObjStart.Matches(s);
        foreach (Match m in starts)
        {
            int num = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int p = m.Index + m.Length;
            try
            {
                var value = ParseValue(s, ref p);
                var obj = new PObj { Value = value };
                SkipWs(s, ref p);
                if (value is PDict d && string.CompareOrdinal(s, p, "stream", 0, 6) == 0)
                {
                    p += 6;
                    if (p < s.Length && s[p] == '\r') p++;
                    if (p < s.Length && s[p] == '\n') p++;
                    int end = -1;
                    if (d.TryGetValue("Length", out var lenObj) && lenObj is double len && len >= 0 && p + (long)len <= s.Length)
                    {
                        int e = p + (int)len; int q = e;
                        while (q < s.Length && (s[q] is '\r' or '\n' or ' ')) q++;
                        if (string.CompareOrdinal(s, q, "endstream", 0, 9) == 0) end = e;
                    }
                    if (end < 0)
                    {
                        end = s.IndexOf("endstream", p, StringComparison.Ordinal);
                        if (end < 0) continue;
                        while (end > p && s[end - 1] is '\r' or '\n') end--;
                    }
                    obj.Stream = bytes.AsSpan(p, end - p).ToArray();
                }
                doc.Objs[num] = obj;
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or ArgumentException or InvalidOperationException) { }
        }

        // Compressed object streams hold many small objects (pages, fonts…) in modern PDFs.
        foreach (var (num, o) in doc.Objs.ToList())
        {
            if (o.Value is not PDict d || !(d.GetValueOrDefault("Type") is PName { V: "ObjStm" })) continue;
            var data = Decode(doc, o);
            if (data == null) continue;
            var t = Encoding.Latin1.GetString(data);
            int count = (int)(d.GetValueOrDefault("N") as double? ?? 0), first = (int)(d.GetValueOrDefault("First") as double? ?? 0);
            int hp = 0;
            var pairs = new List<(int num, int off)>();
            for (int i = 0; i < count; i++)
            {
                SkipWs(t, ref hp);
                var a = ReadInt(t, ref hp); var b = ReadInt(t, ref hp);
                if (a < 0 || b < 0) break;
                pairs.Add((a, b));
            }
            foreach (var (onum, off) in pairs)
            {
                try
                {
                    int q = first + off;
                    if (!doc.Objs.ContainsKey(onum)) doc.Objs[onum] = new PObj { Value = ParseValue(t, ref q) };
                }
                catch (Exception e) when (e is FormatException or IndexOutOfRangeException or ArgumentException) { }
            }
        }
    }

    private static int ReadInt(string s, ref int p)
    {
        SkipWs(s, ref p);
        int st = p;
        while (p < s.Length && char.IsDigit(s[p])) p++;
        return p > st && int.TryParse(s.AsSpan(st, p - st), out var v) ? v : -1;
    }

    private static bool IsWs(char c) => c is '\0' or '\t' or '\n' or '\f' or '\r' or ' ';
    private static bool IsDelim(char c) => c is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

    private static void SkipWs(string s, ref int p)
    {
        while (p < s.Length)
        {
            if (IsWs(s[p])) p++;
            else if (s[p] == '%') { while (p < s.Length && s[p] is not ('\n' or '\r')) p++; }
            else break;
        }
    }

    private static object? ParseValue(string s, ref int p, int depth = 0)
    {
        if (depth > 40) throw new FormatException("too deep");
        SkipWs(s, ref p);
        if (p >= s.Length) throw new FormatException("eof");
        char c = s[p];
        if (c == '<' && p + 1 < s.Length && s[p + 1] == '<')
        {
            p += 2;
            var d = new PDict();
            while (true)
            {
                SkipWs(s, ref p);
                if (p + 1 < s.Length && s[p] == '>' && s[p + 1] == '>') { p += 2; return d; }
                if (p >= s.Length || s[p] != '/') throw new FormatException("bad dict");
                var key = ReadName(s, ref p);
                d[key] = ParseValue(s, ref p, depth + 1);
            }
        }
        if (c == '[')
        {
            p++;
            var l = new List<object?>();
            while (true)
            {
                SkipWs(s, ref p);
                if (p >= s.Length) throw new FormatException("bad array");
                if (s[p] == ']') { p++; return l; }
                l.Add(ParseValue(s, ref p, depth + 1));
            }
        }
        if (c == '/') return new PName(ReadName(s, ref p));
        if (c == '(') return ReadLiteral(s, ref p);
        if (c == '<') return ReadHex(s, ref p);
        // number, reference or keyword
        int st = p;
        while (p < s.Length && !IsWs(s[p]) && !IsDelim(s[p])) p++;
        var tok = s.Substring(st, p - st);
        if (tok.Length == 0) { p++; throw new FormatException("bad token"); }
        if (tok is "true") return true;
        if (tok is "false") return false;
        if (tok is "null") return null;
        if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
        {
            if (tok.All(char.IsDigit))
            {
                int save = p;
                SkipWs(s, ref p);
                int st2 = p;
                while (p < s.Length && char.IsDigit(s[p])) p++;
                if (p > st2)
                {
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == 'R' && (p + 1 >= s.Length || IsWs(s[p + 1]) || IsDelim(s[p + 1]))) { p++; return new PRef((int)num); }
                }
                p = save;
            }
            return num;
        }
        return new PName("?" + tok); // unknown keyword (endobj, stream …)
    }

    private static string ReadName(string s, ref int p)
    {
        p++; // '/'
        var sb = new StringBuilder();
        while (p < s.Length && !IsWs(s[p]) && !IsDelim(s[p]))
        {
            if (s[p] == '#' && p + 2 < s.Length && Uri.IsHexDigit(s[p + 1]) && Uri.IsHexDigit(s[p + 2])) { sb.Append((char)Convert.ToInt32(s.Substring(p + 1, 2), 16)); p += 3; }
            else sb.Append(s[p++]);
        }
        return sb.ToString();
    }

    private static PStr ReadLiteral(string s, ref int p)
    {
        p++; // '('
        var b = new List<byte>(); int depth = 1;
        while (p < s.Length)
        {
            char c = s[p++];
            if (c == '\\' && p < s.Length)
            {
                char n = s[p++];
                switch (n)
                {
                    case 'n': b.Add(10); break;
                    case 'r': b.Add(13); break;
                    case 't': b.Add(9); break;
                    case 'b': b.Add(8); break;
                    case 'f': b.Add(12); break;
                    case '\r': if (p < s.Length && s[p] == '\n') p++; break;
                    case '\n': break;
                    case >= '0' and <= '7':
                        int v = n - '0';
                        for (int i = 0; i < 2 && p < s.Length && s[p] is >= '0' and <= '7'; i++) v = v * 8 + (s[p++] - '0');
                        b.Add((byte)v);
                        break;
                    default: b.Add((byte)n); break;
                }
            }
            else if (c == '(') { depth++; b.Add((byte)c); }
            else if (c == ')') { if (--depth == 0) return new PStr(b.ToArray()); b.Add((byte)c); }
            else b.Add((byte)c);
        }
        throw new FormatException("unterminated string");
    }

    private static PStr ReadHex(string s, ref int p)
    {
        p++; // '<'
        var h = new StringBuilder();
        while (p < s.Length && s[p] != '>') { if (Uri.IsHexDigit(s[p])) h.Append(s[p]); p++; }
        p++;
        if (h.Length % 2 == 1) h.Append('0');
        var b = new byte[h.Length / 2];
        for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.ToString(i * 2, 2), 16);
        return new PStr(b);
    }

    // ═════════ helpers ═════════

    private static object? Resolve(Doc doc, object? v)
    {
        for (int i = 0; i < 20 && v is PRef r; i++)
        {
            if (!doc.Objs.TryGetValue(r.Num, out var o)) return null;
            v = o.Value;
            if (v is not PRef) return v;
        }
        return v;
    }

    private static PDict? Dict(Doc doc, object? v) => Resolve(doc, v) as PDict;

    private static byte[]? Decode(Doc doc, PObj o)
    {
        if (o.Decoded) return o.Data;
        o.Decoded = true;
        if (o.Stream == null || o.Value is not PDict d) return null;
        var filter = Resolve(doc, d.GetValueOrDefault("Filter"));
        var names = filter switch { PName n => [n.V], List<object?> l => l.Select(x => (Resolve(doc, x) as PName)?.V ?? "").ToList(), _ => new List<string>() };
        var data = o.Stream;
        foreach (var f in names)
        {
            if (f is "FlateDecode" or "Fl")
            {
                try
                {
                    using var ms = new MemoryStream(data);
                    using var z = new ZLibStream(ms, CompressionMode.Decompress);
                    using var outp = new MemoryStream();
                    z.CopyTo(outp);
                    data = outp.ToArray();
                }
                catch (InvalidDataException) { return o.Data = null; }
            }
            else if (f is "ASCII85Decode" or "A85") { data = Ascii85(data); if (data.Length == 0) return o.Data = null; }
            else if (f is "ASCIIHexDecode" or "AHx") data = AsciiHex(data);
            else return o.Data = null; // image or rare filter; not text
        }
        return o.Data = data;
    }

    private static byte[] Ascii85(byte[] src)
    {
        var o = new List<byte>(); var grp = new uint[5]; int n = 0;
        for (int i = 0; i < src.Length; i++)
        {
            byte c = src[i];
            if (c == '~') break;
            if (IsWs((char)c)) continue;
            if (c == 'z' && n == 0) { o.AddRange(new byte[4]); continue; }
            if (c < '!' || c > 'u') continue;
            grp[n++] = (uint)(c - '!');
            if (n == 5)
            {
                uint v = 0; foreach (var g in grp) v = v * 85 + g;
                o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v);
                n = 0;
            }
        }
        if (n > 1)
        {
            for (int i = n; i < 5; i++) grp[i] = 84;
            uint v = 0; foreach (var g in grp) v = v * 85 + g;
            var b = new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            o.AddRange(b.Take(n - 1));
        }
        return o.ToArray();
    }

    private static byte[] AsciiHex(byte[] src)
    {
        var h = new StringBuilder();
        foreach (var c in src) { if (c == '>') break; if (Uri.IsHexDigit((char)c)) h.Append((char)c); }
        if (h.Length % 2 == 1) h.Append('0');
        var b = new byte[h.Length / 2];
        for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.ToString(i * 2, 2), 16);
        return b;
    }

    // ═════════ pages ═════════

    private static List<(PDict page, PDict? res)> FindPages(Doc doc)
    {
        var result = new List<(PDict, PDict?)>();
        var seen = new HashSet<object>();
        void Walk(object? node, PDict? res, int depth)
        {
            if (depth > 30 || Resolve(doc, node) is not PDict d || !seen.Add(d)) return;
            var r = Dict(doc, d.GetValueOrDefault("Resources")) ?? res;
            if (Resolve(doc, d.GetValueOrDefault("Kids")) is List<object?> kids) { foreach (var k in kids) Walk(k, r, depth + 1); }
            else result.Add((d, r));
        }
        var catalog = doc.Objs.Values.Select(o => o.Value).OfType<PDict>().FirstOrDefault(d => d.GetValueOrDefault("Type") is PName { V: "Catalog" });
        if (catalog != null) Walk(catalog.GetValueOrDefault("Pages"), null, 0);
        if (result.Count == 0) // damaged file: take every page object in file order
            foreach (var (_, o) in doc.Objs.OrderBy(k => k.Key))
                if (o.Value is PDict d && d.GetValueOrDefault("Type") is PName { V: "Page" }) result.Add((d, Dict(doc, d.GetValueOrDefault("Resources"))));
        return result;
    }

    // ═════════ fonts ═════════

    private static Font GetFont(Doc doc, object? fontRef)
    {
        int key = fontRef is PRef r ? r.Num : -1;
        if (key >= 0 && doc.Fonts.TryGetValue(key, out var cached)) return cached;
        var f = new Font();
        if (Resolve(doc, fontRef) is PDict d)
        {
            var sub = (Resolve(doc, d.GetValueOrDefault("Subtype")) as PName)?.V;
            if (sub == "Type0") f.CodeBytes = 2;
            if (d.GetValueOrDefault("ToUnicode") is PRef tu && doc.Objs.TryGetValue(tu.Num, out var o) && Decode(doc, o) is { } data)
            {
                f.Map = ParseCMap(Encoding.Latin1.GetString(data), out var width);
                if (width > 0) f.CodeBytes = width;
            }
        }
        if (key >= 0) doc.Fonts[key] = f;
        return f;
    }

    private static Dictionary<int, string> ParseCMap(string t, out int codeBytes)
    {
        var map = new Dictionary<int, string>();
        codeBytes = 0;
        static string Utf16(string hex) { var b = new byte[hex.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16); return Encoding.BigEndianUnicode.GetString(b); }
        foreach (Match blk in Regex.Matches(t, @"beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(blk.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]*)>"))
            {
                if (codeBytes == 0) codeBytes = Math.Max(1, m.Groups[1].Length / 2);
                map[Convert.ToInt32(m.Groups[1].Value, 16)] = m.Groups[2].Length % 2 == 0 ? Utf16(m.Groups[2].Value) : "";
            }
        foreach (Match blk in Regex.Matches(t, @"beginbfrange(.*?)endbfrange", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(blk.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(\[[^\]]*\]|<[0-9A-Fa-f]*>)"))
            {
                if (codeBytes == 0) codeBytes = Math.Max(1, m.Groups[1].Length / 2);
                int lo = Convert.ToInt32(m.Groups[1].Value, 16), hi = Math.Min(Convert.ToInt32(m.Groups[2].Value, 16), lo + 65535);
                var dst = m.Groups[3].Value;
                if (dst.StartsWith('['))
                {
                    int i = lo;
                    foreach (Match h in Regex.Matches(dst, @"<([0-9A-Fa-f]*)>")) { if (i > hi) break; map[i++] = h.Groups[1].Length % 2 == 0 ? Utf16(h.Groups[1].Value) : ""; }
                }
                else
                {
                    var hex = dst.Trim('<', '>');
                    if (hex.Length < 2 || hex.Length % 2 == 1) continue;
                    var baseStr = Utf16(hex);
                    for (int c = lo; c <= hi; c++)
                    {
                        var chars = baseStr.ToCharArray();
                        chars[^1] = (char)(chars[^1] + (c - lo));
                        map[c] = new string(chars);
                    }
                }
            }
        return map;
    }

    // ═════════ content stream ═════════

    private static void Interpret(Doc doc, string s, PDict? res, StringBuilder outp, int depth)
    {
        var fonts = Dict(doc, res?.GetValueOrDefault("Font"));
        var xobjs = Dict(doc, res?.GetValueOrDefault("XObject"));
        Font? font = null;
        var stack = new List<object?>();
        double lastY = double.NaN;
        int p = 0;

        void Show(object? str)
        {
            if (str is not PStr ps) return;
            var b = ps.Bytes;
            if (font?.Map != null)
            {
                int w = Math.Max(1, font.CodeBytes);
                for (int i = 0; i + w <= b.Length; i += w)
                {
                    int code = 0; for (int k = 0; k < w; k++) code = (code << 8) | b[i + k];
                    if (font.Map.TryGetValue(code, out var u)) outp.Append(u); else if (w == 1 && code >= 32) outp.Append((char)code);
                }
            }
            else if (font is { CodeBytes: 2 }) doc.Unreadable = true; // CID font without a map
            else foreach (var x in b) if (x >= 32 || x is 9) outp.Append((char)x);
        }
        void NewLine() { if (outp.Length > 0 && outp[^1] != '\n') outp.Append('\n'); }
        void Space() { if (outp.Length > 0 && !char.IsWhiteSpace(outp[^1])) outp.Append(' '); }
        double Num(int fromEnd) => stack.Count >= fromEnd && stack[^fromEnd] is double dv ? dv : 0;

        while (true)
        {
            SkipWs(s, ref p);
            if (p >= s.Length) break;
            char c = s[p];
            if (c is '(' or '<' or '[' or '/' || char.IsDigit(c) || c is '-' or '+' or '.')
            {
                if (c == '<' && p + 1 < s.Length && s[p + 1] == '<') { try { stack.Add(ParseValue(s, ref p)); } catch (FormatException) { p++; } continue; }
                try { stack.Add(ParseValue(s, ref p)); }
                catch (FormatException) { p++; }
                if (stack.Count > 200) stack.RemoveAt(0);
                continue;
            }
            int st = p;
            while (p < s.Length && !IsWs(s[p]) && !IsDelim(s[p])) p++;
            if (p == st) { p++; continue; }
            var op = s[st..p];
            switch (op)
            {
                case "BT": NewLine(); lastY = double.NaN; break;
                case "Tf":
                    if (stack.Count >= 2 && stack[^2] is PName fn && fonts != null && fonts.TryGetValue(fn.V, out var fref)) font = GetFont(doc, fref);
                    break;
                case "Td" or "TD":
                    if (Math.Abs(Num(1)) > 0.01) NewLine(); else if (Num(2) > 0.01) Space();
                    break;
                case "Tm":
                    {
                        double y = Num(1);
                        if (!double.IsNaN(lastY) && Math.Abs(y - lastY) > 1.0) NewLine(); else if (!double.IsNaN(lastY)) Space();
                        lastY = y;
                        break;
                    }
                case "T*": NewLine(); break;
                case "Tj": Show(stack.Count > 0 ? stack[^1] : null); break;
                case "'" or "\"": NewLine(); Show(stack.Count > 0 ? stack[^1] : null); break;
                case "TJ":
                    if (stack.Count > 0 && stack[^1] is List<object?> arr)
                        foreach (var it in arr) { if (it is PStr) Show(it); else if (it is double kern && kern < -250) Space(); }
                    break;
                case "BI":
                    {
                        int e = s.IndexOf("EI", p, StringComparison.Ordinal);
                        p = e < 0 ? s.Length : e + 2;
                        break;
                    }
                case "Do":
                    if (depth < 3 && stack.Count > 0 && stack[^1] is PName xn && xobjs != null && xobjs.TryGetValue(xn.V, out var xref)
                        && xref is PRef xr && doc.Objs.TryGetValue(xr.Num, out var xo) && xo.Value is PDict xd
                        && xd.GetValueOrDefault("Subtype") is PName { V: "Form" } && Decode(doc, xo) is { } fd)
                    {
                        Interpret(doc, Encoding.Latin1.GetString(fd), Dict(doc, xd.GetValueOrDefault("Resources")) ?? res, outp, depth + 1);
                        NewLine();
                    }
                    break;
            }
            stack.Clear();
        }
    }
}
