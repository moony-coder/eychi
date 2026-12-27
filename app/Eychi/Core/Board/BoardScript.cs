using System.Collections.Immutable;
using System.Globalization;
using System.Text;
namespace Eychi.Services;

/// <summary>
/// The drawing language: ONE command per line, so each line is drawn the moment the AI has written it (no waiting for the whole answer,
/// no half-finished JSON). The AI says WHAT ("a right triangle, legs 3 and 4"); this code computes WHERE and HOW, so the figure is always
/// mathematically correct. A line that is not understood changes nothing.
/// </summary>
public static class BoardScript
{
    public const int MaxObjects = 60;
    private const double Left = 60, Top = 130, RightEdge = 1540, BottomEdge = 800; // above: title; below: caption
    private static readonly HashSet<string> Colors = new(StringComparer.Ordinal) { "ink", "red", "blue", "green", "orange", "purple" };

    public const string Help = """
        title "Text"
        triangle ID right a=3 b=4        (right angle at C; side a is opposite vertex A; omit numbers to label a,b,c)
        triangle ID sides a=5 b=6 c=7
        triangle ID equilateral s=4
        polygon ID n=6
        circle ID r=5
        rect ID w=6 h=4
        axes ID x=-5..5 y=-5..5
        plot AXES_ID "2x+1" color=blue
        point AXES_ID x=1 y=3 "A"
        diagram ID kind=flow|timeline|cycle|map|molecule "A|B|C"
        layers ID "Inner|Middle|Outer"    (concentric rings: Earth layers, atom shells, cell, atmosphere)
        compass ID                        (geography compass rose: N, S, E, W)
        match ID "word1=meaning1|word2=meaning2"  (language matching exercise)
        blank ID "Sentence with ___" words="a|b|c" (fill-in-the-blank exercise)
        box ID "Text" right_of=ID         (or below=ID, or neither; for diagrams and processes)
        arrow FROM_ID TO_ID "optional label"
        text ID "Text or formula"
        label ID PART "Text"              (PART: a b c = sides, A B C = vertices, r = radius)
        highlight ID PART                 (PART optional; only one highlight at a time)
        color ID red                      (ink red blue green orange purple)
        erase ID
        page                              (fresh sheet)
        clear
        say "Short caption for the class"
        """;

    public static BoardState Apply(BoardState state, string line)
    {
        var (words, quoted, args) = Tokens(line);
        if (words.Count == 0) return state;
        string verb = words[0].ToLowerInvariant();
        string Word(int i) => i < words.Count ? words[i] : "";
        double Num(string key, double fallback = 0) =>
            args.TryGetValue(key, out var v) && double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && Math.Abs(d) <= 1e6 ? d : fallback;
        string text = quoted.Count > 0 ? quoted[0] : "";

        switch (verb)
        {
            case "title": return state with { Title = Cut(text, 80) };
            case "say": return state with { Caption = Cut(text, 160) };
            case "clear": return BoardState.Empty with { Page = state.Page };
            case "page": return state.Objects.Count == 0 ? state : BoardState.Empty with { Page = state.Page + 1 };
            case "erase": return Erase(state, Word(1));
            case "highlight": return Highlight(state, Word(1), Word(2));
            case "color": return Recolor(state, Word(1), Word(2).ToLowerInvariant());
            case "label": return Relabel(state, Word(1), Word(2), Cut(text, 40));
            case "plot": return Plot(state, Word(1), text, args.GetValueOrDefault("color", "blue"));
            case "point": return Point(state, Word(1), Num("x", double.NaN), Num("y", double.NaN), Cut(text, 20));
        }

        string id = Word(1);
        if (id.Length is 0 or > 24) return state;
        if (verb == "diagram") return Diagram(state, id, args.GetValueOrDefault("kind", "flow"), text);
        if (verb == "layers") return Layers(state, id, text);
        if (verb == "compass") return Compass(state, id);
        if (verb == "match") return MatchExercise(state, id, text);
        if (verb == "blank") return BlankExercise(state, id, text, args.GetValueOrDefault("words"));
        if (verb == "arrow") return Arrow(state, id, Word(2), Cut(text, 40));
        if (state.Find(id) != null) state = Erase(state, id); // drawing the same id again replaces it
        if (state.Objects.Count >= MaxObjects) return state;

        return verb switch
        {
            "triangle" => Triangle(state, id, Word(2).ToLowerInvariant(), Num),
            "polygon" => Regular(state, id, (int)Math.Clamp(Num("n", 5), 3, 12)),
            "circle" => Circle(state, id, Num("r")),
            "rect" => Rectangle(state, id, Num("w"), Num("h")),
            "axes" => Axes(state, id, Span(args.GetValueOrDefault("x"), -5, 5), Span(args.GetValueOrDefault("y"), -5, 5)),
            "box" => TextBox(state, id, Cut(text, 60), args.GetValueOrDefault("right_of"), args.GetValueOrDefault("below")),
            "text" => Free(state, id, Cut(text, 100)),
            _ => state
        };
    }

