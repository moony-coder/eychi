using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>The accessibility tree of one frame, exactly as Chrome's Accessibility.getFullAXTree returns it ("nodes" array).</summary>
public sealed record AxFrame(string Url, JsonElement Nodes);

/// <summary>
/// Turns Chrome's accessibility tree into the short text the AI reads: one line per control, in page order, with the page's headings and
/// visible text between them:
///
///     [1400] button "Search"
///     [812] textbox "City" = "Zurich" focused
///     ## Results
///     Three rooms found.
///
/// The number in [ ] is Chrome's own node id (backendNodeId). It stays the same while the page lives, so an old number can never silently
/// point at a different button (it fails with "Node unavailable" instead). Idea and format: browser-use (MIT), see docs/THIRD-PARTY.md.
/// </summary>
public sealed class AxSnapshot
{
    public List<string> Lines { get; } = new();
    /// <summary>Every numbered control of this snapshot: id -> (role as shown, name).</summary>
    public Dictionary<long, (string Role, string Name)> Ids { get; } = new();

    // Things a person can operate. Everything else is only walked through (its text and children still count).
    private static readonly HashSet<string> Controls = new(StringComparer.Ordinal)
    {
        "button", "link", "textbox", "searchbox", "combobox", "listbox", "option", "checkbox", "radio", "switch", "slider", "spinbutton",
        "tab", "menuitem", "menuitemcheckbox", "menuitemradio", "treeitem"
    };
    // Text inside these is one line; text across two of them is not joined.
    private static readonly HashSet<string> Blocks = new(StringComparer.Ordinal) { "paragraph", "listitem", "row", "LabelText" };
    private static readonly HashSet<string> Cells = new(StringComparer.Ordinal) { "cell", "gridcell", "columnheader", "rowheader" };
    private static readonly HashSet<string> NativeInputs = new(StringComparer.Ordinal) { "Date", "DateTime", "InputTime" };
    private const int MaxDepth = 400;

    private static readonly JsonSerializerOptions Quoter = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Quote(string s) => JsonSerializer.Serialize(s, Quoter);
    private static readonly Regex WhiteSpace = new(@"[ \t\n\r\f\uFEFF]+", RegexOptions.Compiled);
    private static readonly Regex AnySpace = new(@"[\s\uFEFF]+", RegexOptions.Compiled);

    /// <summary>Text as the page shows it: runs of whitespace become one space.</summary>
    public static string Norm(string? s) => WhiteSpace.Replace(s ?? "", " ").Trim();
    /// <summary>For matching only, never shown: one space between words, lower case.</summary>
    public static string Fold(string s) => AnySpace.Replace(s, " ").ToLowerInvariant();
    public static string Clip(string s, int n) => s.Length > n ? s[..n] + "…" : s;

