namespace Eychi.Services;

/// <summary>A part of a window that scrolls, as Windows reports it.</summary>
public sealed record ScrollBox(double X, double Y, double W, double H);

/// <summary>Which scrolling part is "the list"? Not simply the biggest: a tall sidebar must not beat the content next to it.</summary>
public static class ScrollPick
{
    /// <summary>Indexes of the boxes, best first. A box reported twice (a list and its wrapper) is kept once.</summary>
    public static List<int> Rank(IReadOnlyList<ScrollBox> boxes, ScrollBox window)
    {
        double Score(ScrollBox b)
        {
            double score = b.W * b.H;
            if (window.W <= 0 || window.H <= 0) return score;
            bool atSide = b.X - window.X < window.W * 0.08 || window.X + window.W - (b.X + b.W) < window.W * 0.08;
            if (b.W < window.W * 0.35 && atSide) score *= 0.2;  // navigation sidebar
            if (b.H < window.H * 0.25) score *= 0.3;            // a strip: tabs, suggestions
            return score;
        }
        var kept = new List<int>();
        foreach (var i in Enumerable.Range(0, boxes.Count).OrderByDescending(i => Score(boxes[i])).ThenBy(i => boxes[i].Y).ThenBy(i => boxes[i].X))
            if (!kept.Any(k => Near(boxes[k], boxes[i]))) kept.Add(i);
        return kept;
    }

    private static bool Near(ScrollBox a, ScrollBox b) =>
        Math.Abs(a.X - b.X) < 12 && Math.Abs(a.Y - b.Y) < 12 && Math.Abs(a.W - b.W) < 24 && Math.Abs(a.H - b.H) < 24;
}
