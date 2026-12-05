using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Where a service or hardware tile dragged within its device's list goes. The tiles are laid out in list order, row by row
/// (in one column: one below the other).
/// </summary>
public static class TileDrop
{
    /// <summary>
    /// The place for a tile dropped at <paramref name="p"/>: before the tile at <c>Index</c> (0…count; count = after the last),
    /// beside the tile nearest to the pointer, and the marker line in the gap there (<c>A</c> → <c>B</c>: across a column of
    /// tiles, upright between tiles side by side). Null when the pointer is more than <paramref name="reach"/> away from them.
    /// </summary>
    /// <param name="tiles">The tiles' rectangles, in list order.</param>
    public static (int Index, Pt A, Pt B)? At(IReadOnlyList<Rect> tiles, Pt p, double reach)
    {
        if (tiles.Count == 0 || !tiles.Aggregate(Rect.Union).Inflate(reach).Contains(p)) return null;
        var best = 0;
        var (bestD, bestC) = (double.MaxValue, double.MaxValue);
        for (var i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            var (dx, dy) = (Math.Max(0, Math.Max(t.X - p.X, p.X - t.Right)), Math.Max(0, Math.Max(t.Y - p.Y, p.Y - t.Bottom)));
            var d = dx * dx + dy * dy;
            // in a gap, the tile whose middle is nearer
            var c = (t.Cx - p.X) * (t.Cx - p.X) + (t.Cy - p.Y) * (t.Cy - p.Y);
            if (d < bestD - 0.01 || (Math.Abs(d - bestD) <= 0.01 && c < bestC)) (best, bestD, bestC) = (i, d, c);
        }
        var near = tiles[best];
        var column = tiles.All(t => Math.Abs(t.X - tiles[0].X) < 0.5);
        if (column)
        {
            var gap = tiles.Count > 1 ? Math.Max(0, tiles[1].Y - tiles[0].Bottom) : 6;
            var below = p.Y > near.Cy;
            var y = below ? near.Bottom + gap / 2 : near.Y - gap / 2;
            return (best + (below ? 1 : 0), new Pt(near.X, y), new Pt(near.Right, y));
        }
        var hgap = Math.Max(0, tiles[1].X - tiles[0].Right);
        var right = p.X > near.Cx;
        var x = right ? near.Right + hgap / 2 : near.X - hgap / 2;
        return (best + (right ? 1 : 0), new Pt(x, near.Y), new Pt(x, near.Bottom));
    }
}
