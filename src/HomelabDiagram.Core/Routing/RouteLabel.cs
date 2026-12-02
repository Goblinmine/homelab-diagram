using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// A link's label moved by hand along its line (<see cref="Link.LabelAt"/>): the fraction of the drawn route's length
/// from its start, so it stays at that share of the line when the route changes. Never in a card: from there it moves along
/// the line to the nearest place where it is clear of them.
/// </summary>
public static class RouteLabel
{
    public const double Size = 11.5;

    public static double Length(IReadOnlyList<Pt> pts)
    {
        var len = 0.0;
        for (var i = 0; i < pts.Count - 1; i++) len += Math.Abs(pts[i + 1].X - pts[i].X) + Math.Abs(pts[i + 1].Y - pts[i].Y);
        return len;
    }

    /// <summary>The point <paramref name="s"/> px along the route, and the stretch it is on.</summary>
    public static (Pt Point, int Stretch) At(IReadOnlyList<Pt> pts, double s)
    {
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var len = Math.Abs(pts[i + 1].X - pts[i].X) + Math.Abs(pts[i + 1].Y - pts[i].Y);
            if (s <= len || i == pts.Count - 2)
            {
                var f = len < 0.001 ? 0 : Math.Clamp(s / len, 0, 1);
                return (new Pt(pts[i].X + (pts[i + 1].X - pts[i].X) * f, pts[i].Y + (pts[i + 1].Y - pts[i].Y) * f), i);
            }
            s -= len;
        }
        return (pts[0], 0);
    }

    /// <summary>How far along the route (0–1) the point of it nearest to <paramref name="p"/> is.</summary>
    public static double Fraction(IReadOnlyList<Pt> pts, Pt p)
    {
        var total = Length(pts);
        if (total < 0.001) return 0.5;
        var (best, bestAt, along) = (double.MaxValue, 0.0, 0.0);
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (a, b) = (pts[i], pts[i + 1]);
            var len = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
            var t = len < 0.001 ? 0 : Math.Clamp(((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) / (len * len), 0, 1);
            var (x, y) = (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            var d = (x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y);
            if (d < best) (best, bestAt) = (d, along + t * len);
            along += len;
        }
        return bestAt / total;
    }

    /// <summary>
    /// Where a label <paramref name="width"/> px wide goes for <paramref name="at"/> (0–1): on a level stretch across the line
    /// (with its knock-out), beside an upright one (right of it, else left); the nearest such place along the line that covers
    /// none of the <paramref name="cards"/>. <paramref name="line"/>: the line's width.
    /// </summary>
    public static LabelSpot Spot(IReadOnlyList<Pt> pts, double at, double width, double line, IReadOnlyList<Rect> cards)
    {
        var total = Length(pts);
        var target = Math.Clamp(at, 0, 1) * total;
        LabelSpot? first = null;
        for (var d = 0.0; d <= total; d += 4)
            foreach (var s in d == 0 ? [target] : new[] { target - d, target + d })
            {
                if (s < 0 || s > total) continue;
                var (p, i) = At(pts, s);
                var upright = Math.Abs(pts[i].X - pts[i + 1].X) < 0.5 && Math.Abs(pts[i].Y - pts[i + 1].Y) > 0.5;
                IEnumerable<(LabelSpot Spot, Rect Box)> spots = upright
                    ? [(new LabelSpot(p.X + line / 2 + 6, p.Y + 4, "start"), new Rect(p.X + line / 2 + 6, p.Y - 9.5, width, 19.5)),
                       (new LabelSpot(p.X - line / 2 - 6, p.Y + 4, "end"), new Rect(p.X - line / 2 - 6 - width, p.Y - 9.5, width, 19.5))]
                    : [(new LabelSpot(p.X, p.Y + 4, "middle"), new Rect(p.X - width / 2, p.Y - 9.5, width, 19.5))];
                foreach (var (spot, box) in spots)
                {
                    first ??= spot;
                    if (!cards.Any(r => r.Intersects(box))) return spot;
                }
            }
        return first ?? new LabelSpot(pts[0].X, pts[0].Y + 4, "middle");
    }

    /// <summary>
    /// A link with its label where <see cref="Link.LabelAt"/> puts it (unchanged when that isn't set, or for a bond's
    /// cables, whose label goes with the ring): clear of the <paramref name="cards"/>, the ones its ends sit inside left out.
    /// </summary>
    public static RoutedLink Place(RenderContext ctx, RoutedLink rc, IEnumerable<(string Id, Rect Rect)> cards)
    {
        if (rc.Link.LabelAt is not { } at || rc.Bond is not null || rc.InBond || rc.Points.Count < 2) return rc;
        if (ctx.LinkLabel(rc.Link) is not { } text || string.IsNullOrWhiteSpace(text)) return rc;
        var nested = new[] { rc.A, rc.B }.Where(e => e.CardId != e.NodeId).Select(e => e.CardId).ToHashSet();
        var blockers = cards.Where(c => !nested.Contains(c.Id)).Select(c => c.Rect).ToList();
        var spot = Spot(rc.Points, at, Draw.LabelWidth(ctx, text, Size), LinkRenderer.LookOf(ctx, rc.Link).Width, blockers);
        return rc with { Label = spot, LabelPlaced = true };
    }
}