    public static BoardState ApplyAll(BoardState state, string script)
    {
        foreach (var line in script.Split('\n')) state = Apply(state, line);
        return state;
    }

    // ───────────── shapes ─────────────

    private static BoardState Triangle(BoardState s, string id, string type, Func<string, double, double> num)
    {
        double a = num("a", 0), b = num("b", 0), c = num("c", 0);
        Pt A, B, C; string info;
        bool right = type == "right";
        if (right)
        {
            bool given = a > 0 && b > 0;
            double la = given ? a : 4, lb = given ? b : 3;
            C = new(0, 0); B = new(la, 0); A = new(0, -lb);
            if (given) c = Math.Sqrt(a * a + b * b);
            info = given ? $"right triangle a={F(a)} b={F(b)} c={F(c)}" : "right triangle a b c";
        }
        else
        {
            if (type == "equilateral") a = b = c = num("s", 0);
            bool given = a > 0 && b > 0 && c > 0;
            if (given && (a + b <= c || a + c <= b || b + c <= a)) return s; // no such triangle exists: draw nothing rather than something false
            double la = given ? a : type == "equilateral" ? 4 : 5, lb = given ? b : type == "equilateral" ? 4 : 4.3, lc = given ? c : type == "equilateral" ? 4 : 6;
            A = new(0, 0); B = new(lc, 0);
            double x = (lb * lb + lc * lc - la * la) / (2 * lc);
            C = new(x, -Math.Sqrt(Math.Max(0, lb * lb - x * x)));
            info = given ? $"triangle a={F(a)} b={F(b)} c={F(c)}" : "triangle a b c";
        }

        var pts = Fit([A, B, C], 460, 320);
        (A, B, C) = (pts[0], pts[1], pts[2]);
        var centre = (A + B + C) * (1.0 / 3);
        var prims = new List<Prim>
        {
            Line("a", B, C), Line("b", C, A), Line("c", A, B),
            Vertex("A", A, centre), Vertex("B", B, centre), Vertex("C", C, centre),
            Side("a", B, C, centre, Name(a, "a")), Side("b", C, A, centre, Name(b, "b")), Side("c", A, B, centre, Name(c, "c")),
        };
        if (right)
        {
            var u = (A - C).Unit * 30; var v = (B - C).Unit * 30;
            prims.Add(Line("C", C + u, C + u + v, C + v) with { Width = 3 });
        }
        return Place(s, new BoardObject(id, "triangle", default, prims.ToImmutableList(), info), 90);
    }

    private static BoardState Regular(BoardState s, string id, int n)
    {
        var pts = Enumerable.Range(0, n + 1).Select(i => new Pt(Math.Cos(-Math.PI / 2 + i * 2 * Math.PI / n), Math.Sin(-Math.PI / 2 + i * 2 * Math.PI / n)) * 150).ToArray();
        return Place(s, new BoardObject(id, "polygon", default, [Line("", pts)], $"regular polygon n={n}"), 40);
    }

    private static BoardState Circle(BoardState s, string id, double r)
    {
        const double R = 150;
        var ring = Enumerable.Range(0, 97).Select(i => new Pt(Math.Cos(i * Math.PI / 48), Math.Sin(i * Math.PI / 48)) * R).ToArray();
        var prims = ImmutableList.Create(Line("", ring), Line("r", new Pt(0, 0), new Pt(R, 0)) with { Width = 3 },
            Label("r", new Pt(R / 2, -24), r > 0 ? "r = " + F(r) : "r"), Label("O", new Pt(-22, 22), "O"));
        return Place(s, new BoardObject(id, "circle", default, prims, r > 0 ? "circle r=" + F(r) : "circle"), 40);
    }

