using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>An end of a routed link: where it touches the node and whether it enters from above.</summary>
public readonly record struct LinkEnd(Pt Point, bool FromAbove, bool OnRow, string NodeId)
{
    /// <summary>The edge it touches when that is the left or right one (links without a port); null = top or bottom (<see cref="FromAbove"/>).</summary>
    public PortSide? Edge { get; init; }
    /// <summary>The edge the end touches.</summary>
    public PortSide Side => Edge ?? (FromAbove ? PortSide.Top : PortSide.Bottom);
    /// <summary>The top-level card the end sits on (the node itself, or the card a nested zone or item is in).</summary>
    public string? Card { get; init; }
    public string CardId => Card ?? NodeId;
    /// <summary>The rectangle the end sits on, in diagram coordinates (links without a port; null for ports).</summary>
    public Rect? Box { get; init; }

    public LinkEnd Moved(double dx, double dy) => this with { Point = new Pt(Point.X + dx, Point.Y + dy), Box = Box?.Offset(dx, dy) };
}

/// <summary>
/// The mark of a bond (LACP): a ring across its cables at <see cref="Center"/>, on a <see cref="Horizontal"/> stretch or a
/// vertical one, reaching <see cref="Across"/> px to each side; and its one label, <see cref="Text"/>.
/// </summary>
public sealed record BondMark(string Text, Pt Center, bool Horizontal, double Across)
{
    public BondMark Moved(double dx, double dy) => this with { Center = new Pt(Center.X + dx, Center.Y + dy) };
}

/// <summary>A link with its route. <see cref="Over"/>: drawn over the cards (an end is nested in a card), else under them.</summary>
public sealed record RoutedLink(Link Link, IReadOnlyList<Pt> Points, LinkEnd A, LinkEnd B)
{
    public bool Over { get; init; }
    /// <summary>A cable of a bond: no label or speed tags of its own (the bond's first cable carries <see cref="Bond"/>).</summary>
    public bool InBond { get; init; }
    /// <summary>On the first cable of a bond: the ring and the bond's label.</summary>
    public BondMark? Bond { get; init; }
    /// <summary>The router placed the label (links without ports): at <see cref="Label"/>, or nowhere when that is null
    /// (no free spot, or another link of its bundle carries it). False: the renderer places it on the longest stretch (cables).</summary>
    public bool LabelPlaced { get; init; }
    public LabelSpot? Label { get; init; }

    /// <summary>The same route, moved by (<paramref name="dx"/>, <paramref name="dy"/>).</summary>
    public RoutedLink Moved(double dx, double dy) => this with
    {
        Points = [.. Points.Select(p => new Pt(p.X + dx, p.Y + dy))],
        A = A.Moved(dx, dy),
        B = B.Moved(dx, dy),
        Label = Label is { } l ? l with { X = l.X + dx, Y = l.Y + dy } : null,
        Bond = Bond?.Moved(dx, dy),
    };
}

/// <summary>
/// Orthogonal routing. Each cable leaves its port, and several candidate routes are scored: one horizontal channel,
/// or a detour through a vertical lane between cards. Running through a card costs a lot, sharing a stretch with
/// another cable costs some, crossings and length a little. Cables leaving the same card get separate lanes,
/// ordered so they nest. Ports without a port row slide along the card edge towards their peer.
/// Cables routed by hand (waypoints or placed ends, see <see cref="RouteEdit"/>) keep their route. The cables of a bond (LACP)
/// follow the route of its first one, side by side.
/// </summary>
public static class CableRouter
{
    private const double FirstLane = 22, LaneGap = 20, UGap = 28, Clear = 18, Spacing = 48;   // Spacing: room for the speed tags

    private sealed class Pending
    {
        public required Link Cable;
        public required LinkEnd Upper, Lower;    // "down" routes: upper exits at its bottom, lower is entered from the top
        public required PortAnchor UpperAnchor, LowerAnchor;
        public required NodeLayout UpperNode, LowerNode;
        public required bool Swapped;             // upper is the cable's B end
        public required bool U;                   // both ends exit at the top (side by side)
        public double Lane;
    }

