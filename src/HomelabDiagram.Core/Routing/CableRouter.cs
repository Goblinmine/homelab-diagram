using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>An end of a routed cable: where it touches the node and whether it enters from above.</summary>
public readonly record struct CableEnd(Pt Point, bool FromAbove, bool OnRow, string NodeId);

public sealed record RoutedCable(Cable Cable, IReadOnlyList<Pt> Points, CableEnd A, CableEnd B)
{
    /// <summary>Index of the horizontal "channel" segment the user can drag (-1 = none).</summary>
    public int ChannelSegment
    {
        get
        {
            for (var i = 0; i < Points.Count - 1; i++)
                if (Math.Abs(Points[i].Y - Points[i + 1].Y) < 0.5 && Math.Abs(Points[i].X - Points[i + 1].X) > 0.5)
                    return i;
            return -1;
        }
    }
}

/// <summary>
/// Orthogonal routing: out of the port, one horizontal channel, into the other port. Cables leaving the same
/// node through the same gap get separate lanes, ordered so they nest instead of crossing. Manual waypoints win.
/// </summary>
public static class CableRouter
{
    private const double FirstLane = 22, LaneGap = 20, UGap = 28;

    private sealed class Pending
    {
        public required Cable Cable;
        public required CableEnd Upper, Lower;   // for "down" routes: upper exits at the bottom, lower is entered from the top
        public required bool Swapped;            // upper is the cable's B end
        public required bool U;                  // both ends exit at the top (nodes side by side)
        public double Channel;
    }

    public static List<RoutedCable> Route(Project p, IReadOnlyDictionary<string, NodeLayout> layouts)
    {
        var pending = new List<Pending>();
        foreach (var c in p.Cables)
        {
            if (!TryAnchor(layouts, c.A, out var la, out var pa) || !TryAnchor(layouts, c.B, out var lb, out var pb)) continue;
            var aTop = new CableEnd(la.Abs(pa.Top), true, pa.OnRow, c.A.Node);
            var aBot = new CableEnd(la.Abs(pa.Bottom), false, pa.OnRow, c.A.Node);
            var bTop = new CableEnd(lb.Abs(pb.Top), true, pb.OnRow, c.B.Node);
            var bBot = new CableEnd(lb.Abs(pb.Bottom), false, pb.OnRow, c.B.Node);
            if (ReferenceEquals(la, lb))
                pending.Add(new Pending { Cable = c, Upper = aBot, Lower = bBot, Swapped = false, U = true });
            else if (lb.Y >= la.Y + la.Height - 1 || (bTop.Point.Y > aBot.Point.Y + 30))
                pending.Add(new Pending { Cable = c, Upper = aBot, Lower = bTop, Swapped = false, U = false });
            else if (la.Y >= lb.Y + lb.Height - 1 || (aTop.Point.Y > bBot.Point.Y + 30))
                pending.Add(new Pending { Cable = c, Upper = bBot, Lower = aTop, Swapped = true, U = false });
            else
                pending.Add(new Pending { Cable = c, Upper = aTop, Lower = bTop, Swapped = false, U = true });
        }

        // lanes per (upper node, kind)
        foreach (var grp in pending.Where(x => x.Cable.Waypoints.IsEmpty).GroupBy(x => (x.Upper.NodeId, x.U)))
        {
            var list = grp.ToList();
            if (grp.Key.U)
            {
                var ordered = list.OrderBy(x => Math.Abs(x.Lower.Point.X - x.Upper.Point.X)).ToList();
                for (var i = 0; i < ordered.Count; i++)
                    ordered[i].Channel = Math.Min(ordered[i].Upper.Point.Y, ordered[i].Lower.Point.Y) - UGap - i * LaneGap;
                continue;
            }
            var left = list.Where(x => x.Lower.Point.X < x.Upper.Point.X - 0.5).OrderBy(x => x.Upper.Point.X).ThenByDescending(x => x.Lower.Point.X).ToList();
            var right = list.Where(x => x.Lower.Point.X > x.Upper.Point.X + 0.5).OrderByDescending(x => x.Upper.Point.X).ThenBy(x => x.Lower.Point.X).ToList();
            var lanes = left.Concat(right).ToList();
            if (lanes.Count == 0) continue;
            var top = lanes.Min(x => x.Upper.Point.Y);
            var bottom = lanes.Min(x => x.Lower.Point.Y);
            var gap = lanes.Count > 1 ? Math.Min(LaneGap, Math.Max(6, (bottom - top - 2 * FirstLane) / (lanes.Count - 1))) : 0;
            for (var i = 0; i < lanes.Count; i++)
                lanes[i].Channel = Math.Min(top + FirstLane + i * gap, (top + bottom) / 2 + i * gap);
        }

        var result = new List<RoutedCable>();
        foreach (var x in pending)
        {
            var (a, b) = x.Swapped ? (x.Lower, x.Upper) : (x.Upper, x.Lower);
            List<Pt> pts;
            if (!x.Cable.Waypoints.IsEmpty)
                pts = ThroughWaypoints(a.Point, b.Point, x.Cable.Waypoints);
            else if (Math.Abs(a.Point.X - b.Point.X) < 0.5 && !x.U)
                pts = [a.Point, b.Point];
            else
                pts = [a.Point, new Pt(a.Point.X, x.Channel), new Pt(b.Point.X, x.Channel), b.Point];
            result.Add(new RoutedCable(x.Cable, Clean(pts), a, b));
        }
        return result;
    }

    private static bool TryAnchor(IReadOnlyDictionary<string, NodeLayout> layouts, PortRef r, out NodeLayout layout, out PortAnchor anchor)
    {
        anchor = null!;
        if (!layouts.TryGetValue(r.Node, out layout!)) return false;
        return layout.Ports.TryGetValue(r.Port, out anchor!);
    }

    /// <summary>Vertical/horizontal legs through each waypoint, then into the end port.</summary>
    public static List<Pt> ThroughWaypoints(Pt a, Pt b, IReadOnlyList<Pt> wps)
    {
        var pts = new List<Pt> { a };
        var cur = a;
        foreach (var w in wps)
        {
            pts.Add(new Pt(cur.X, w.Y));
            pts.Add(new Pt(w.X, w.Y));
            cur = w;
        }
        pts.Add(new Pt(b.X, cur.Y));
        pts.Add(b);
        return pts;
    }

    /// <summary>Drop duplicate and collinear points.</summary>
    public static List<Pt> Clean(List<Pt> pts)
    {
        var o = new List<Pt>();
        foreach (var p in pts)
        {
            if (o.Count > 0 && Math.Abs(o[^1].X - p.X) < 0.01 && Math.Abs(o[^1].Y - p.Y) < 0.01) continue;
            if (o.Count >= 2)
            {
                var (p0, p1) = (o[^2], o[^1]);
                var collinear = (Math.Abs(p0.X - p1.X) < 0.01 && Math.Abs(p1.X - p.X) < 0.01) ||
                                (Math.Abs(p0.Y - p1.Y) < 0.01 && Math.Abs(p1.Y - p.Y) < 0.01);
                if (collinear) o.RemoveAt(o.Count - 1);
            }
            o.Add(p);
        }
        return o;
    }
}