    private static BoardState Rectangle(BoardState s, string id, double w, double h)
    {
        bool given = w > 0 && h > 0;
        var pts = Fit([new(0, 0), new(given ? w : 6, 0), new(given ? w : 6, given ? h : 4), new(0, given ? h : 4)], 420, 300);
        var prims = ImmutableList.Create(Line("", pts[0], pts[1], pts[2], pts[3], pts[0]),
            Label("a", (pts[0] + pts[1]) * 0.5 + new Pt(0, -28), given ? F(w) : "a"),
            Label("b", (pts[1] + pts[2]) * 0.5 + new Pt(42, 0), given ? F(h) : "b"));
        return Place(s, new BoardObject(id, "rect", default, prims, given ? $"rectangle {F(w)} x {F(h)}" : "rectangle a x b"), 60);
    }

    private static BoardState Axes(BoardState s, string id, (double, double) x, (double, double) y)
    {
        const double W = 560, H = 520;
        var (x0, x1) = x; var (y0, y1) = y;
        Pt At(double px, double py) => new((px - x0) / (x1 - x0) * W, H - (py - y0) / (y1 - y0) * H);
        double ax = Math.Clamp(0, x0, x1), ay = Math.Clamp(0, y0, y1);
        var prims = new List<Prim>
        {
            Line("x", At(x0, ay), At(x1, ay)) with { Width = 3 }, Line("y", At(ax, y0), At(ax, y1)) with { Width = 3 },
            Line("x", At(x1, ay) + new Pt(-14, -8), At(x1, ay), At(x1, ay) + new Pt(-14, 8)) with { Width = 3 },
            Line("y", At(ax, y1) + new Pt(-8, 14), At(ax, y1), At(ax, y1) + new Pt(8, 14)) with { Width = 3 },
            Label("x", At(x1, ay) + new Pt(22, 0), "x"), Label("y", At(ax, y1) + new Pt(0, -22), "y"),
        };
        double sx = Step(x1 - x0), sy = Step(y1 - y0);
        for (double t = Math.Ceiling(x0 / sx) * sx; t <= x1 + 1e-9; t += sx)
            if (Math.Abs(t) > 1e-9) { prims.Add(Line("", At(t, ay) + new Pt(0, -6), At(t, ay) + new Pt(0, 6)) with { Width = 2 }); prims.Add(Label("", At(t, ay) + new Pt(0, 24), F(t)) with { Size = 20 }); }
        for (double t = Math.Ceiling(y0 / sy) * sy; t <= y1 + 1e-9; t += sy)
            if (Math.Abs(t) > 1e-9) { prims.Add(Line("", At(ax, t) + new Pt(-6, 0), At(ax, t) + new Pt(6, 0)) with { Width = 2 }); prims.Add(Label("", At(ax, t) + new Pt(-28, 0), F(t)) with { Size = 20 }); }
        var o = new BoardObject(id, "axes", default, prims.ToImmutableList(), $"axes x {F(x0)}..{F(x1)} y {F(y0)}..{F(y1)}") { Range = (x0, x1, y0, y1) };
        var spot = Place(s, o with { Prims = o.Prims.Add(Label("legend", new Pt(W + 240, 0), " ")) }, 50); // keeps room for the formulas
        return spot;
    }

