using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// The second router, for links that don't go from port to port (power, Wi-Fi, flows, and console or tunnel links with an end
/// on a card): each end is the rectangle of its node (for a zone or an item, its place in the card), and the route is a straight
/// line between the facing edges when the two overlap, else an orthogonal line with one or two bends. A run sideways picks the
/// height that crosses the fewest cards. Ends that share an edge are spread along it, so the lines don't lie on top of each
/// other. A named port is used as a fixed end, as on a cable. Hand-made routes (waypoints, placed ends) are kept.
/// </summary>
public static class LinkRouter
{
    /// <summary>Shortest straight run between two boxes, and the distance a line keeps from a box it goes round.</summary>
    private const double Gap = 24;
    /// <summary>Distance between ends that share an edge, and between the sideways runs of lines from one edge.</summary>
    private const double Spread = 14;
    /// <summary>A straight line stays this far inside both boxes' overlap, and ends keep this far from a corner (cards have rounded corners).</summary>
    private const double Inset = 12;

    /// <summary>One end: the box it sits on (diagram coordinates), or a fixed port anchor.</summary>
    private sealed class End
    {
        public required PortRef Ref;
        public required Rect Box;
        public required string Card;
        public required bool Nested;
        public NodeLayout? Layout;
        public PortAnchor? Anchor;
        /// <summary>Chosen edge and point.</summary>
        public PortSide Side;
        public Pt Point;
        /// <summary>The point may slide along its edge (spread with others).</summary>
        public bool Free;
    }

    private sealed class Pending
    {
        public required Link Link;
        public required End A, B;
        /// <summary>"straight", "z" (two bends), "l" (one bend), "bracket", "manual".</summary>
        public string Shape = "z";
        /// <summary>bracket: the x of the run round the right-hand side.</summary>
        public double Lane;
        /// <summary>z: the ends leave from the top or bottom edge (else from the sides).</summary>
        public bool Vertical;
        /// <summary>The chosen path (z, l and blocked straight lines).</summary>
        public List<Pt>? Path;
    }

