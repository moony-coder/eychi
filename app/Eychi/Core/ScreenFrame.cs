// Ported from DeskDive src/frame.rs (FrameSignature, FrameGate) at commit 0baa3fe. Modified for Eychi.
// MIT, see third_party/DeskDive-LICENSE-MIT.
namespace Eychi.Services;

/// <summary>A small grayscale signature of one screenshot and the desktop region it shows, to notice that nothing changed.</summary>
public sealed class ScreenFrame
{
    public const int GridWidth = 256, GridHeight = 160;

    private readonly (int X, int Y, int W, int H) _view;
    private readonly byte[] _luma;

    private ScreenFrame((int X, int Y, int W, int H) view, byte[] luma) { _view = view; _luma = luma; }

    /// <summary>The desktop region the picture shows.</summary>
    public (int X, int Y, int W, int H) View => _view;

    /// <summary>A blinking caret or a new minute on the clock changes only a few cells.</summary>
    public const int NoiseCells = 6, NearCells = 12;

    /// <summary>True when nothing changed close to the given desktop points and only a few cells changed anywhere else.</summary>
    public bool BarelyChanged(ScreenFrame after, params (double X, double Y)[] points)
    {
        if (_view != after._view || _view.W <= 0 || _view.H <= 0) return false;
        int changed = 0;
        for (int i = 0; i < _luma.Length; i++)
        {
            if (_luma[i] == after._luma[i]) continue;
            int gx = i % GridWidth, gy = i / GridWidth;
            foreach (var p in points)
                if (Math.Abs(gx - (p.X - _view.X) * GridWidth / _view.W) <= NearCells && Math.Abs(gy - (p.Y - _view.Y) * GridHeight / _view.H) <= NearCells) return false;
            if (++changed > NoiseCells) return false;
        }
        return true;
    }

    /// <summary>Same region and every grid cell equal.</summary>
    public bool SameAs(ScreenFrame? other) => other != null && _view == other._view && _luma.AsSpan().SequenceEqual(other._luma);

    private static (int Start, int End) Bin(int i, int count, int size)
    {
        int start = (int)((long)i * size / count);
        return (start, Math.Max((int)((long)(i + 1) * size / count), start + 1));
    }

    /// <summary>Averages all pixels of a 24-bit BGR picture into the grid. "view" is the desktop region the picture shows.</summary>
    public static ScreenFrame FromBgr24(ReadOnlySpan<byte> pixels, int width, int height, int stride, (int X, int Y, int W, int H) view)
    {
        var luma = new byte[GridWidth * GridHeight];
        if (width > 0 && height > 0)
        {
            Span<long> sums = stackalloc long[GridWidth];
            for (int gy = 0; gy < GridHeight; gy++)
            {
                var (y0, y1) = Bin(gy, GridHeight, height);
                sums.Clear();
                for (int y = y0; y < y1; y++)
                {
                    var row = pixels.Slice(y * stride, width * 3);
                    for (int gx = 0; gx < GridWidth; gx++)
                    {
                        var (x0, x1) = Bin(gx, GridWidth, width);
                        long b = 0, g = 0, r = 0;
                        for (int x = x0; x < x1; x++) { b += row[x * 3]; g += row[x * 3 + 1]; r += row[x * 3 + 2]; }
                        sums[gx] += 77 * r + 150 * g + 29 * b;
                    }
                }
                for (int gx = 0; gx < GridWidth; gx++)
                {
                    var (x0, x1) = Bin(gx, GridWidth, width);
                    long count = (long)(x1 - x0) * (y1 - y0);
                    luma[gy * GridWidth + gx] = (byte)((sums[gx] + 128 * count) / (256 * count));
                }
            }
        }
        return new ScreenFrame(view, luma);
    }
}