    // ---- reading Chrome's AXValue shapes ({"type":..,"value":..}) ----
    private static string Str(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => v.ToString(),
        _ => ""
    };
    private static string AxVal(JsonElement n, string field) =>
        n.TryGetProperty(field, out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty("value", out var v) ? Str(v) : "";
    private static string? Prop(JsonElement n, string name)
    {
        if (n.TryGetProperty("properties", out var ps) && ps.ValueKind == JsonValueKind.Array)
            foreach (var p in ps.EnumerateArray())
                if (p.TryGetProperty("name", out var pn) && pn.GetString() == name)
                    return p.TryGetProperty("value", out var pv) && pv.ValueKind == JsonValueKind.Object && pv.TryGetProperty("value", out var v) ? Str(v) : "";
        return null;
    }
    private static bool PropTrue(JsonElement n, string name) => Prop(n, name) == "true";
    private static long BackendId(JsonElement n) => n.TryGetProperty("backendDOMNodeId", out var b) && b.TryGetInt64(out var l) ? l : 0;
    private static string[] Kids(JsonElement n) =>
        n.TryGetProperty("childIds", out var c) && c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : [];

    /// <param name="visibleFolded">All text the page really shows (folded). Text the tree mentions but the page hides is dropped. Null = no filter.</param>
    /// <param name="previous">The ids of the last snapshot: ids not in it get a * (new since the last look).</param>
    public static AxSnapshot Build(IReadOnlyList<AxFrame> frames, string? visibleFolded, IReadOnlyDictionary<long, (string Role, string Name)>? previous,
        IEnumerable<(long Id, string Name)>? hiddenFiles = null)
    {
        var snap = new AxSnapshot();
        var b = new Builder(snap, visibleFolded, previous);
        foreach (var f in frames) b.Frame(f);
        // Styled uploaders hide their <input type=file>, which drops it from the tree; its id still works for uploads.
        if (hiddenFiles != null)
        {
            var extra = new List<string>();
            foreach (var (id, name) in hiddenFiles)
            {
                if (snap.Ids.ContainsKey(id)) continue;
                snap.Ids[id] = ("file", name);
                extra.Add($"[{id}] file {Quote(name)} (hidden)");
            }
            snap.Lines.InsertRange(0, extra);
        }
        return snap;
    }

    /// <summary>Cuts to about <paramref name="max"/> characters. Keeps the top and the last fifth: a dialog's Done / Submit is usually its last line.</summary>
    public static string Fit(IReadOnlyList<string> lines, int max)
    {
        static int Count(IReadOnlyList<string> src, double budget)
        {
            long size = 0;
            for (int i = 0; i < src.Count; i++) { size += src[i].Length + 1; if (size > budget) return i; }
            return src.Count;
        }
        if (Count(lines, max) >= lines.Count) return string.Join("\n", lines);
        int head = Count(lines, max * 0.8);
        int tail = Count(lines.Reverse().ToArray(), max * 0.2);
        if (head + tail > lines.Count) tail = lines.Count - head;
        var body = new List<string>(lines.Take(head))
        {
            $"... {lines.Count - head - tail} more lines cut here (call web_page_read with a bigger max_chars, or web_page_text)"
        };
        body.AddRange(lines.Skip(lines.Count - tail));
        return string.Join("\n", body);
    }

    /// <summary>One control line for a single node of a partial tree (used to show a control's new state right after an action), or null.</summary>
    public static string? Describe(JsonElement nodes, long backendId)
    {
        var byId = Index(nodes);
        foreach (var n in nodes.EnumerateArray())
        {
            if (BackendId(n) != backendId || (n.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True)) continue;
            var line = ControlLine(n, byId, backendId, null, out _, out _);
            if (line != null) return line.TrimStart('*');
        }
        return null;
    }

    /// <summary>Role and name of one node of a partial tree, or null.</summary>
    public static (string Role, string Name)? RoleAndName(JsonElement nodes, long backendId)
    {
        foreach (var n in nodes.EnumerateArray())
            if (BackendId(n) == backendId) return (AxVal(n, "role"), Norm(AxVal(n, "name")));
        return null;
    }

    /// <summary>For "the target is covered": names the element on top, or the nearest named parent / dialog of it ("[88] dialog \"Cookies\"").</summary>
    public static string? Blocker(JsonElement nodes, long hit)
    {
        var byId = Index(nodes);
        JsonElement? top = null;
        foreach (var n in nodes.EnumerateArray()) if (BackendId(n) == hit) { top = n; break; }
        if (top == null) return null;
        string TextOf(JsonElement x)
        {
            var nm = Norm(AxVal(x, "name"));
            if (nm.Length > 0) return nm;
            foreach (var k in Kids(x)) if (byId.TryGetValue(k, out var c) && AxVal(c, "role") == "StaticText") return Norm(AxVal(c, "name"));
            return "";
        }
        JsonElement? cur = top;
        while (cur != null)
        {
            var x = cur.Value;
            var role = AxVal(x, "role");
            bool ignored = x.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True;
            if (role == "RootWebArea" || (!ignored && (Norm(AxVal(x, "name")).Length > 0 || role.Contains("dialog", StringComparison.Ordinal)))) break;
            cur = x.TryGetProperty("parentId", out var pid) && pid.GetString() is { } ps && byId.TryGetValue(ps, out var parent) ? parent : null;
        }
        if (cur == null || AxVal(cur.Value, "role") == "RootWebArea") cur = top;
        var f = cur.Value;
        if (TextOf(f).Length == 0)
        {
            // a nameless backdrop: name what it holds (the dialog or popup on it)
            foreach (var k in Kids(f))
            {
                if (!byId.TryGetValue(k, out var c)) continue;
                var cr = AxVal(c, "role");
                if (BackendId(c) != 0 && (cr.Contains("dialog", StringComparison.Ordinal) || TextOf(c).Length > 0)) { f = c; break; }
            }
        }
        return $"[{BackendId(f)}] {AxVal(f, "role")} {Quote(Clip(TextOf(f), 60))}";
    }

    private static Dictionary<string, JsonElement> Index(JsonElement nodes)
    {
        var d = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var n in nodes.EnumerateArray())
            if (n.TryGetProperty("nodeId", out var id) && id.GetString() is { } s) d[s] = n;
        return d;
    }

