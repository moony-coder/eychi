using System.Collections.Immutable;
namespace Eychi.Services;

// The board is plain data: polylines and texts on a 1600 x 900 sheet. Immutable on purpose - a preview is just another copy of the state,
// so a wrong guess is thrown away without touching what the class already sees, and undo is "show the previous state".

public readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public Pt Unit => Length < 1e-9 ? new(0, 0) : this * (1 / Length);
    // Avoid compiler-generated PrintMembers recursing into Unit (causes StackOverflowException in BoardWindow.Draw).
    public override string ToString() => $"{X:0.##},{Y:0.##}";
}

public readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public Pt Centre => new(X + W / 2, Y + H / 2);
    public bool Overlaps(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

/// <summary>A polyline (<see cref="Text"/> null) or a text centred on the first point.</summary>
public sealed record Prim(string Part, ImmutableArray<Pt> Points, string? Text = null, string Color = "ink", double Width = 4, double Size = 30, bool Highlight = false);

public sealed record BoardObject(string Id, string Kind, Box Area, ImmutableList<Prim> Prims, string Info)
{
    /// <summary>For axes: the visible range, so plots and points land where the maths says.</summary>
    public (double X0, double X1, double Y0, double Y1)? Range { get; init; }
    /// <summary>For arrows: what they connect, so erasing a box erases its arrows.</summary>
    public (string From, string To)? Link { get; init; }
}

public sealed record BoardState(ImmutableList<BoardObject> Objects, string Title, string Caption, int Page)
{
    public const double Width = 1600, Height = 900;
    public static readonly BoardState Empty = new(ImmutableList<BoardObject>.Empty, "", "", 1);

    public BoardObject? Find(string id) => Objects.FirstOrDefault(o => o.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the AI is told is on the board (short: it is paid for on every sentence).</summary>
    public string Summary()
    {
        var lines = Objects.TakeLast(20).Select(o => o.Id + ": " + o.Info).ToList();
        if (Title.Length > 0) lines.Insert(0, "title: " + Title);
        return lines.Count == 0 ? "(empty)" : string.Join("\n", lines);
    }
}

/// <summary>The committed board with undo and redo.</summary>
public sealed class BoardHistory
{
    private const int Depth = 100;
    private readonly List<BoardState> _undo = new(), _redo = new();
    public BoardState Current { get; private set; } = BoardState.Empty;

    public void Push(BoardState next)
    {
        if (ReferenceEquals(next, Current) || next == Current) return;
        _undo.Add(Current);
        if (_undo.Count > Depth) _undo.RemoveAt(0);
        _redo.Clear();
        Current = next;
    }

    public bool Undo() => Move(_undo, _redo);
    public bool Redo() => Move(_redo, _undo);

    private bool Move(List<BoardState> from, List<BoardState> to)
    {
        if (from.Count == 0) return false;
        to.Add(Current);
        Current = from[^1];
        from.RemoveAt(from.Count - 1);
        return true;
    }
}