    /// <param name="width">A cable's drawn width (for the room between the cables of a bond); null = 8 px.</param>
    public static List<RoutedLink> Route(Project p, IReadOnlyDictionary<string, NodeLayout> layouts, Func<Link, double>? width = null)
    {
        var pending = new List<Pending>();
        foreach (var c in p.Links.Where(l => l.PortToPort && p.Shows(l.Kind)))
        {
            if (!TryAnchor(layouts, c.A, out var la, out var pa) || !TryAnchor(layouts, c.B, out var lb, out var pb)) continue;
            var aTop = new LinkEnd(la.Abs(pa.Top), true, pa.OnRow, c.A.Node);
            var aBot = new LinkEnd(la.Abs(pa.Bottom), false, pa.OnRow, c.A.Node);
            var bTop = new LinkEnd(lb.Abs(pb.Top), true, pb.OnRow, c.B.Node);
            var bBot = new LinkEnd(lb.Abs(pb.Bottom), false, pb.OnRow, c.B.Node);
            Pending Make(LinkEnd up, LinkEnd low, bool swapped, bool u) => new()
            {
                Cable = c,
                Upper = up,
                Lower = low,
                Swapped = swapped,
                U = u,
                UpperAnchor = swapped ? pb : pa,
                LowerAnchor = swapped ? pa : pb,
                UpperNode = swapped ? lb : la,
                LowerNode = swapped ? la : lb,
            };
            if (ReferenceEquals(la, lb)) pending.Add(Make(aBot, bBot, false, true));
            else if (lb.Y >= la.Y + la.Height - 1 || bTop.Point.Y > aBot.Point.Y + 30) pending.Add(Make(aBot, bTop, false, false));
            else if (la.Y >= lb.Y + lb.Height - 1 || aTop.Point.Y > bBot.Point.Y + 30) pending.Add(Make(bBot, aTop, true, false));
            else pending.Add(Make(aTop, bTop, false, true));
        }

        SlideEdgePorts(pending.Where(x => !x.Cable.Manual).ToList());
        AssignLanes(pending.Where(x => !x.Cable.Manual).ToList());

        var obstacles = layouts.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, Rect: n.Bounds.Inflate(6))).ToList();
        var occupied = new List<(Pt A, Pt B)>();
        var result = new List<RoutedLink>();
        // manual routes first (they are fixed), then the auto routes, innermost lanes first
        foreach (var x in pending.OrderBy(x => x.Cable.Manual ? 0 : 1).ThenBy(x => Math.Abs(x.Lane - x.Upper.Point.Y)))
        {
            var (a, b) = x.Swapped ? (x.Lower, x.Upper) : (x.Upper, x.Lower);
            List<Pt> pts;
            if (x.Cable.Manual)
            {
                a = Placed(x.Cable.A, x.Swapped ? x.LowerNode : x.UpperNode, x.Swapped ? x.LowerAnchor : x.UpperAnchor, a);
                b = Placed(x.Cable.B, x.Swapped ? x.UpperNode : x.LowerNode, x.Swapped ? x.UpperAnchor : x.LowerAnchor, b);
                pts = Clean(ThroughWaypoints(a.Point, b.Point, EffectiveWaypoints(a.Point, b.Point, x.Cable.Waypoints)));
            }
            else
            {
                var blockers = obstacles.Where(o => o.Id != x.Upper.NodeId && o.Id != x.Lower.NodeId).Select(o => o.Rect).ToList();
                var best = Best(x, blockers, occupied);
                pts = x.Swapped ? [.. Enumerable.Reverse(best)] : best;
            }
            for (var i = 0; i < pts.Count - 1; i++) occupied.Add((pts[i], pts[i + 1]));
            result.Add(new RoutedLink(x.Cable, pts, a, b));
        }
        foreach (var bond in Bonds.Of(p)) SideBySide(bond, result, width ?? (_ => 8), obstacles);
        // keep the project's cable order (drawing order) stable
        var order = p.Links.Select((c, i) => (c.Id, i)).ToDictionary(t => t.Id, t => t.i);
        result.Sort((l, r) => order[l.Link.Id].CompareTo(order[r.Link.Id]));
        return result;
    }

    // ---------------------------------------------------------------- bonds: side by side along the first cable's route

    /// <summary>Room between two cables of a bond besides their width: their knock-out outlines don't cover each other.</summary>
    private const double BondRoom = 4, BondStub = 16, BusStub = 18;

    /// <summary>
    /// The cables of a bond run parallel to its first one, at a fixed spacing: each leaves its own port, joins the first cable's
    /// route offset to one side (the side where they cross it least) and leaves it again for its own port at the other end.
    /// The first cable gets the ring and the label, in the middle of the longest stretch they share. A bond with a hand-made
    /// route keeps its routes and gets its mark on the first cable.
    /// </summary>
    private static void SideBySide(Bond bond, List<RoutedLink> result, Func<Link, double> width, List<(string Id, Rect Rect)> obstacles)
    {
        var at = bond.Members.Select(m => result.FindIndex(r => r.Link.Id == m.Id)).Where(i => i >= 0).ToList();
        if (at.Count < 2) return;
        var lead = result[at[0]];
        var gap = at.Max(i => width(result[i].Link)) + BondRoom;
        if (at.All(i => !result[i].Link.Manual) && Bus(bond, at, result, gap, at.Max(i => width(result[i].Link)), obstacles)) return;
        var core = Core(lead.Points);
        var parallel = core is not null && lead.A.NodeId != lead.B.NodeId && at.All(i => !result[i].Link.Manual);
        List<List<Pt>>? best = null;
        var side = 1;
        if (parallel)
        {
            var fewest = int.MaxValue;
            foreach (var sign in new[] { 1, -1 })
            {
                var paths = at.Skip(1).Select((i, k) => Member(result[i], lead, core!, sign * (k + 1) * gap)).ToList();
                var all = paths.Prepend([.. lead.Points]).ToList();
                var crossings = 0;
                for (var u = 0; u < all.Count; u++)
                    for (var v = u + 1; v < all.Count; v++)
                        for (var i = 0; i < all[u].Count - 1; i++)
                            for (var j = 0; j < all[v].Count - 1; j++)
                                if (Crosses(all[u][i], all[u][i + 1], all[v][j], all[v][j + 1])) crossings++;
                if (crossings < fewest) (fewest, best, side) = (crossings, paths, sign);
            }
            for (var k = 0; k < best!.Count; k++) result[at[k + 1]] = result[at[k + 1]] with { Points = best[k], InBond = true };
        }
        else
            foreach (var i in at.Skip(1)) result[i] = result[i] with { InBond = true };

        // the ring: on the longest stretch of the first cable's route between its two stubs (or of the whole route)
        var pts = core ?? [.. lead.Points];
        if (pts.Count < 2) return;
        var (p, q) = Enumerable.Range(0, pts.Count - 1).Select(i => (pts[i], pts[i + 1])).MaxBy(s => Math.Abs(s.Item1.X - s.Item2.X) + Math.Abs(s.Item1.Y - s.Item2.Y));
        var horizontal = Math.Abs(p.Y - q.Y) < 0.5;
        var spread = parallel ? (at.Count - 1) * gap : 0;
        var (nx, ny) = Normal(p, q);
        var mid = new Pt((p.X + q.X) / 2 + nx * side * spread / 2, (p.Y + q.Y) / 2 + ny * side * spread / 2);
        result[at[0]] = lead with
        {
            InBond = true,
            Bond = new BondMark(bond.Text, mid, horizontal, spread / 2 + at.Max(i => width(result[i].Link)) / 2 + 4),
        };
    }

    /// <summary>
    /// A bond between a card and one below it, as a bus: each cable leaves its port downwards, turns to its lane (the lanes side
    /// by side in the order of the upper ports, where the two cards' ports overlap or else between them), runs down beside the
    /// others and turns to its own port above the lower card. The turns nest (a port further from its lane turns further from
    /// the card), so the cables don't cross unless the two cards order their ports differently. False when the cards aren't one
    /// above the other with room between them, or a card is in the way: then the cables follow the first one's route.
    /// </summary>
    private static bool Bus(Bond bond, List<int> at, List<RoutedLink> result, double gap, double width, List<(string Id, Rect Rect)> obstacles)
    {
        var lead = result[at[0]];
        string? up = !lead.A.FromAbove && lead.B.FromAbove ? lead.A.CardId : !lead.B.FromAbove && lead.A.FromAbove ? lead.B.CardId : null;
        if (up is null || lead.A.CardId == lead.B.CardId) return false;
        var ends = at.Select(i => (I: i, AUp: result[i].A.CardId == up)).Select(e => (e.I, e.AUp,
            U: e.AUp ? result[e.I].A : result[e.I].B, L: e.AUp ? result[e.I].B : result[e.I].A)).ToList();
        if (ends.Any(e => e.U.CardId != up || e.U.FromAbove || !e.L.FromAbove)) return false;
        var n = ends.Count;
        var (yu, yl) = (ends.Max(e => e.U.Point.Y), ends.Min(e => e.L.Point.Y));
        if (yl - yu < 2 * BusStub + 2 * (n - 1) * gap + 24) return false;

        // the lanes: in the order of the upper ports, centred where the two rows of ports overlap (or between them)
        var order = ends.OrderBy(e => e.U.Point.X).ThenBy(e => e.L.Point.X).ToList();
        var (ua, ub) = (order.Min(e => e.U.Point.X), order.Max(e => e.U.Point.X));
        var (la, lb) = (order.Min(e => e.L.Point.X), order.Max(e => e.L.Point.X));
        var (lo, hi) = (Math.Max(ua, la), Math.Min(ub, lb));
        var middle = lo <= hi ? (lo + hi) / 2 : ub < la ? (ub + la) / 2 : (lb + ua) / 2;
        var span = (n - 1) * gap;
        // a lane straight above or below its port where one is close: no little jog at that end
        var start = middle - span / 2;
        var snap = order.SelectMany((e, k) => new[] { e.U.Point.X - k * gap, e.L.Point.X - k * gap })
            .Where(x => Math.Abs(x - start) <= gap).OrderBy(x => Math.Abs(x - start)).Cast<double?>().FirstOrDefault();
        start = snap ?? start;
        middle = start + span / 2;
        var lane = order.Select((e, k) => (e.I, X: start + k * gap)).ToDictionary(t => t.I, t => t.X);

        // nested turns: the further a port is from its lane, the further from its card the turn
        static Dictionary<int, int> Ranks(IEnumerable<(int I, double Dx)> items) =>
            items.GroupBy(t => Math.Sign(Math.Round(t.Dx, 1)))
                .SelectMany(g => g.OrderBy(t => Math.Abs(t.Dx)).Select((t, k) => (t.I, K: g.Key == 0 ? 0 : k)))
                .ToDictionary(t => t.I, t => t.K);
        var upRank = Ranks(ends.Select(e => (e.I, e.U.Point.X - lane[e.I])));
        var lowRank = Ranks(ends.Select(e => (e.I, e.L.Point.X - lane[e.I])));
        var paths = new Dictionary<int, List<Pt>>();
        foreach (var e in ends)
        {
            var h = yu + BusStub + upRank[e.I] * gap;
            var g = yl - BusStub - lowRank[e.I] * gap;
            var pts = Clean([e.U.Point, new Pt(e.U.Point.X, h), new Pt(lane[e.I], h), new Pt(lane[e.I], g), new Pt(e.L.Point.X, g), e.L.Point]);
            if (!e.AUp) pts.Reverse();
            paths[e.I] = pts;
        }
        var cards = new[] { lead.A.CardId, lead.B.CardId };
        var blockers = obstacles.Where(o => !cards.Contains(o.Id)).Select(o => o.Rect).ToList();
        if (paths.Values.Any(pts => Enumerable.Range(0, pts.Count - 1).Any(i => blockers.Any(r => SegmentHits(pts[i], pts[i + 1], r))))) return false;

        foreach (var e in ends) result[e.I] = result[e.I] with { Points = paths[e.I], InBond = true };
        var top = ends.Max(e => yu + BusStub + upRank[e.I] * gap);
        var bottom = ends.Min(e => yl - BusStub - lowRank[e.I] * gap);
        result[at[0]] = result[at[0]] with { Bond = new BondMark(bond.Text, new Pt(middle, (top + bottom) / 2), false, span / 2 + width / 2 + 4) };
        return true;
    }

    /// <summary>
    /// A route's part between its two stubs (the first and last stretch leave and enter the ports straight); a straight route
    /// gets two points <see cref="BondStub"/> px from its ends. Null when the route has no room for that.
    /// </summary>
    private static List<Pt>? Core(IReadOnlyList<Pt> pts)
    {
        if (pts.Count >= 4) return [.. pts.Skip(1).Take(pts.Count - 2)];
        if (pts.Count != 2) return null;
        var (a, b) = (pts[0], pts[1]);
        var len = Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        if (len < 2 * BondStub + 8) return null;
        var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
        return [new Pt(a.X + ux * BondStub, a.Y + uy * BondStub), new Pt(b.X - ux * BondStub, b.Y - uy * BondStub)];
    }

    /// <summary>The unit vector across a stretch (to its right in the direction p → q, y pointing down).</summary>
    private static (double X, double Y) Normal(Pt p, Pt q)
    {
        var len = Math.Max(0.001, Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y));
        return (-(q.Y - p.Y) / len, (q.X - p.X) / len);
    }

    /// <summary>
    /// A bond member's route: from its own port to the first cable's core moved <paramref name="d"/> px across (corners move
    /// with both stretches, so the lines stay parallel), then to its own port at the other end.
    /// </summary>
    private static List<Pt> Member(RoutedLink m, RoutedLink lead, List<Pt> core, double d)
    {
        var same = m.A.NodeId == lead.A.NodeId;
        var (s, e) = same ? (m.A.Point, m.B.Point) : (m.B.Point, m.A.Point);
        var moved = new List<Pt>(core.Count);
        for (var i = 0; i < core.Count; i++)
        {
            // the stretches before and after the point (an end of the core continues its one stretch)
            var (inP, inQ) = i > 0 ? (core[i - 1], core[i]) : (core[0], core[1]);
            var (outP, outQ) = i < core.Count - 1 ? (core[i], core[i + 1]) : (core[^2], core[^1]);
            var n1 = Normal(inP, inQ);
            var n2 = Normal(outP, outQ);
            var turn = Math.Abs(n1.X - n2.X) + Math.Abs(n1.Y - n2.Y) > 0.5;
            moved.Add(turn
                ? new Pt(core[i].X + (n1.X + n2.X) * d, core[i].Y + (n1.Y + n2.Y) * d)
                : new Pt(core[i].X + n1.X * d, core[i].Y + n1.Y * d));
        }
        // ports are left and entered vertically: join the core by a stretch across at its height
        var path = new List<Pt> { s, new(s.X, moved[0].Y) };
        path.AddRange(moved);
        path.Add(new Pt(e.X, moved[^1].Y));
        path.Add(e);
        var clean = Clean(path);
        if (!same) clean.Reverse();
        return clean;
    }

    // ---------------------------------------------------------------- edge ports slide towards their peer

    private static void SlideEdgePorts(List<Pending> list)
    {
        var ends = new List<(Pending P, bool Upper)>();
        foreach (var x in list)
        {
            ends.Add((x, true));
            ends.Add((x, false));
        }
        foreach (var grp in ends.GroupBy(e => (Node: e.Upper ? e.P.Upper.NodeId : e.P.Lower.NodeId, Top: e.Upper ? e.P.U : true)))
        {
            var items = grp.Select(e =>
            {
                var end = e.Upper ? e.P.Upper : e.P.Lower;
                var anchor = e.Upper ? e.P.UpperAnchor : e.P.LowerAnchor;
                var node = e.Upper ? e.P.UpperNode : e.P.LowerNode;
                var range = end.FromAbove ? anchor.SlideTop : anchor.SlideBottom;
                var other = e.Upper ? e.P.Lower : e.P.Upper;
                return (e, end, range, node, Want: range is { } r ? Math.Clamp(other.Point.X, node.X + r.Min, node.X + r.Max) : end.Point.X);
            }).Where(i => i.range is not null).OrderBy(i => i.Want).ToList();
            if (items.Count == 0) continue;
            var xs = items.Select(i => i.Want).ToArray();
            for (var i = 1; i < xs.Length; i++) xs[i] = Math.Max(xs[i], xs[i - 1] + Spacing);
            // each end's own range: ports keep different room at the right end for their speed tag
            var max = double.MaxValue;
            for (var i = xs.Length - 1; i >= 0; i--)
            {
                xs[i] = Math.Min(xs[i], Math.Min(max, items[i].node.X + items[i].range!.Value.Max));
                max = xs[i] - Spacing;
            }
            for (var i = 0; i < items.Count; i++)
            {
                var (e, end, _, _, _) = items[i];
                var moved = end with { Point = end.Point with { X = xs[i] } };
                if (e.Upper) e.P.Upper = moved; else e.P.Lower = moved;
            }
        }
    }

    // ---------------------------------------------------------------- lanes (preferred channel per cable)

    private static void AssignLanes(List<Pending> list)
    {
        foreach (var grp in list.GroupBy(x => (x.Upper.NodeId, x.U)))
        {
            var g = grp.ToList();
            if (grp.Key.U)
            {
                var ordered = g.OrderBy(x => Math.Abs(x.Lower.Point.X - x.Upper.Point.X)).ToList();
                for (var i = 0; i < ordered.Count; i++)
                    ordered[i].Lane = Math.Min(ordered[i].Upper.Point.Y, ordered[i].Lower.Point.Y) - UGap - i * LaneGap;
                continue;
            }
            var left = g.Where(x => x.Lower.Point.X < x.Upper.Point.X - 0.5).OrderBy(x => x.Upper.Point.X).ThenByDescending(x => x.Lower.Point.X).ToList();
            var right = g.Where(x => x.Lower.Point.X > x.Upper.Point.X + 0.5).OrderByDescending(x => x.Upper.Point.X).ThenBy(x => x.Lower.Point.X).ToList();
            var straight = g.Where(x => Math.Abs(x.Lower.Point.X - x.Upper.Point.X) <= 0.5);
            var lanes = left.Concat(right).ToList();
            foreach (var s in straight) s.Lane = (s.Upper.Point.Y + s.Lower.Point.Y) / 2;
            if (lanes.Count == 0) continue;
            var top = lanes.Min(x => x.Upper.Point.Y);
            var bottom = lanes.Min(x => x.Lower.Point.Y);
            var gap = lanes.Count > 1 ? Math.Min(LaneGap, Math.Max(6, (bottom - top - 2 * FirstLane) / (lanes.Count - 1))) : 0;
            for (var i = 0; i < lanes.Count; i++)
                lanes[i].Lane = Math.Min(top + FirstLane + i * gap, (top + bottom) / 2 + i * gap);
        }
    }

    // ---------------------------------------------------------------- candidates and scoring

    private static List<Pt> Best(Pending x, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        var a = x.Upper.Point;
        var b = x.Lower.Point;
        var candidates = new List<List<Pt>>();

        if (x.U)
        {
            var top = Math.Min(a.Y, b.Y);
            foreach (var y in new[] { x.Lane, top - UGap }.Concat(blockers.Where(r => r.Bottom < top && r.Right > Math.Min(a.X, b.X) && r.X < Math.Max(a.X, b.X)).Select(r => r.Y - Clear)))
                candidates.Add([a, new Pt(a.X, y), new Pt(b.X, y), b]);
        }
        else
        {
            var lo = a.Y + 12;
            var hi = b.Y - 12;
            if (Math.Abs(a.X - b.X) < 0.5) candidates.Add([a, b]);
            var ys = new List<double> { x.Lane, b.Y - FirstLane, (a.Y + b.Y) / 2 };
            foreach (var r in blockers)
            {
                if (r.Y > lo && r.Y < hi) ys.Add(r.Y - Clear);
                if (r.Bottom > lo && r.Bottom < hi) ys.Add(r.Bottom + Clear);
            }
            ys = [.. ys.Where(y => y >= lo && y <= hi).Select(y => Math.Round(y)).Distinct()];
            if (ys.Count == 0) ys.Add(Math.Round((a.Y + b.Y) / 2));
            foreach (var y in ys) candidates.Add([a, new Pt(a.X, y), new Pt(b.X, y), b]);

            // detours: down to a channel near the source, sideways to a free vertical lane, down, then across to the target
            var minX = Math.Min(a.X, b.X) - 400;
            var maxX = Math.Max(a.X, b.X) + 400;
            var xs = blockers.SelectMany(r => new[] { r.X - Clear, r.Right + Clear }).Where(v => v > minX && v < maxX)
                .OrderBy(v => Math.Abs(v - (a.X + b.X) / 2)).Take(16).ToList();
            // turn sideways near the source (its lane, or the first free heights below it) …
            var y1s = ys.OrderBy(y => y).Take(3).Append(Math.Round(x.Lane)).Where(y => y >= lo && y <= hi).Distinct().ToList();
            // … and come back in above the target
            var y2s = ys.OrderByDescending(y => y).Take(3).ToList();
            foreach (var xm in xs)
                foreach (var y1 in y1s)
                    foreach (var y2 in y2s.Where(y2 => y2 > y1 + 8))
                        candidates.Add([a, new Pt(a.X, y1), new Pt(xm, y1), new Pt(xm, y2), new Pt(b.X, y2), b]);
        }

        List<Pt>? best = null;
        var bestScore = double.MaxValue;
        foreach (var c in candidates)
        {
            var pts = Clean(c);
            var s = Score(pts, blockers, occupied) + (pts.Count >= 2 && pts.Count <= 4 && pts.Any(q => Math.Abs(q.Y - x.Lane) < 0.5) ? -8 : 0);
            if (s < bestScore) (best, bestScore) = (pts, s);
        }
        return best ?? Clean([a, new Pt(a.X, x.Lane), new Pt(b.X, x.Lane), b]);
    }

    private static double Score(List<Pt> pts, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        double score = 0;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            score += Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
            foreach (var r in blockers)
                if (SegmentHits(p, q, r)) score += 100_000;
            foreach (var (u, v) in occupied)
                score += Overlap(p, q, u, v) * 4 + (Crosses(p, q, u, v) ? 25 : 0);
        }
        return score + (pts.Count - 2) * 30;
    }

    /// <summary>Does an orthogonal segment run through the inside of a rectangle?</summary>
    private static bool SegmentHits(Pt p, Pt q, Rect r)
    {
        if (Math.Abs(p.Y - q.Y) < 0.01)
            return p.Y > r.Y && p.Y < r.Bottom && Math.Max(p.X, q.X) > r.X && Math.Min(p.X, q.X) < r.Right;
        return p.X > r.X && p.X < r.Right && Math.Max(p.Y, q.Y) > r.Y && Math.Min(p.Y, q.Y) < r.Bottom;
    }

    /// <summary>Length two collinear segments share (within 3 px of each other).</summary>
    private static double Overlap(Pt p, Pt q, Pt u, Pt v)
    {
        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
        var h2 = Math.Abs(u.Y - v.Y) < 0.01;
        if (h1 != h2) return 0;
        if (h1)
        {
            if (Math.Abs(p.Y - u.Y) > 3) return 0;
            return Math.Max(0, Math.Min(Math.Max(p.X, q.X), Math.Max(u.X, v.X)) - Math.Max(Math.Min(p.X, q.X), Math.Min(u.X, v.X)));
        }
        if (Math.Abs(p.X - u.X) > 3) return 0;
        return Math.Max(0, Math.Min(Math.Max(p.Y, q.Y), Math.Max(u.Y, v.Y)) - Math.Max(Math.Min(p.Y, q.Y), Math.Min(u.Y, v.Y)));
    }

    private static bool Crosses(Pt p, Pt q, Pt u, Pt v)
    {
        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
        var h2 = Math.Abs(u.Y - v.Y) < 0.01;
        if (h1 == h2) return false;
        var (h, hb, vt, vb) = h1 ? (p, q, u, v) : (u, v, p, q);
        return vt.X > Math.Min(h.X, hb.X) && vt.X < Math.Max(h.X, hb.X) && h.Y > Math.Min(vt.Y, vb.Y) && h.Y < Math.Max(vt.Y, vb.Y);
    }

    private static bool TryAnchor(IReadOnlyDictionary<string, NodeLayout> layouts, PortRef r, out NodeLayout layout, out PortAnchor anchor)
    {
        anchor = null!;
        if (!layouts.TryGetValue(r.Node, out layout!) || r.Port is null) return false;
        return layout.Ports.TryGetValue(r.Port, out anchor!);
    }

    /// <summary>A hand-placed end: the chosen card edge and, for ports without a port row, the spot along it.</summary>
    private static LinkEnd Placed(PortRef r, NodeLayout node, PortAnchor anchor, LinkEnd auto)
    {
        var top = r.Side switch { PortSide.Top => true, PortSide.Bottom => false, _ => auto.FromAbove };
        var pt = node.Abs(top ? anchor.Top : anchor.Bottom);
        if (r.Side is null && r.At is null) pt = auto.Point;
        else if (r.At is { } at && (top ? anchor.SlideTop : anchor.SlideBottom) is { } range)
            pt = pt with { X = node.X + Math.Clamp(at, range.Min, range.Max) };
        return new LinkEnd(pt, top, anchor.OnRow, r.Node);
    }

    /// <summary>The waypoints a manual route uses: without any, one horizontal run halfway between the ends.</summary>
    public static IReadOnlyList<Pt> EffectiveWaypoints(Pt a, Pt b, IReadOnlyList<Pt> wps) =>
        wps.Count > 0 ? wps : [new Pt(b.X, Math.Round((a.Y + b.Y) / 2))];

    /// <summary>
    /// The waypoints that reproduce an orthogonal polyline from <paramref name="pts"/>[0] to its last point:
    /// the end of every horizontal stretch (see <see cref="ThroughWaypoints"/>).
    /// </summary>
    public static List<Pt> WaypointsOf(IReadOnlyList<Pt> pts)
    {
        var wps = new List<Pt>();
        for (var i = 0; i < pts.Count - 1; i++)
            if (Math.Abs(pts[i].Y - pts[i + 1].Y) < 0.01 && Math.Abs(pts[i].X - pts[i + 1].X) > 0.01)
                wps.Add(pts[i + 1]);
        return wps;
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