    /// <summary>The line of one control, or null when this node is not something to operate.</summary>
    private static string? ControlLine(JsonElement n, Dictionary<string, JsonElement> byId, long id, IReadOnlyDictionary<long, (string, string)>? previous,
        out string shown, out string name)
    {
        var role = AxVal(n, "role");
        name = Norm(AxVal(n, "name"));
        shown = role;
        var value = Norm(AxVal(n, "value"));
        bool focusable = PropTrue(n, "focusable") && role != "RootWebArea" && (name.Length > 0 || value.Length > 0 || Prop(n, "editable") is { Length: > 0 });
        if (id == 0 || !(Controls.Contains(role) || focusable)) return null;

        var checkedState = Prop(n, "checked");
        var expanded = Prop(n, "expanded");
        var states = new List<string>();
        if (checkedState != null) states.Add(checkedState == "false" ? "unchecked" : checkedState == "mixed" ? "mixed" : "checked");
        if (expanded != null) states.Add(expanded == "true" ? "expanded" : "collapsed");
        if (PropTrue(n, "selected")) states.Add("selected");
        // Chrome flags aria-disabled too, but only native disabled stops input, and those are never focusable.
        if (PropTrue(n, "disabled") && !PropTrue(n, "focusable")) states.Add("disabled");
        if (PropTrue(n, "focused")) states.Add("focused");
        if (PropTrue(n, "required")) states.Add("required");
        if (Prop(n, "invalid") is { } inv && inv != "false") states.Add("invalid");

        // A native <select> keeps its options in a popup child: summarise them instead of listing each.
        JsonElement? popup = null;
        foreach (var k in Kids(n))
            if (byId.TryGetValue(k, out var c) && AxVal(c, "role") == "MenuListPopup") { popup = c; break; }
        var options = new List<string>();
        void Collect(JsonElement c)
        {
            if (AxVal(c, "role") == "option") { options.Add(Norm(AxVal(c, "name"))); return; }
            foreach (var k in Kids(c)) if (byId.TryGetValue(k, out var cc)) Collect(cc);
        }
        if (popup != null) Collect(popup.Value);

        shown = popup != null ? "select"
            : role == "button" && value.Length > 0 ? "file"
            : role == "generic" && Prop(n, "editable") is { Length: > 0 } ? "textbox"
            : role;

        var sb = new StringBuilder();
        if (previous != null && !previous.ContainsKey(id)) sb.Append('*');
        sb.Append('[').Append(id).Append("] ").Append(shown);
        if (name.Length > 0) sb.Append(' ').Append(Quote(Clip(name, 150)));
        if (value.Length > 0 && shown != "file") sb.Append(" = ").Append(Quote(Clip(value, 100)));
        if (role == "link" && Prop(n, "url") is { Length: > 0 } href) sb.Append(" -> ").Append(ShortUrl(href));
        if (states.Count > 0) sb.Append(' ').Append(string.Join(' ', states));
        if (options.Count > 0)
            sb.Append("  options: ").Append(string.Join(" | ", options.Take(5))).Append(options.Count > 5 ? $" | … {options.Count - 5} more" : "");
        return sb.ToString();
    }