    public static List<RoutedLink> Route(RenderContext ctx, IReadOnlyDictionary<string, NodeLayout> layouts)
    {
        var p = ctx.Project;
        var list = new List<Pending>();
        foreach (var link in p.Links)
        {
            if (link.PortToPort || !p.Shows(link.Kind)) continue;
            if (Resolve(p, layouts, link.A) is not { } a || Resolve(p, layouts, link.B) is not { } b) continue;
            list.Add(new Pending { Link = link, A = a, B = b });
        }

        var obstacles = layouts.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, Rect: n.Bounds)).ToList();
        foreach (var x in list) Plan(x);
        GoRound(list, obstacles);
        SpreadEnds(list);
        ChoosePaths(list, obstacles);

        var result = new List<RoutedLink>();
        foreach (var x in list)
        {
            List<Pt> pts;
            if (x.Link.Manual)
            {
                Place(x.A, x.Link.A);
                Place(x.B, x.Link.B);
                pts = CableRouter.Clean(CableRouter.ThroughWaypoints(x.A.Point, x.B.Point,
                    CableRouter.EffectiveWaypoints(x.A.Point, x.B.Point, x.Link.Waypoints)));
            }
            else pts = x.Path ?? Points(x);
            result.Add(new RoutedLink(x.Link, pts, EndOf(x.A), EndOf(x.B)) { Over = x.A.Nested || x.B.Nested });
        }
        return result;
    }

    private static LinkEnd EndOf(End e) => new(e.Point, e.Side == PortSide.Top, e.Anchor?.OnRow ?? false, e.Ref.Node)
    {
        Edge = e.Side is PortSide.Left or PortSide.Right ? e.Side : null,
        Card = e.Card,
        Box = e.Anchor is null ? e.Box : null,
    };

    /// <summary>The box an end sits on: a top-level card (a port on it when named), or a zone or item inside one. Null when it isn't drawn.</summary>
    private static End? Resolve(Project p, IReadOnlyDictionary<string, NodeLayout> layouts, PortRef r)
    {
        if (layouts.TryGetValue(r.Node, out var nl))
        {
            var anchor = r.Port is not null && nl.Ports.TryGetValue(r.Port, out var an) ? an : null;
            return new End { Ref = r, Box = nl.Bounds, Card = nl.Node.Id, Nested = false, Layout = nl, Anchor = anchor };
        }
        var top = DiagramLayout.TopLevelOf(p, r.Node);
        if (!layouts.TryGetValue(top, out var tl) || tl.Regions.FirstOrDefault(x => x.Id == r.Node) is not { } region) return null;
        return new End { Ref = r, Box = tl.Abs(region.Rect), Card = top, Nested = true, Layout = tl };
    }

    // ---------------------------------------------------------------- shape and edges

    private static void Plan(Pending x)
    {
        var (a, b) = (x.A, x.B);
        if (a.Anchor is not null || b.Anchor is not null)
        {
            // a port: leave it like a cable, from its top or bottom, and come into the other end from above or below
            Vertical(x, a.Box.Cy <= b.Box.Cy);
            return;
        }
        var (ra, rb) = (a.Box, b.Box);
        var gapY = Math.Max(rb.Y - ra.Bottom, ra.Y - rb.Bottom);
        var gapX = Math.Max(rb.X - ra.Right, ra.X - rb.Right);
        var (ox0, ox1) = (Math.Max(ra.X, rb.X) + Inset, Math.Min(ra.Right, rb.Right) - Inset);
        var (oy0, oy1) = (Math.Max(SideTop(a), SideTop(b)), Math.Min(ra.Bottom, rb.Bottom) - Inset);
        if (gapY >= Gap && ox1 >= ox0)
        {
            // one above the other: straight down
            var down = ra.Bottom <= rb.Y;
            var xm = Math.Round((ox0 + ox1) / 2);
            Set(a, down ? PortSide.Bottom : PortSide.Top, xm, false);
            Set(b, down ? PortSide.Top : PortSide.Bottom, xm, false);
            x.Shape = "straight";
            return;
        }
        if (gapX >= Gap && oy1 >= oy0)
        {
            // side by side: straight across
            var right = ra.Right <= rb.X;
            var ym = Math.Round((oy0 + oy1) / 2);
            Set(a, right ? PortSide.Right : PortSide.Left, ym, false);
            Set(b, right ? PortSide.Left : PortSide.Right, ym, false);
            x.Shape = "straight";
            return;
        }
        if (gapY < Gap && gapX < Gap)
        {
            // overlapping or touching (an item and its own card, two chips one under the other): round the right-hand side
            Set(a, PortSide.Right, ra.Cy, true);
            Set(b, PortSide.Right, rb.Cy, true);
            x.Shape = "bracket";
            x.Lane = Math.Max(ra.Right, rb.Right) + Gap;
            return;
        }
        if ((a.Nested || b.Nested) && gapY >= Gap && gapX >= Gap)
        {
            // one bend: down (or up) from the outer end, then sideways into the chip, which keeps the lines off the chips above it
            var (outer, inner) = b.Nested && !a.Nested ? (a, b) : !b.Nested && a.Nested ? (b, a) : (a, b);
            var down = outer.Box.Cy < inner.Box.Cy;
            var right = outer.Box.Cx < inner.Box.Cx;
            Set(outer, down ? PortSide.Bottom : PortSide.Top, outer.Box.Cx, true);
            Set(inner, right ? PortSide.Left : PortSide.Right, inner.Box.Cy, false);
            x.Shape = "l";
            return;
        }
        // diagonal: two bends; power links always come from below or above (network cables use the top edges)
        if (gapY >= gapX || x.Link.Kind == LinkKind.Power) Vertical(x, ra.Cy <= rb.Cy);
        else
        {
            var right = ra.Cx <= rb.Cx;
            Set(a, right ? PortSide.Right : PortSide.Left, ra.Cy, true);
            Set(b, right ? PortSide.Left : PortSide.Right, rb.Cy, true);
            x.Vertical = false;
            x.Shape = "z";
        }
    }

    /// <summary>The highest point a line may touch the left or right edge: below a device's folder tab.</summary>
    private static double SideTop(End e) =>
        e.Box.Y + (!e.Nested && e.Layout is { BodyTop: > 0 } l ? l.BodyTop : 0) + Math.Min(Inset, e.Box.H / 2);

    private static void Vertical(Pending x, bool down)
    {
        Set(x.A, down ? PortSide.Bottom : PortSide.Top, x.A.Box.Cx, true);
        Set(x.B, down ? PortSide.Top : PortSide.Bottom, x.B.Box.Cx, true);
        x.Vertical = true;
        x.Shape = "z";
    }

    /// <summary>Puts an end on an edge, at <paramref name="along"/> (x on the top and bottom edge, y on the sides).</summary>
    private static void Set(End e, PortSide side, double along, bool free)
    {
        e.Side = side;
        e.Free = free && e.Anchor is null;
        if (e.Anchor is { } an && e.Layout is { } l)
        {
            e.Side = side == PortSide.Top ? PortSide.Top : PortSide.Bottom;
            e.Point = l.Abs(e.Side == PortSide.Top ? an.Top : an.Bottom);
            return;
        }
        e.Point = EdgePoint(e, side, along);
    }

    /// <summary>The point on an end's edge; a device's top edge is its body's, right of the folder tab.</summary>
    private static Pt EdgePoint(End e, PortSide side, double along)
    {
        var r = e.Box;
        switch (side)
        {
            case PortSide.Left or PortSide.Right:
                var y = Math.Max(SideTop(e), Math.Min(along, r.Bottom - Math.Min(Inset, r.H / 2)));
                return new Pt(side == PortSide.Left ? r.X : r.Right, Math.Round(y));
            default:
                var x = Math.Clamp(along, r.X + Math.Min(Inset, r.W / 2), r.Right - Math.Min(Inset, r.W / 2));
                var top = r.Y;
                if (side == PortSide.Top && !e.Nested && e.Layout is { TabW: > 0 } tl && x > r.X + tl.TabW) top = r.Y + tl.BodyTop;
                return new Pt(Math.Round(x), side == PortSide.Top ? top : r.Bottom);
        }
    }

    /// <summary>A hand-placed end: the stored edge and spot, else where the automatic route put it.</summary>
    private static void Place(End e, PortRef r)
    {
        if (e.Anchor is not null || r.Side is not { } side) return;
        e.Side = side;
        var r0 = e.Box;
        var along = side is PortSide.Left or PortSide.Right ? r0.Y + (r.At ?? r0.H / 2) : r0.X + (r.At ?? r0.W / 2);
        e.Point = EdgePoint(e, side, along);
    }

    // ---------------------------------------------------------------- ends that share an edge

    /// <summary>
    /// Ends of several links on one edge of one box are spread along it, ordered by where their lines go. Ends of straight lines
    /// stay where they are (their other end is lined up with them); the others keep clear of them.
    /// </summary>
    private static void SpreadEnds(List<Pending> list)
    {
        var ends = list.Where(x => !x.Link.Manual).SelectMany(x => new[] { (End: x.A, Other: x.B), (End: x.B, Other: x.A) })
            .Where(e => e.End.Anchor is null).GroupBy(e => (e.End.Ref.Node, e.End.Side));
        foreach (var g in ends)
        {
            var sideways = g.Key.Side is PortSide.Left or PortSide.Right;
            double Along(Pt q) => sideways ? q.Y : q.X;
            var free = g.Where(e => e.End.Free).OrderBy(e => Along(e.Other.Point)).ToList();
            var pinned = g.Where(e => !e.End.Free).Select(e => Along(e.End.Point)).ToList();
            if (free.Count == 0 || free.Count + pinned.Count < 2) continue;
            var mid = sideways ? free[0].End.Box.Cy : free[0].End.Box.Cx;
            // slots around the middle, nearest first, that keep clear of the pinned ends
            var slots = new List<double>();
            for (var k = 0; slots.Count < free.Count && k < 200; k++)
            {
                var at = mid + (k % 2 == 0 ? k / 2 : -(k + 1) / 2) * Spread + (free.Count % 2 == 0 ? Spread / 2 : 0);
                if (pinned.All(q => Math.Abs(q - at) >= Spread * 0.75)) slots.Add(at);
            }
            slots.Sort();
            for (var i = 0; i < free.Count && i < slots.Count; i++)
                free[i].End.Point = EdgePoint(free[i].End, g.Key.Side, slots[i]);
        }
    }

    // ---------------------------------------------------------------- the path round the other cards

    /// <summary>
    /// Every automatic route that isn't a clear straight line gets its path: candidates are scored by how many cards they cross
    /// (other than the two the ends sit on), then by length and bends. Lines that leave one edge nest: the one going farthest
    /// turns closest to the edge.
    /// </summary>
    /// <summary>A straight line with a card or chip in its way goes round it (before the ends are spread, as they may move).</summary>
    private static void GoRound(List<Pending> list, List<(string Id, Rect Rect)> obstacles)
    {
        foreach (var x in list.Where(x => !x.Link.Manual && x.Shape == "straight"))
        {
            if (Crossings([x.A.Point, x.B.Point], Blockers(x, obstacles)) == 0) continue;
            var vertical = x.A.Side is PortSide.Top or PortSide.Bottom;
            if (x.A.Nested && x.B.Nested && x.A.Card == x.B.Card && vertical)
            {
                // two chips in one column with others between: round the right-hand side, like chips next to each other
                Set(x.A, PortSide.Right, x.A.Box.Cy, true);
                Set(x.B, PortSide.Right, x.B.Box.Cy, true);
                x.Shape = "bracket";
                x.Lane = Math.Max(x.A.Box.Right, x.B.Box.Right) + Gap;
                continue;
            }
            Set(x.A, x.A.Side, vertical ? x.A.Box.Cx : x.A.Box.Cy, true);
            Set(x.B, x.B.Side, vertical ? x.B.Box.Cx : x.B.Box.Cy, true);
            x.Shape = "z";
            x.Vertical = vertical;
        }
    }

    private static void ChoosePaths(List<Pending> list, List<(string Id, Rect Rect)> obstacles)
    {
        var auto = list.Where(x => !x.Link.Manual).ToList();
        // brackets round the right-hand side of one card don't share a run: each one whose span meets an earlier one goes further out
        var runs = new List<(string Card, double Lane, double Y0, double Y1)>();
        foreach (var x in auto.Where(x => x.Shape == "bracket"))
        {
            var (y0, y1) = (Math.Min(x.A.Point.Y, x.B.Point.Y), Math.Max(x.A.Point.Y, x.B.Point.Y));
            while (runs.Any(r => r.Card == x.A.Card && Math.Abs(r.Lane - x.Lane) < 1 && r.Y0 <= y1 + Spread && y0 <= r.Y1 + Spread))
                x.Lane += Spread;
            runs.Add((x.A.Card, x.Lane, y0, y1));
        }
        // stretches already taken (fixed routes first): a new path pays for running along one, a little for crossing one
        var occupied = new List<(Pt A, Pt B)>();
        void Take(IReadOnlyList<Pt> pts)
        {
            for (var i = 0; i < pts.Count - 1; i++) occupied.Add((pts[i], pts[i + 1]));
        }
        foreach (var x in auto.Where(x => x.Shape is "straight" or "bracket")) Take(Points(x));
        foreach (var g in auto.Where(x => x.Shape is "z" or "l").GroupBy(x => (x.A.Ref.Node, x.A.Side)))
        {
            var rank = g.GroupBy(x => x.Vertical ? Math.Sign(x.B.Point.X - x.A.Point.X) : Math.Sign(x.B.Point.Y - x.A.Point.Y))
                .SelectMany(d => d.OrderByDescending(x => x.Vertical ? Math.Abs(x.B.Point.X - x.A.Point.X) : Math.Abs(x.B.Point.Y - x.A.Point.Y))
                    .Select((x, i) => (x, i)))
                .ToDictionary(t => t.x, t => t.i);
            foreach (var x in g)
            {
                x.Path = BestPath(x, rank[x], Blockers(x, obstacles), occupied);
                Take(x.Path);
            }
        }
    }

    /// <summary>What running along and across the stretches already taken costs (length side by side × 4, 25 per crossing).</summary>
    private static double Shared(List<Pt> pts, List<(Pt A, Pt B)> occupied)
    {
        double cost = 0;
        for (var i = 0; i < pts.Count - 1; i++)
            foreach (var (u, v) in occupied)
            {
                var (p, q) = (pts[i], pts[i + 1]);
                var h1 = Math.Abs(p.Y - q.Y) < 0.01;
                var h2 = Math.Abs(u.Y - v.Y) < 0.01;
                if (h1 == h2)
                {
                    if (h1 ? Math.Abs(p.Y - u.Y) > 3 : Math.Abs(p.X - u.X) > 3) continue;
                    var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
                    cost += 4 * Math.Max(0, Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)));
                    continue;
                }
                var (h, hb, vt, vb) = h1 ? (p, q, u, v) : (u, v, p, q);
                if (vt.X > Math.Min(h.X, hb.X) && vt.X < Math.Max(h.X, hb.X) && h.Y > Math.Min(vt.Y, vb.Y) && h.Y < Math.Max(vt.Y, vb.Y)) cost += 25;
            }
        return cost;
    }

    /// <summary>What a link should not run through: the other cards, and inside the cards its ends sit in, the other chips.</summary>
    private static List<Rect> Blockers(Pending x, List<(string Id, Rect Rect)> obstacles)
    {
        var list = obstacles.Where(o => o.Id != x.A.Card && o.Id != x.B.Card).Select(o => o.Rect).ToList();
        foreach (var e in new[] { x.A, x.B }.Where(e => e.Nested && e.Layout is not null).DistinctBy(e => e.Card))
            list.AddRange(e.Layout!.Regions.Where(r => r.Kind == "item" && r.Id != x.A.Ref.Node && r.Id != x.B.Ref.Node)
                .Select(r => e.Layout.Abs(r.Rect)));
        return list;
    }

    private static List<Pt> BestPath(Pending x, int rank, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        var (a, b) = (x.A.Point, x.B.Point);
        var candidates = new List<(List<Pt> Pts, End? Inner, PortSide Side, Pt Point)>();
        void Add(List<Pt> pts) => candidates.Add((CableRouter.Clean(pts), null, default, default));

        if (x.Shape == "l")
        {
            // into the chip from the side; or down beside its card and in from there
            Add(Points(x));
            var (outer, inner) = x.A.Nested && !x.B.Nested ? (x.B, x.A) : (x.A, x.B);
            if (outer.Side is PortSide.Top or PortSide.Bottom && inner.Layout is { } card)
            {
                var o = outer.Point;
                var dir = outer.Side == PortSide.Bottom ? 1 : -1;
                var y1 = o.Y + dir * (Gap + rank * Spread);
                foreach (var xm in Columns(blockers, card.Bounds, Math.Min(o.X, inner.Box.X) - 600, Math.Max(o.X, inner.Box.Right) + 600))
                {
                    var side = xm < inner.Box.Cx ? PortSide.Left : PortSide.Right;
                    var ip = EdgePoint(inner, side, inner.Box.Cy);
                    List<Pt> pts = [o, new Pt(o.X, y1), new Pt(xm, y1), new Pt(xm, ip.Y), ip];
                    if (!ReferenceEquals(outer, x.A)) pts.Reverse();
                    candidates.Add((CableRouter.Clean(pts), inner, side, ip));
                }
            }
        }
        else if (x.Vertical)
        {
            var dir = Math.Sign(b.Y - a.Y);
            if (dir == 0) dir = 1;
            var endEdge = CardEdge(x.B, top: dir > 0);
            var near = a.Y + dir * (Gap + rank * Spread);
            var far = endEdge - dir * (Gap + rank * Spread);
            var lanes = new List<double> { near, Math.Round((a.Y + endEdge) / 2), far };
            foreach (var r in blockers)
            {
                lanes.Add(r.Y - Gap);
                lanes.Add(r.Bottom + Gap);
            }
            var (lo, hi) = (Math.Min(a.Y, b.Y) + Spread, Math.Max(a.Y, b.Y) - Spread);
            foreach (var y in lanes.Where(y => y >= lo && y <= hi).Distinct()) Add(Z(x, y));
            if (candidates.Count == 0) Add(Z(x, Math.Round((a.Y + b.Y) / 2)));
            // detours: out of a, sideways to a free column beside a card, along it, and back in above (or below) b
            if ((far - near) * dir > 0)
                foreach (var xm in Columns(blockers, null, Math.Min(a.X, b.X) - 600, Math.Max(a.X, b.X) + 600))
                    Add([a, new Pt(a.X, near), new Pt(xm, near), new Pt(xm, far), new Pt(b.X, far), b]);
        }
        else
        {
            var lanes = new List<double> { Math.Round((a.X + b.X) / 2), a.X + Math.Sign(b.X - a.X) * (Gap + rank * Spread) };
            foreach (var r in blockers)
            {
                lanes.Add(r.X - Gap);
                lanes.Add(r.Right + Gap);
            }
            var (lo, hi) = (Math.Min(a.X, b.X) + Spread, Math.Max(a.X, b.X) - Spread);
            foreach (var xl in lanes.Where(v => v >= lo && v <= hi).Distinct()) Add(Z(x, xl));
            if (candidates.Count == 0) Add(Z(x, Math.Round((a.X + b.X) / 2)));
        }

        var best = candidates.MinBy(c => Crossings(c.Pts, blockers) * 100_000 + Length(c.Pts) + (c.Pts.Count - 2) * 40 + Shared(c.Pts, occupied));
        if (best.Inner is { } moved)
        {
            moved.Side = best.Side;
            moved.Point = best.Point;
        }
        return best.Pts;
    }

    /// <summary>Free vertical lanes beside the cards (and beside <paramref name="also"/>), between <paramref name="min"/> and <paramref name="max"/>.</summary>
    private static IEnumerable<double> Columns(List<Rect> blockers, Rect? also, double min, double max) =>
        blockers.Concat(also is { } r ? [r] : []).SelectMany(r => new[] { r.X - Gap, r.X - Gap - Spread, r.Right + Gap, r.Right + Gap + Spread })
            .Where(v => v > min && v < max).Distinct();

    /// <summary>The y of the top (or bottom) edge of the card an end sits in, so a run can pass outside it.</summary>
    private static double CardEdge(End e, bool top) =>
        e.Nested && e.Layout is { } l ? (top ? l.Y : l.Y + l.Height) : top ? e.Box.Y : e.Box.Bottom;

    private static double Length(List<Pt> pts)
    {
        var len = 0.0;
        for (var i = 0; i < pts.Count - 1; i++) len += Math.Abs(pts[i + 1].X - pts[i].X) + Math.Abs(pts[i + 1].Y - pts[i].Y);
        return len;
    }

    private static int Crossings(List<Pt> pts, List<Rect> blockers)
    {
        var n = 0;
        for (var i = 0; i < pts.Count - 1; i++)
            foreach (var r in blockers)
                if (Hits(pts[i], pts[i + 1], r)) n++;
        return n;
    }

    private static bool Hits(Pt p, Pt q, Rect r)
    {
        if (Math.Abs(p.Y - q.Y) < 0.01)
            return p.Y > r.Y && p.Y < r.Bottom && Math.Max(p.X, q.X) > r.X && Math.Min(p.X, q.X) < r.Right;
        return p.X > r.X && p.X < r.Right && Math.Max(p.Y, q.Y) > r.Y && Math.Min(p.Y, q.Y) < r.Bottom;
    }

    private static List<Pt> Z(Pending x, double lane)
    {
        var (a, b) = (x.A.Point, x.B.Point);
        return x.Vertical
            ? CableRouter.Clean([a, new Pt(a.X, lane), new Pt(b.X, lane), b])
            : CableRouter.Clean([a, new Pt(lane, a.Y), new Pt(lane, b.Y), b]);
    }

    private static List<Pt> Points(Pending x)
    {
        var (a, b) = (x.A.Point, x.B.Point);
        return x.Shape switch
        {
            "straight" when Math.Abs(a.X - b.X) < 0.5 || Math.Abs(a.Y - b.Y) < 0.5 => [a, b],
            "straight" => x.A.Side is PortSide.Top or PortSide.Bottom
                ? CableRouter.Clean([a, new Pt(a.X, Math.Round((a.Y + b.Y) / 2)), new Pt(b.X, Math.Round((a.Y + b.Y) / 2)), b])
                : CableRouter.Clean([a, new Pt(Math.Round((a.X + b.X) / 2), a.Y), new Pt(Math.Round((a.X + b.X) / 2), b.Y), b]),
            "bracket" => CableRouter.Clean([a, new Pt(x.Lane, a.Y), new Pt(x.Lane, b.Y), b]),
            // the outer end leaves up or down, the inner one is entered from the side
            "l" => x.A.Side is PortSide.Top or PortSide.Bottom
                ? CableRouter.Clean([a, new Pt(a.X, b.Y), b])
                : CableRouter.Clean([a, new Pt(b.X, a.Y), b]),
            _ => Z(x, Math.Round((a.Y + b.Y) / 2)),
        };
    }
}