    private static BoardState Plot(BoardState s, string axesId, string formula, string color)
    {
        if (s.Find(axesId) is not { Range: { } r } o || MathExpr.Compile(formula) is not { } f) return s;
        var (origin, w, h) = Frame(o);
        var prims = o.Prims;
        int n = prims.Count(p => p.Part.StartsWith("plot", StringComparison.Ordinal) && p.Text != null) + 1;
        var part = "plot" + n;
        var run = new List<Pt>(); bool drawn = false;
        void Flush() { if (run.Count > 1) { prims = prims.Add(new Prim(part, run.ToImmutableArray(), null, Pick(color, "blue"), 4)); drawn = true; } run.Clear(); }
        for (int i = 0; i <= 600; i++)
        {
            double x = r.X0 + (r.X1 - r.X0) * i / 600, y = f(x);
            if (!double.IsFinite(y) || y < r.Y0 || y > r.Y1) { Flush(); continue; } // outside the picture, or a gap such as 1/x at 0
            run.Add(origin + new Pt((x - r.X0) / (r.X1 - r.X0) * w, h - (y - r.Y0) / (r.Y1 - r.Y0) * h));
        }
        Flush();
        if (!drawn) return s;
        var shown = formula.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase) ? formula.Trim() : "y = " + formula.Trim();
        prims = prims.Add(Label(part, origin + new Pt(w + 120, 30 + 40 * (n - 1)), Cut(shown.Replace("^2", "²").Replace("^3", "³"), 24)) with { Color = Pick(color, "blue") });
        return Replace(s, o, o with { Prims = prims, Info = o.Info + ", " + part + " " + shown });
    }

    private static BoardState Point(BoardState s, string axesId, double x, double y, string name)
    {
        if (s.Find(axesId) is not { Range: { } r } o || double.IsNaN(x) || double.IsNaN(y) || x < r.X0 || x > r.X1 || y < r.Y0 || y > r.Y1) return s;
        var (origin, w, h) = Frame(o);
        var p = origin + new Pt((x - r.X0) / (r.X1 - r.X0) * w, h - (y - r.Y0) / (r.Y1 - r.Y0) * h);
        var dot = Enumerable.Range(0, 25).Select(i => p + new Pt(Math.Cos(i * Math.PI / 12), Math.Sin(i * Math.PI / 12)) * 5).ToArray();
        var text = $"{name}({F(x)}; {F(y)})";
        return Replace(s, o, o with
        {
            Prims = o.Prims.Add(Line(name, dot) with { Color = "red", Width = 6 }).Add(Label(name, p + new Pt(62, 18), text) with { Color = "red", Size = 24 }),
            Info = o.Info + ", point " + text
        });
    }

    private static (Pt origin, double w, double h) Frame(BoardObject o)
    {
        var x = o.Prims.First(p => p.Part == "x" && p.Text == null);
        var y = o.Prims.First(p => p.Part == "y" && p.Text == null);
        return (new Pt(x.Points[0].X, y.Points[1].Y), x.Points[1].X - x.Points[0].X, y.Points[0].Y - y.Points[1].Y);
    }

    // ───────────── diagrams and text ─────────────

    private static BoardState TextBox(BoardState s, string id, string text, string? rightOf, string? below)
    {
        if (text.Length == 0) return s;
        double w = Math.Clamp(text.Length * 17 + 60, 180, 460), h = 90;
        var prims = ImmutableList.Create(Line("", new Pt(0, 0), new Pt(w, 0), new Pt(w, h), new Pt(0, h), new Pt(0, 0)), Label("", new Pt(w / 2, h / 2), text) with { Size = w >= 460 && text.Length > 24 ? 22 : 28 });
        var o = new BoardObject(id, "box", default, prims, $"box \"{text}\"");
        Pt? wish = rightOf != null && s.Find(rightOf) is { } l ? new Pt(l.Area.Right + 130, l.Area.Centre.Y - h / 2)
                 : below != null && s.Find(below) is { } u ? new Pt(u.Area.Centre.X - w / 2, u.Area.Bottom + 90) : null;
        return Place(s, o, 40, wish);
    }

    private static BoardState Free(BoardState s, string id, string text)
    {
        if (text.Length == 0) return s;
        double w = Math.Min(text.Length * 19 + 20, 900);
        return Place(s, new BoardObject(id, "text", default, [Label("", new Pt(w / 2, 24), text) with { Size = 36 }], $"text \"{text}\""), 30);
    }

    private static BoardState Arrow(BoardState s, string from, string to, string label)
    {
        if (s.Find(from) is not { } a || s.Find(to) is not { } b || a == b) return s;
        var d = (b.Area.Centre - a.Area.Centre).Unit;
        Pt Edge(Box box, Pt dir) => box.Centre + dir * Math.Min(box.W / 2 / Math.Max(Math.Abs(dir.X), 1e-6), box.H / 2 / Math.Max(Math.Abs(dir.Y), 1e-6));
        Pt start = Edge(a.Area, d) + d * 8, end = Edge(b.Area, d * -1) - d * 8, side = new(-d.Y, d.X);
        var prims = ImmutableList.Create(Line("", start, end), Line("", end - d * 20 + side * 11, end, end - d * 20 - side * 11));
        if (label.Length > 0) prims = prims.Add(Label("", (start + end) * 0.5 + side * -26, label) with { Size = 24 });
        var id = from + ">" + to;
        var arrow = new BoardObject(id, "arrow", default, prims, $"arrow {from} -> {to} {label}".TrimEnd()) { Link = (from, to) };
        var rest = s.Objects.RemoveAll(o => o.Id == id);
        return rest.Count >= MaxObjects ? s : s with { Objects = rest.Add(arrow) };
    }

    /// <summary>A whole-sheet diagram for any subject: flow or timeline (left to right), cycle (a ring), map (first item in the middle).</summary>
    private static BoardState Diagram(BoardState s, string id, string kind, string text)
    {
        var items = text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(kind is "cycle" or "map" or "molecule" ? 7 : 5).ToArray();
        if (items.Length < 2) return s;
        if (s.Objects.Count > 0) s = BoardState.Empty with { Page = s.Page + 1, Title = s.Title };
        double cx = (Left + RightEdge) / 2.0, cy = (Top + BottomEdge) / 2.0, rx = (RightEdge - Left) / 2.0 - 180, ry = (BottomEdge - Top) / 2.0 - 60;
        bool map = kind is "map" or "molecule", ring = map || kind == "cycle";
        for (int i = 0; i < items.Length; i++)
        {
            var node = id + (i + 1);
            s = TextBox(s, node, Cut(items[i], 18), null, null);
            if (s.Find(node) is not { } o) continue;
            double angle = -Math.PI / 2 + 2 * Math.PI * (map ? i - 1 : i) / (items.Length - (map ? 1 : 0));
            var at = map && i == 0 ? new Pt(cx, cy)
                : ring ? new Pt(cx + rx * Math.Cos(angle), cy + ry * Math.Sin(angle))
                : new Pt(Left + 150 + i * (RightEdge - Left - 300.0) / (items.Length - 1), cy + (i % 2 == 0 ? -80 : 80));
            var box = new Box(at.X - o.Area.W / 2, at.Y - o.Area.H / 2, o.Area.W, o.Area.H);
            var shift = new Pt(box.X - o.Area.X, box.Y - o.Area.Y);
            s = Replace(s, o, o with { Area = box, Prims = o.Prims.Select(p => p with { Points = p.Points.Select(q => q + shift).ToImmutableArray() }).ToImmutableList() });
        }
        for (int i = 1; i < items.Length; i++)
        {
            s = Arrow(s, id + (map ? 1 : i), id + (i + 1), "");
            // a chemical bond is a plain line: drop the arrow head
            if (kind == "molecule" && s.Find(id + "1>" + id + (i + 1)) is { } bond) s = Replace(s, bond, bond with { Prims = bond.Prims.RemoveAt(1) });
        }
        return kind == "cycle" ? Arrow(s, id + items.Length, id + "1", "") : s;
    }

    /// <summary>Concentric labeled rings from inside out (Earth layers, atmosphere, atom shells, cell).</summary>
    private static BoardState Layers(BoardState s, string id, string text)
    {
        var items = text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(6).ToArray();
        if (items.Length < 2) return s;
        if (s.Objects.Count > 0) s = BoardState.Empty with { Page = s.Page + 1, Title = s.Title };
        double cx = (Left + RightEdge) / 2.0 - 160, cy = (Top + BottomEdge) / 2.0;
        double maxR = Math.Min((RightEdge - Left) / 2.0 - 260, (BottomEdge - Top) / 2.0 - 30);
        string[] palette = ["red", "orange", "green", "blue", "purple", "ink"];
        var prims = new List<Prim>();
        for (int i = items.Length - 1; i >= 0; i--)
        {
            double r = maxR * (i + 1) / items.Length;
            var ring = Enumerable.Range(0, 97).Select(k => new Pt(cx + Math.Cos(k * Math.PI / 48) * r, cy + Math.Sin(k * Math.PI / 48) * r)).ToArray();
            var color = palette[i % palette.Length];
            prims.Add(Line($"l{i + 1}", ring) with { Color = color, Width = 5 });
            var labelPt = new Pt(cx + maxR + 220, cy - (items.Length - 1) * 28 + (items.Length - 1 - i) * 56);
            var anchor = new Pt(cx + r, cy);
            prims.Add(Line($"l{i + 1}", anchor, new Pt(cx + maxR + 120, labelPt.Y)) with { Color = color, Width = 2 });
            prims.Add(Label($"l{i + 1}", labelPt, Cut($"{i + 1}. {items[i]}", 28)) with { Color = color, Size = 26 });
        }
        return s with { Objects = s.Objects.Add(new BoardObject(id, "layers", new Box(Left, Top, RightEdge - Left, BottomEdge - Top), prims.ToImmutableList(), $"layers {string.Join(" | ", items)}")) };
    }

    /// <summary>Geography compass rose with cardinal directions.</summary>
    private static BoardState Compass(BoardState s, string id)
    {
        double R = s.Objects.Count == 0 ? 220 : 140; // alone on the board: large and centred
        var ring = Enumerable.Range(0, 97).Select(k => new Pt(Math.Cos(k * Math.PI / 48) * R, Math.Sin(k * Math.PI / 48) * R)).ToArray();
        var prims = ImmutableList.Create(
            Line("", ring) with { Width = 3 },
            Line("N", new Pt(0, 0), new Pt(0, -R)) with { Color = "red", Width = 5 },
            Line("N", new Pt(-12, -R + 24), new Pt(0, -R), new Pt(12, -R + 24)) with { Color = "red", Width = 4 },
            Line("S", new Pt(0, 0), new Pt(0, R)) with { Width = 4 },
            Line("E", new Pt(0, 0), new Pt(R, 0)) with { Width = 4 },
            Line("W", new Pt(0, 0), new Pt(-R, 0)) with { Width = 4 },
            Label("N", new Pt(0, -R - 28), "N (Shimol)") with { Color = "red", Size = 24 },
            Label("S", new Pt(0, R + 28), "S (Janub)") with { Size = 24 },
            Label("E", new Pt(R + 68, 0), "E (Sharq)") with { Size = 24 },
            Label("W", new Pt(-R - 64, 0), "W (G‘arb)") with { Size = 24 });
        if (s.Objects.Count > 0) return Place(s, new BoardObject(id, "compass", default, prims, "compass rose N/S/E/W"), 40);
        var centred = prims.Select(p => p with { Points = p.Points.Select(q => new Pt(q.X + 800, q.Y + 450)).ToImmutableArray() }).ToImmutableList();
        return s with { Objects = s.Objects.Add(new BoardObject(id, "compass", new Box(460, 190, 680, 520), centred, "compass rose N/S/E/W")) };
    }

    /// <summary>Two-column vocabulary/concept matching exercise: "left=right|left2=right2".</summary>
    private static BoardState MatchExercise(BoardState s, string id, string text)
    {
        var pairs = text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[0].Length > 0 && p[1].Length > 0)
            .Take(6).ToArray();
        if (pairs.Length < 2) return s;
        if (s.Objects.Count > 0) s = BoardState.Empty with { Page = s.Page + 1, Title = s.Title };
        double stepY = Math.Min(110, (BottomEdge - Top - 40) / pairs.Length);
        double startY = (Top + BottomEdge - stepY * (pairs.Length - 1)) / 2.0 - 40;
        double lx = Left + 120, rx = RightEdge - 560, bw = 420, bh = 74;
        for (int i = 0; i < pairs.Length; i++)
        {
            double y = startY + i * stepY;
            var leftId = $"{id}L{i + 1}";
            var rightId = $"{id}R{i + 1}";
            // Deterministically rotate the right column so answers are not directly opposite
            var rightText = pairs[(i + 1) % pairs.Length][1];
            char letter = (char)('A' + i);
            var lPrims = ImmutableList.Create(
                Line("", new Pt(lx, y), new Pt(lx + bw, y), new Pt(lx + bw, y + bh), new Pt(lx, y + bh), new Pt(lx, y)) with { Color = "blue" },
                Label("", new Pt(lx + bw / 2, y + bh / 2), Cut($"{i + 1}. {pairs[i][0]}", 26)) with { Size = 26 });
            var rPrims = ImmutableList.Create(
                Line("", new Pt(rx, y), new Pt(rx + bw, y), new Pt(rx + bw, y + bh), new Pt(rx, y + bh), new Pt(rx, y)) with { Color = "green" },
                Label("", new Pt(rx + bw / 2, y + bh / 2), Cut($"{letter}. {rightText}", 26)) with { Size = 26 });
            s = s with
            {
                Objects = s.Objects
                    .Add(new BoardObject(leftId, "box", new Box(lx, y, bw, bh), lPrims, $"match left {i + 1}: {pairs[i][0]}"))
                    .Add(new BoardObject(rightId, "box", new Box(rx, y, bw, bh), rPrims, $"match right {letter}: {rightText}"))
            };
        }
        return s;
    }

    /// <summary>Fill-in-the-blank language exercise with optional word bank.</summary>
    private static BoardState BlankExercise(BoardState s, string id, string sentence, string? words)
    {
        if (sentence.Length == 0) return s;
        if (s.Objects.Count > 0) s = BoardState.Empty with { Page = s.Page + 1, Title = s.Title };
        double cx = (Left + RightEdge) / 2.0, cy = (Top + BottomEdge) / 2.0 - 40;
        var prims = new List<Prim>
        {
            Line("", new Pt(Left + 60, cy - 80), new Pt(RightEdge - 60, cy - 80), new Pt(RightEdge - 60, cy + 80), new Pt(Left + 60, cy + 80), new Pt(Left + 60, cy - 80)) with { Color = "blue", Width = 4 },
            Label("q", new Pt(cx, cy), Cut(sentence, 70)) with { Size = sentence.Length > 42 ? 28 : 34 }
        };
        if (!string.IsNullOrWhiteSpace(words))
        {
            var bank = string.Join("   |   ", words.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(8));
            if (bank.Length > 0)
                prims.Add(Label("bank", new Pt(cx, cy + 145), "So‘zlar: " + Cut(bank, 80)) with { Color = "purple", Size = 28 });
        }
        return s with { Objects = s.Objects.Add(new BoardObject(id, "blank", new Box(Left + 60, cy - 80, RightEdge - Left - 120, 260), prims.ToImmutableList(), $"blank \"{Cut(sentence, 60)}\"")) };
    }

    // ───────────── changing what is there ─────────────

    private static BoardState Erase(BoardState s, string id)
    {
        if (s.Find(id) is not { } o) return s;
        return s with { Objects = s.Objects.RemoveAll(x => x == o || (x.Link is { } l && (l.From.Equals(o.Id, StringComparison.OrdinalIgnoreCase) || l.To.Equals(o.Id, StringComparison.OrdinalIgnoreCase)))) };
    }

    private static BoardState Highlight(BoardState s, string id, string part)
    {
        if (s.Find(id) is not { } target) return s;
        var list = s.Objects.Select(o => o with
        {
            Prims = o.Prims.Select(p => p with { Highlight = o == target && (part.Length == 0 || p.Part == part) }).ToImmutableList()
        }).ToImmutableList();
        return s with { Objects = list };
    }

    private static BoardState Recolor(BoardState s, string id, string color) =>
        s.Find(id) is { } o && Colors.Contains(color) ? Replace(s, o, o with { Prims = o.Prims.Select(p => p with { Color = color }).ToImmutableList() }) : s;

    private static BoardState Relabel(BoardState s, string id, string part, string text)
    {
        if (s.Find(id) is not { } o || text.Length == 0) return s;
        // parts are case-sensitive: "a" is a side, "A" is the vertex opposite it
        int i = o.Prims.FindIndex(p => p.Part == part && p.Text != null);
        return i < 0 ? s : Replace(s, o, o with { Prims = o.Prims.SetItem(i, o.Prims[i] with { Text = text }), Info = o.Info + $", {part}=\"{text}\"" });
    }

    private static BoardState Replace(BoardState s, BoardObject old, BoardObject now) => s with { Objects = s.Objects.Replace(old, now) };

    // ───────────── layout ─────────────

    /// <summary>Puts a shape drawn around (0,0) into free space: where asked if that is free, else the first gap, else a new sheet.</summary>
    private static BoardState Place(BoardState s, BoardObject o, double margin, Pt? wish = null)
    {
        var pts = o.Prims.SelectMany(p => p.Points).ToArray();
        double x0 = pts.Min(p => p.X) - margin / 2, y0 = pts.Min(p => p.Y) - margin / 2;
        double w = pts.Max(p => p.X) - x0 + margin / 2, h = pts.Max(p => p.Y) - y0 + margin / 2;
        bool Free(Box b) => b.X >= Left - 20 && b.Right <= RightEdge + 20 && b.Y >= Top - 20 && b.Bottom <= BottomEdge + 20 && !s.Objects.Any(x => x.Kind != "arrow" && x.Area.Overlaps(b));

        Box? spot = wish is { } at && Free(new Box(at.X, at.Y, w, h)) ? new Box(at.X, at.Y, w, h) : null;
        for (double y = Top; spot == null && y + h <= BottomEdge; y += 20)
            for (double x = Left; spot == null && x + w <= RightEdge; x += 20)
                if (Free(new Box(x, y, w, h))) spot = new Box(x, y, w, h);
        if (spot == null && s.Objects.Count > 0)
            return Place(BoardState.Empty with { Page = s.Page + 1, Title = s.Title }, o, margin);
        var box = spot ?? new Box(Left, Top, w, h);
        var shift = new Pt(box.X - x0, box.Y - y0);
        var moved = o with { Area = box, Prims = o.Prims.Select(p => p with { Points = p.Points.Select(q => q + shift).ToImmutableArray() }).ToImmutableList() };
        return s with { Objects = s.Objects.Add(moved) };
    }

    private static Pt[] Fit(Pt[] pts, double maxW, double maxH)
    {
        double w = pts.Max(p => p.X) - pts.Min(p => p.X), h = pts.Max(p => p.Y) - pts.Min(p => p.Y);
        double k = Math.Min(maxW / Math.Max(w, 1e-9), maxH / Math.Max(h, 1e-9));
        return pts.Select(p => p * k).ToArray();
    }

    // ───────────── small helpers ─────────────

    private static Prim Line(string part, params Pt[] pts) => new(part, pts.ToImmutableArray());
    private static Prim Label(string part, Pt at, string text) => new(part, [at], text);
    private static Prim Vertex(string name, Pt p, Pt centre) => Label(name, p + (p - centre).Unit * 30, name);
    private static Prim Side(string part, Pt p, Pt q, Pt centre, string text)
    {
        var mid = (p + q) * 0.5; var d = (q - p).Unit; var n = new Pt(-d.Y, d.X);
        if ((mid + n - centre).Length < (mid - n - centre).Length) n = n * -1; // always outside the figure
        return Label(part, mid + n * (20 + 16 * Math.Abs(n.X) + text.Length * 4 * Math.Abs(n.X)), text);
    }

    private static string Name(double v, string letter) => v > 0 ? (Math.Abs(v - Math.Round(v, 2)) < 1e-9 ? F(v) : "≈" + F(v)) : letter;
    private static string F(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
    private static string Pick(string color, string fallback) => Colors.Contains(color.ToLowerInvariant()) ? color.ToLowerInvariant() : fallback;
    private static double Step(double span) { double raw = span / 10, m = Math.Pow(10, Math.Floor(Math.Log10(raw))); return (raw / m <= 1 ? 1 : raw / m <= 2 ? 2 : raw / m <= 5 ? 5 : 10) * m; }

    private static (double, double) Span(string? text, double lo, double hi)
    {
        var p = text?.Split("..");
        return p is { Length: 2 } && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
               && b - a is > 0.001 and < 1e6 && Math.Abs(a) < 1e6 ? (a, b) : (lo, hi);
    }

    /// <summary>words, "quoted strings", and key=value arguments.</summary>
    private static (List<string> words, List<string> quoted, Dictionary<string, string> args) Tokens(string line)
    {
        var words = new List<string>(); var quoted = new List<string>(); var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length == 0) return;
            var t = sb.ToString(); sb.Clear();
            int eq = t.IndexOf('=');
            if (eq > 0) args[t[..eq]] = t[(eq + 1)..]; else words.Add(t);
        }
        if (line.Length > 400) return (words, quoted, args);
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                int end = line.IndexOf('"', i + 1);
                if (end < 0) return (new(), quoted, args); // a half line draws nothing
                var val = line[(i + 1)..end]; i = end;
                if (sb.Length > 1 && sb[^1] == '=') { args[sb.ToString()[..^1]] = val; sb.Clear(); }
                else quoted.Add(val);
            }
            else if (char.IsWhiteSpace(line[i])) Flush();
            else sb.Append(line[i]);
        }
        Flush();
        return (words, quoted, args);
    }
}