    private static string ShortUrl(string u)
    {
        if (u.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)) return "(script)";
        return Clip(u, 80);
    }

    private sealed class Builder(AxSnapshot snap, string? visible, IReadOnlyDictionary<long, (string Role, string Name)>? previous)
    {
        private readonly List<string> _text = new();
        private Dictionary<string, JsonElement> _by = new();

        private void Flush()
        {
            while (_text.Count > 0 && _text[^1] == "|") _text.RemoveAt(_text.Count - 1);
            if (_text.Count > 0) { snap.Lines.Add(string.Join(' ', _text)); _text.Clear(); }
        }

        public void Frame(AxFrame f)
        {
            if (f.Nodes.ValueKind != JsonValueKind.Array) return;
            _by = Index(f.Nodes);
            int start = snap.Lines.Count;
            var root = f.Nodes.GetArrayLength() > 0 ? f.Nodes[0] : (JsonElement?)null;
            Walk(root, "", 0);
            Flush();
            if (f.Url.Length > 0 && snap.Lines.Count > start) snap.Lines.Insert(start, $"--- frame {f.Url} ---");
        }

        private void WalkKids(JsonElement n, string inside, int depth)
        {
            foreach (var k in Kids(n)) if (_by.TryGetValue(k, out var c)) Walk(c, inside, depth + 1);
        }

        private void Walk(JsonElement? nOpt, string inside, int depth)
        {
            if (nOpt is null || depth > MaxDepth) return;
            var n = nOpt.Value;
            var role = AxVal(n, "role");
            var name = Norm(AxVal(n, "name"));
            if (n.TryGetProperty("ignored", out var ig) && ig.ValueKind == JsonValueKind.True) { WalkKids(n, inside, depth); return; }

            if (role == "StaticText")
            {
                var t = Fold(name);
                if (t.Length > 0 && !inside.Contains(t, StringComparison.Ordinal) && (visible is null || visible.Contains(t, StringComparison.Ordinal))) _text.Add(name);
                return;
            }
            if (role == "heading" && name.Length > 0)
            {
                Flush();
                snap.Lines.Add("## " + name);
                WalkKids(n, Fold(name), depth);
                return;
            }

            long id = BackendId(n);
            var line = ControlLine(n, _by, id, previous, out var shown, out _);
            if (line == null)
            {
                if (!Blocks.Contains(role))
                {
                    WalkKids(n, inside, depth);
                    // table cells of one row stay on one line, separated by |
                    if (Cells.Contains(role) && _text.Count > 0 && _text[^1] != "|") _text.Add("|");
                    return;
                }
                Flush();
                WalkKids(n, inside, depth);
                Flush();
                return;
            }

            Flush();
            if (name.Length > 0 && snap.Lines.Count > 0 && snap.Lines[^1].Equals(name, StringComparison.OrdinalIgnoreCase)) snap.Lines.RemoveAt(snap.Lines.Count - 1); // its label, printed as its name
            snap.Ids[id] = (shown, name);
            snap.Lines.Add(line);
            bool popup = shown == "select";
            if (popup || NativeInputs.Contains(role)) return; // their children are the browser's own widget parts
            var value = Norm(AxVal(n, "value"));
            // Only what the line showed counts as said: a card link's text past the clipped name still prints.
            WalkKids(n, Fold($"{inside} {Clip(name, 150)} {value}"), depth);
            Flush();
        }
    }
}
