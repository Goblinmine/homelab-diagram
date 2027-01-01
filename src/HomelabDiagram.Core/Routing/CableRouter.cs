using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Text;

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
    /// <summary>Where the same port is entered from the other side (top or bottom edge), for a bond's cable that takes its
    /// first cable's side; null when not known.</summary>
    public Pt? Opposite { get; init; }

    public LinkEnd Moved(double dx, double dy) => this with
    {
        Point = new Pt(Point.X + dx, Point.Y + dy),
        Box = Box?.Offset(dx, dy),
        Opposite = Opposite is { } o ? new Pt(o.X + dx, o.Y + dy) : null,
    };
}

/// <summary>
/// The mark of a bond (LACP): a ring across its cables at <see cref="Center"/>, on a <see cref="Horizontal"/> stretch or a
/// vertical one, reaching <see cref="Across"/> px to each side; and its one label, <see cref="Text"/>.
/// </summary>
public sealed record BondMark(string Text, Pt Center, bool Horizontal, double Across)
{
    public const double LabelSize = 11.5;

    /// <summary>The label goes above a level ring or left of an upright one (the usual side is taken by a card).</summary>
    public bool LabelFlipped { get; init; }

    /// <summary>Where the label is drawn: its baseline point and anchor ("middle", "start" or "end").</summary>
    public (double X, double Y, string Anchor) LabelAt() => Horizontal
        ? (Center.X, LabelFlipped ? Center.Y - Across - 8 : Center.Y + Across + 15, "middle")
        : (LabelFlipped ? Center.X - Across - 6 : Center.X + Across + 6, Center.Y + 4, LabelFlipped ? "end" : "start");

    /// <summary>The box the label covers, <paramref name="width"/> wide (with its knock-out).</summary>
    public Rect LabelBox(double width)
    {
        var (x, y, anchor) = LabelAt();
        var left = anchor == "middle" ? x - width / 2 : anchor == "start" ? x : x - width;
        return new Rect(left, y - LabelSize - 2, width, LabelSize + 9);
    }

    /// <summary>How far the middle of the bundle is from the first cable, to the right of its direction (see <see cref="CableRouter.Offset"/>).</summary>
    public double Middle { get; init; }

    /// <summary>
    /// Part of the bundle the ring can sit on: from <see cref="P"/> to <see cref="Q"/> along its middle, where all its cables
    /// run side by side; <see cref="From"/>–<see cref="To"/> px along the first cable's route. <see cref="Level"/>: horizontal.
    /// </summary>
    public readonly record struct Stretch(Pt P, Pt Q, double From, double To, bool Level);

    /// <summary>Where the ring can go (see <see cref="Slide"/>).</summary>
    public IReadOnlyList<Stretch> Track { get; init; } = [];

    /// <summary>How wide the label is drawn (with its knock-out).</summary>
    public double LabelWidth => TextMetrics.Width(Text, LabelSize, 500) + 12;

    /// <summary>
    /// The ring and its label moved along the bundle: to the place on its <see cref="Track"/> nearest to <paramref name="along"/>
    /// px along the first cable's route where the label covers none of the <paramref name="cards"/>.
    /// </summary>
    public BondMark Slide(double along, IReadOnlyList<Rect> cards)
    {
        const double margin = 8;   // off the corners, where the cables turn
        var spots = new List<(double Off, Pt At, bool Level)>();
        foreach (var t in Track)
        {
            var len = t.To - t.From;
            if (len < 0.5) continue;
            var (lo, hi) = len > 2 * margin ? (t.From + margin, t.To - margin) : ((t.From + t.To) / 2, (t.From + t.To) / 2);
            Pt At(double s) => new(t.P.X + (t.Q.X - t.P.X) * (s - t.From) / len, t.P.Y + (t.Q.Y - t.P.Y) * (s - t.From) / len);
            if (along >= lo && along <= hi) spots.Add((0, At(along), t.Level));
            for (var s = lo; s < hi + 2; s += 2) spots.Add((Math.Abs(Math.Min(s, hi) - along), At(Math.Min(s, hi)), t.Level));
        }
        BondMark? first = null;
        foreach (var (_, at, level) in spots.OrderBy(x => x.Off))
            foreach (var flip in new[] { false, true })
            {
                var m = this with { Center = at, Horizontal = level, LabelFlipped = flip };
                first ??= m;
                if (!cards.Any(r => r.Intersects(m.LabelBox(LabelWidth)))) return m;
            }
        return first ?? this;
    }

    public BondMark Moved(double dx, double dy) => this with
    {
        Center = new Pt(Center.X + dx, Center.Y + dy),
        Track = [.. Track.Select(t => t with { P = new Pt(t.P.X + dx, t.P.Y + dy), Q = new Pt(t.Q.X + dx, t.Q.Y + dy) })],
    };
}

/// <summary>A link with its route. <see cref="Over"/>: drawn over the cards (an end is nested in a card), else under them.</summary>
public sealed record RoutedLink(Link Link, IReadOnlyList<Pt> Points, LinkEnd A, LinkEnd B)
{
    public bool Over { get; init; }
    /// <summary>A cable of a bond: no label or speed tags of its own (the bond's first cable carries <see cref="Bond"/>).</summary>
    public bool InBond { get; init; }
    /// <summary>On the first cable of a bond: the ring and the bond's label.</summary>
    public BondMark? Bond { get; init; }
    /// <summary>A bond's other cable: how far its lane is from the first cable's route (to the right of its direction).</summary>
    public double Lane { get; init; }
    /// <summary>The label is placed (by the link router, and in the layout by <see cref="LinkLabels"/>): at <see cref="Label"/>,
    /// or nowhere when that is null (no free spot, or another link it runs together with carries it). False: the renderer
    /// places it on the longest stretch (a route as it is dragged).</summary>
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
/// are one bundle along the route of its first one (which is where a bond's hand-made route is stored).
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
        public required bool U;                   // both ends exit on the same side (side by side, or two ports of one card)
        // an end whose port's links leave at the other edge than this shape uses (PortAnchor.LeavesUp): the way from the port
        // round its card to Upper or Lower, which is then a point beside the card, level with the edge the shape uses
        public List<Pt>? UpperWrap, LowerWrap;
        public LinkEnd? UpperPort, LowerPort;     // … and the end at the port itself
        public bool Free;                         // no room for that way round: each end as its port has it, by the grid
        public bool Under => U && !Upper.FromAbove;   // … at the bottom: the route runs below the cards, else above them
        public bool OneCard => ReferenceEquals(UpperNode, LowerNode);
        public double Lane;
    }

    /// <param name="width">A cable's drawn width (for the room between the cables of a bond); null = 8 px.</param>
    public static List<RoutedLink> Route(Project p, IReadOnlyDictionary<string, NodeLayout> layouts, Func<Link, double>? width = null)
    {
        // a bond's other cables follow its first one: their own corners don't count (an old file may have some), placed ends do
        var followers = Bonds.Of(p).SelectMany(b => b.Members.Skip(1)).Select(m => m.Id).ToHashSet();
        bool Hand(Link c) => followers.Contains(c.Id) ? c.A.Placed || c.B.Placed : c.Manual;
        var pending = new List<Pending>();
        foreach (var c in p.Links.Where(l => l.PortToPort && p.Shows(l)))
        {
            if (!TryAnchor(layouts, c.A, out var la, out var pa) || !TryAnchor(layouts, c.B, out var lb, out var pb)) continue;
            var aTop = new LinkEnd(la.Abs(pa.Top), true, pa.OnRow, c.A.Node) { Opposite = la.Abs(pa.Bottom) };
            var aBot = new LinkEnd(la.Abs(pa.Bottom), false, pa.OnRow, c.A.Node) { Opposite = la.Abs(pa.Top) };
            var bTop = new LinkEnd(lb.Abs(pb.Top), true, pb.OnRow, c.B.Node) { Opposite = lb.Abs(pb.Bottom) };
            var bBot = new LinkEnd(lb.Abs(pb.Bottom), false, pb.OnRow, c.B.Node) { Opposite = lb.Abs(pb.Top) };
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
            // ports whose links leave on the side of their row (not a route made by hand, nor a bond's other cables, which
            // stay with its first one): a loop takes that side
            var fixedEnds = !Hand(c) && !followers.Contains(c.Id);
            var (fa, fb) = fixedEnds ? (pa.LeavesUp, pb.LeavesUp) : (null, null);
            bool Over(bool natural) => fa is { } f && (fb is null || fb == f) ? f : fa is null && fb is { } g ? g : natural;
            // two ports of one card: a loop outside the card, over its top when both jacks sit in a port row at the top, else under it
            if (ReferenceEquals(la, lb)) pending.Add(Over(pa.OnRow && pb.OnRow && !pa.Below && !pb.Below) ? Make(aTop, bTop, false, true) : Make(aBot, bBot, false, true));
            else if (lb.Y >= la.Y + la.Height - 1 || bTop.Point.Y > aBot.Point.Y + 30) pending.Add(Make(aBot, bTop, false, false));
            else if (la.Y >= lb.Y + lb.Height - 1 || aTop.Point.Y > bBot.Point.Y + 30) pending.Add(Make(bBot, aTop, true, false));
            // side by side: over the top, or under the bottom when both jacks sit in a port row at the bottom
            else pending.Add(Over(!(pa.Below && pb.Below)) ? Make(aTop, bTop, false, true) : Make(aBot, bBot, false, true));
            if (!fixedEnds) continue;
            // … and an end the shape has on the other edge goes round its card (see WrapEnds)
            var x = pending[^1];
            if (x.UpperAnchor.LeavesUp is { } up && up != x.Upper.FromAbove) x.UpperPort = x.Swapped ? (up ? bTop : bBot) : (up ? aTop : aBot);
            if (x.LowerAnchor.LeavesUp is { } low && low != x.Lower.FromAbove) x.LowerPort = x.Swapped ? (low ? aTop : aBot) : (low ? bTop : bBot);
        }

        var obstacles = layouts.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, Rect: n.Bounds.Inflate(6))).ToList();
        var under = WrapEnds(pending, obstacles);
        SlideEdgePorts(pending.Where(x => !Hand(x.Cable) && !followers.Contains(x.Cable.Id)).ToList());
        AssignLanes(pending.Where(x => !Hand(x.Cable) && !x.Free).ToList(), under);

        var occupied = new List<(Pt A, Pt B)>();
        var result = new List<RoutedLink>();
        // manual routes first (they are fixed), then the auto routes, innermost lanes first
        foreach (var x in pending.OrderBy(x => Hand(x.Cable) ? 0 : 1).ThenBy(x => Math.Abs(x.Lane - x.Upper.Point.Y)))
        {
            WorkBudget.Check();
            var (a, b) = x.Swapped ? (x.Lower, x.Upper) : (x.Upper, x.Lower);
            List<Pt> pts;
            if (Hand(x.Cable))
            {
                a = Placed(x.Cable.A, x.Swapped ? x.LowerNode : x.UpperNode, x.Swapped ? x.LowerAnchor : x.UpperAnchor, a);
                b = Placed(x.Cable.B, x.Swapped ? x.UpperNode : x.LowerNode, x.Swapped ? x.UpperAnchor : x.LowerAnchor, b);
                var wps = followers.Contains(x.Cable.Id) ? [] : x.Cable.Waypoints;
                pts = Clean(ThroughWaypoints(a.Point, b.Point, EffectiveWaypoints(a.Point, b.Point, wps)));
                // a port reached from the far side of its card (the card moved since): around the card, not across it
                var (na, nb) = x.Swapped ? (x.LowerNode, x.UpperNode) : (x.UpperNode, x.LowerNode);
                if (!ReferenceEquals(na, nb)) pts = AroundCard(AroundCard(pts, true, a.FromAbove, na.Bounds), false, b.FromAbove, nb.Bounds);
            }
            else
            {
                var blockers = obstacles.Where(o => o.Id != x.Upper.NodeId && o.Id != x.Lower.NodeId).Select(o => o.Rect).ToList();
                var best = Best(x, blockers, occupied);
                // round the cards of ends that leave on the side of their row, and those ends at their ports
                if (x.UpperWrap is not null || x.LowerWrap is not null)
                    best = Clean([.. x.UpperWrap ?? [], .. best, .. Enumerable.Reverse(x.LowerWrap ?? [])]);
                pts = x.Swapped ? [.. Enumerable.Reverse(best)] : best;
                var (upper, lower) = (x.UpperPort ?? x.Upper, x.LowerPort ?? x.Lower);
                (a, b) = x.Swapped ? (lower, upper) : (upper, lower);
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

    // ---------------------------------------------------------------- bonds: one bundle along the first cable's route

    /// <summary>Room between two cables of a bond besides their width: their knock-out outlines don't cover each other.</summary>
    private const double BondRoom = 4, BondStub = 16, BusStub = 18;

    /// <summary>
    /// A bond is drawn as one bundle. Automatic between a card and one below it: a bus (<see cref="Bus"/>). Otherwise, and
    /// always once its route was made by hand, its cables follow its first one's route.
    /// </summary>
    private static void SideBySide(Bond bond, List<RoutedLink> result, Func<Link, double> width, List<(string Id, Rect Rect)> obstacles)
    {
        var at = bond.Members.Select(m => result.FindIndex(r => r.Link.Id == m.Id)).Where(i => i >= 0).ToList();
        if (at.Count < 2) return;
        var w = at.Max(i => width(result[i].Link));
        // a bus fans out to each cable's own port: only where both cards show their port rows
        var rows = at.All(i => result[i].A.OnRow && result[i].B.OnRow);
        if (!result[at[0]].Link.Manual && rows && Bus(bond, at, result, w + BondRoom, w, obstacles)) return;
        Follow(bond.Text, at, result, w + BondRoom, w, [.. obstacles.Select(o => o.Rect)]);
    }

    /// <summary>
    /// A bond's cables laid along its first one's route (in <paramref name="members"/>, its route as it is being dragged), with
    /// the ring and the label (clear of <paramref name="cards"/> where it can be): what the canvas draws while a bond's route is
    /// edited by hand.
    /// </summary>
    public static List<RoutedLink> Follow(Bond bond, IReadOnlyList<RoutedLink> members, Func<Link, double> width, IReadOnlyList<Rect>? cards = null)
    {
        var result = members.ToList();
        var at = bond.Members.Select(m => result.FindIndex(r => r.Link.Id == m.Id)).Where(i => i >= 0).ToList();
        if (at.Count < 2) return result;
        var w = at.Max(i => width(result[i].Link));
        Follow(bond.Text, at, result, w + BondRoom, w, cards ?? []);
        return result;
    }

    /// <summary>
    /// The cables of a bond (<paramref name="at"/>: their places in <paramref name="result"/>, the first one's first) run tightly
    /// beside the first one, <paramref name="gap"/> px apart, along its whole route, and fan out to their own ports near the ends.
    /// Each gets a lane beside the first cable; of all ways to give them out (the first cable at an edge of the bundle or inside
    /// it), the one where they cross least, so they keep the order of their ports where those allow it. The first cable gets the
    /// ring and the label, across the bundle in the middle of the longest stretch they all share where the label is clear of the
    /// <paramref name="cards"/>. A route too short for that keeps each cable's own route.
    /// </summary>
    private static void Follow(string text, List<int> at, List<RoutedLink> result, double gap, double width, IReadOnlyList<Rect> cards)
    {
        var lead = result[at[0]];
        var n = at.Count;
        // each cable enters its port on a card from the side the first one does (the side the bundle comes from)
        LinkEnd Aligned(LinkEnd e)
        {
            var l = lead.A.NodeId == e.NodeId ? lead.A : lead.B;
            return e.OnRow && l.FromAbove != e.FromAbove && e.Opposite is { } o ? e with { Point = o, FromAbove = l.FromAbove, Opposite = e.Point } : e;
        }
        List<List<Pt>>? best = null;
        int[]? lanes = null;
        if (lead.Points.Count >= 2 && lead.A.NodeId != lead.B.NodeId)
        {
            var bestCost = double.MaxValue;
            var members = at.Skip(1).Select(i => result[i] with { A = Aligned(result[i].A), B = Aligned(result[i].B) }).ToList();
            foreach (var (i, m) in at.Skip(1).Zip(members)) result[i] = m;
            // the turns into the ports a little out from the card or close to it, a cable passing over its port dropping onto it
            // or turning back to it: whichever keeps the cables from crossing (the first of equals)
            foreach (var (choice, stub, drop) in LaneChoices(n - 1).SelectMany(c => new[] { (c, BondStub, true), (c, BondStub, false), (c, DropStub, true), (c, DropStub, false) }))
            {
                if (Paths(lead, members, choice, gap, stub, drop) is not { } paths) continue;
                var cost = BundleCost(lead, paths, members);
                if (cost < bestCost - 0.01) (bestCost, best, lanes) = (cost, paths, choice);
            }
        }
        if (best is not null)
            for (var k = 0; k < best.Count; k++)
            {
                // an end beside the first cable's (a card without a port row) is where its lane meets the card
                var m = result[at[k + 1]];
                var same = m.A.NodeId == lead.A.NodeId;
                var (pa, pb) = same ? (best[k][0], best[k][^1]) : (best[k][^1], best[k][0]);
                result[at[k + 1]] = m with { Points = best[k], InBond = true, Lane = lanes![k] * gap, A = m.A with { Point = pa }, B = m.B with { Point = pb } };
            }
        else
            foreach (var i in at.Skip(1)) result[i] = result[i] with { InBond = true };

        // the ring: across the bundle, on the longest part of a stretch where all the cables run side by side (past the
        // places where they fan out to their ports)
        var pts = lead.Points;
        if (pts.Count < 2) return;
        var last = pts.Count - 1;
        (Pt P, Pt Q) Shared(int i)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            if (best is null) return (p, q);
            var level = Math.Abs(p.Y - q.Y) < 0.5;
            double Along(Pt x) => level ? x.X : x.Y;
            var (lo, hi) = (Math.Min(Along(p), Along(q)), Math.Max(Along(p), Along(q)));
            for (var k = 0; k < best.Count && hi > lo; k++)
            {
                // the longest part of this cable beside the stretch, at its lane
                var (from, to) = (lo, lo);
                foreach (var (u, v) in best[k].Zip(best[k].Skip(1)))
                {
                    if ((Math.Abs(u.Y - v.Y) < 0.5) != level || Math.Abs((level ? Math.Abs(u.Y - p.Y) : Math.Abs(u.X - p.X)) - Math.Abs(lanes![k] * gap)) > 0.5) continue;
                    var (a, b) = (Math.Max(lo, Math.Min(Along(u), Along(v))), Math.Min(hi, Math.Max(Along(u), Along(v))));
                    if (b - a > to - from) (from, to) = (a, b);
                }
                (lo, hi) = (from, to);
            }
            return level ? (new Pt(lo, p.Y), new Pt(Math.Max(lo, hi), p.Y)) : (new Pt(p.X, lo), new Pt(p.X, Math.Max(lo, hi)));
        }
        var middle = lanes is null ? 0 : (Math.Min(0, lanes.Min()) + Math.Max(0, lanes.Max())) * gap / 2;
        var spread = best is null ? 0 : (n - 1) * gap;
        var labelWidth = TextMetrics.Width(text, BondMark.LabelSize, 500) + 12;
        // where the ring can go: the shared part of each stretch, moved to the middle of the bundle (the lanes are to the right
        // of the first cable's direction), and how far along the first cable's route it is
        var track = new List<BondMark.Stretch>();
        var along = 0.0;
        for (var i = 0; i < last; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            var (a, b) = Shared(i);
            if (Len(p, a) > Len(p, b)) (a, b) = (b, a);   // Shared gives the ends in coordinate order
            var (nx, ny) = Normal(p, q);
            Pt Mid(Pt x) => new(x.X + nx * middle, x.Y + ny * middle);
            track.Add(new BondMark.Stretch(Mid(a), Mid(b), along + Len(p, a), along + Len(p, b), Math.Abs(p.Y - q.Y) < 0.5));
            along += Len(p, q);
        }
        // the longest stretch where the label is clear of the cards: below a level stretch or right of an upright one, else on
        // the other side
        BondMark? mark = null;
        var bestScore = double.MaxValue;
        foreach (var t in track)
        {
            var len = t.To - t.From;
            var center = new Pt((t.P.X + t.Q.X) / 2, (t.P.Y + t.Q.Y) / 2);
            foreach (var flip in new[] { false, true })
            {
                var m = new BondMark(text, center, t.Level, spread / 2 + width / 2 + 4) { Middle = middle, LabelFlipped = flip, Track = track };
                var box = m.LabelBox(labelWidth);
                var clear = len >= 24 && !cards.Any(r => r.Intersects(box));
                var score = (clear ? 0 : 1_000_000) - len + (flip ? 0.5 : 0);
                if (score < bestScore) (bestScore, mark) = (score, m);
            }
        }
        // moved along the bundle by hand
        if (mark is not null && lead.Link.LabelAt is { } labelAt) mark = mark.Slide(labelAt * along, cards);
        result[at[0]] = lead with { InBond = true, Bond = mark };
    }

    /// <summary>
    /// The ways to give <paramref name="count"/> cables a lane beside the first one: lane 0 is the first cable's, the others a
    /// whole number of gaps to its right (positive) or left, all side by side. The first choice is all on the right in file order.
    /// </summary>
    private static IEnumerable<int[]> LaneChoices(int count)
    {
        // up to four besides the first: every order; more: file order, with the first cable at either edge
        List<int[]> orders = count <= 4 ? Permutations([.. Enumerable.Range(0, count)]) : [[.. Enumerable.Range(0, count)]];
        IEnumerable<int> shifts = count <= 4 ? Enumerable.Range(0, count + 1) : [0, count];
        foreach (var shift in shifts)
        {
            var window = Enumerable.Range(-shift, count + 1).Where(l => l != 0).ToArray();
            foreach (var order in orders) yield return [.. order.Select(o => window[o])];
        }
    }

    private static List<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1) return [items];
        var o = new List<int[]>();
        for (var i = 0; i < items.Length; i++)
            foreach (var rest in Permutations([.. items.Where((_, j) => j != i)]))
                o.Add([items[i], .. rest]);
        return o;
    }

    /// <summary>
    /// What a way of laying out a bond costs: crossings between its cables (most), a cable leaving its port into its own card,
    /// and stretches of two of them on top of each other.
    /// </summary>
    private static double BundleCost(RoutedLink lead, List<List<Pt>> paths, List<RoutedLink> members)
    {
        var all = paths.Prepend([.. lead.Points]).ToList();
        double cost = 0;
        for (var u = 0; u < all.Count; u++)
            for (var v = u + 1; v < all.Count; v++)
                for (var i = 0; i < all[u].Count - 1; i++)
                    for (var j = 0; j < all[v].Count - 1; j++)
                    {
                        if (Crosses(all[u][i], all[u][i + 1], all[v][j], all[v][j + 1])) cost += 100;
                        cost += Overlap(all[u][i], all[u][i + 1], all[v][j], all[v][j + 1]) * 10;
                    }
        // a cable that leaves or enters its port from inside its own card (each path runs from the cable's A end to its B end)
        static bool Inward(LinkEnd end, Pt port, Pt next) => (end.FromAbove ? port.Y - next.Y : next.Y - port.Y) < -0.5;
        for (var k = 0; k < paths.Count; k++)
        {
            var (m, path) = (members[k], paths[k]);
            if (path.Count < 2) continue;
            if (Inward(m.A, path[0], path[1])) cost += 1000;
            if (Inward(m.B, path[^1], path[^2])) cost += 1000;
        }
        return cost;
    }

    /// <summary>
    /// The routes of a bond's other cables for one choice of <paramref name="lanes"/> (in gaps beside the first cable's route):
    /// each runs in its lane and branches off to its own port near each end (see <see cref="BranchTo"/>). Where several turn
    /// off one stretch the same way, the one further out turns first, so the turns nest. Null when a cable can't share the
    /// route (it is too short, or its port can't be reached from its lane).
    /// </summary>
    private static List<List<Pt>>? Paths(RoutedLink lead, List<RoutedLink> members, int[] lanes, double gap, double stub, bool drop)
    {
        var lp = lead.Points;
        var laneOf = lanes.Select(l => Offset(lp, l * gap)).ToList();
        var back = laneOf.Select(l => Enumerable.Reverse(l).ToList()).ToList();
        // each cable's ends: (at the first cable's A card, at its B card)
        var ends = members.Select(m => m.A.NodeId == lead.A.NodeId ? (S: m.A, E: m.B) : (S: m.B, E: m.A)).ToList();
        var k0 = Enumerable.Range(0, members.Count).ToList();
        var first = k0.Select(k => BranchTo(back[k], ends[k].S, 0, gap, stub, drop)).ToList();
        var last = k0.Select(k => BranchTo(laneOf[k], ends[k].E, 0, gap, stub, drop)).ToList();
        if (first.Any(b => b is null) || last.Any(b => b is null)) return null;
        // nested turns: of the cables turning off the same stretch the same way, the one further that way turns first
        int Rank(List<Branch?> at, List<List<Pt>> lines, int k)
        {
            var b = at[k]!.Value;
            if (b.Turn == 0) return 0;
            double Out(int j) => lines[j][at[j]!.Value.Stretch].X * b.Turn;
            return k0.Count(j => j != k && at[j]!.Value.Turn == b.Turn && at[j]!.Value.Stretch == b.Stretch && Out(j) < Out(k) - 0.01);
        }
        var paths = new List<List<Pt>>();
        foreach (var k in k0)
        {
            var (ra, rb) = (Rank(first, back, k), Rank(last, laneOf, k));
            var a = ra == 0 ? first[k] : BranchTo(back[k], ends[k].S, ra, gap, stub, drop);
            var b = rb == 0 ? last[k] : BranchTo(laneOf[k], ends[k].E, rb, gap, stub, drop);
            if (a is not { } ba || b is not { } bb) return null;
            var lane = laneOf[k];
            // where the cable leaves its lane at the start, in the lane's direction
            var ja = lane.Count - 2 - ba.Stretch;
            var atA = Len(lane[ja], lane[ja + 1]) - ba.At;
            if (ja > bb.Stretch || (ja == bb.Stretch && atA > bb.At + 0.01)) return null;   // the two branches overlap
            var path = new List<Pt>(Enumerable.Reverse(ba.Tail));
            for (var i = ja + 1; i <= bb.Stretch; i++) path.Add(lane[i]);
            path.AddRange(bb.Tail);
            var clean = Clean(path);
            if (members[k].A.NodeId != lead.A.NodeId) clean.Reverse();
            paths.Add(clean);
        }
        return paths;
    }

    /// <summary>
    /// How a cable leaves its lane (which ends at the card) for its port: from stretch
    /// <see cref="Stretch"/>, <see cref="At"/> px along it, then through <see cref="Tail"/> (ending at the port). <see cref="Turn"/>:
    /// the way it turns across (-1 left, 1 right, 0 none).
    /// </summary>
    private readonly record struct Branch(int Stretch, double At, List<Pt> Tail, int Turn);

    /// <summary>The shortest stretch into a port on a port row when a cable drops onto it from its lane; and the shortest
    /// stretch between two turns the opposite way (shorter is a hairpin).</summary>
    private const double DropStub = 8, Hairpin = 30;

    /// <summary>
    /// Where a bond cable leaves its lane for its own port <paramref name="end"/>, as late as it can: on a card without a port
    /// row it doesn't (it meets the card beside the first cable). Else, from the end of the lane backwards, the first stretch it
    /// can leave so that it only moves toward its port, with at most two turns and never back the way it came: straight on
    /// when the lane is in line with the port, down onto the port from a stretch that passes over it, or across from a stretch
    /// running toward the card, <paramref name="stub"/> px out from the card (<paramref name="rank"/> gaps further, so turns
    /// nest), then into the port. Null when there is no such stretch.
    /// </summary>
    private static Branch? BranchTo(List<Pt> lane, LinkEnd end, int rank, double gap, double stub, bool drop)
    {
        var last = lane.Count - 1;
        if (last < 1) return null;
        if (!end.OnRow) return new Branch(last - 1, Len(lane[last - 1], lane[last]), [lane[last]], 0);
        var s = end.FromAbove ? 1 : -1;   // the way into the card, along y
        var e = end.Point;
        for (var j = last - 1; j >= 0; j--)
        {
            var (p, q) = (lane[j], lane[j + 1]);
            if (Math.Abs(p.Y - q.Y) < 0.5)
            {
                // down (or up) onto the port from where the stretch passes over it
                if (e.X < Math.Min(p.X, q.X) - 0.5 || e.X > Math.Max(p.X, q.X) + 0.5 || (e.Y - p.Y) * s < DropStub) continue;
                return new Branch(j, Math.Abs(e.X - p.X), [new Pt(e.X, p.Y), e], 0);
            }
            if ((q.Y - p.Y) * s <= 0 || (e.Y - p.Y) * s < DropStub) continue;   // a stretch away from the card, or past the port
            var dir = Math.Abs(e.X - p.X) < 0.5 ? 0 : Math.Sign(e.X - p.X);
            if (dir == 0) return new Branch(j, Math.Min(Len(p, q), (e.Y - p.Y) * s), [e], 0);   // in line: straight in
            var t = Math.Min(q.Y * s, e.Y * s - stub) - rank * gap;
            // the lane came across the same way just before: on across from its corner, no little step down and across again
            if (drop && t - p.Y * s < Hairpin && j > 0 && Math.Abs(lane[j - 1].Y - p.Y) < 0.5 && Math.Sign(p.X - lane[j - 1].X) == dir) t = p.Y * s;
            if (t < p.Y * s) continue;
            // not back the way the lane came across: not right after it turned toward the card (a hairpin), and not when it
            // passed over the port (it drops onto it from there instead)
            var back = j > 0 && Math.Abs(lane[j - 1].Y - p.Y) < 0.5 && Math.Sign(p.X - lane[j - 1].X) == -dir;
            if (back && (t - p.Y * s < Hairpin || (drop && Math.Abs(lane[j - 1].X - p.X) >= Math.Abs(e.X - p.X)))) continue;
            var y = t * s;
            return new Branch(j, (y - p.Y) * s, [new Pt(p.X, y), new Pt(e.X, y), e], dir);
        }
        return null;
    }

    /// <summary>
    /// A line moved <paramref name="d"/> px across, to the right of its direction (y pointing down): each point moves along the
    /// normals of the stretches it joins, so every moved stretch runs parallel to its original at that distance. The middle of
    /// a bond is its first cable's route moved by <see cref="BondMark.Middle"/>.
    /// </summary>
    public static List<Pt> Offset(IReadOnlyList<Pt> pts, double d)
    {
        if (pts.Count < 2) return [.. pts];
        var moved = new List<Pt>(pts.Count);
        for (var i = 0; i < pts.Count; i++)
        {
            // the stretches before and after the point (an end continues its one stretch)
            var n1 = i > 0 ? Normal(pts[i - 1], pts[i]) : Normal(pts[0], pts[1]);
            var n2 = i < pts.Count - 1 ? Normal(pts[i], pts[i + 1]) : Normal(pts[^2], pts[^1]);
            var turn = Math.Abs(n1.X - n2.X) + Math.Abs(n1.Y - n2.Y) > 0.5;
            moved.Add(turn
                ? new Pt(pts[i].X + (n1.X + n2.X) * d, pts[i].Y + (n1.Y + n2.Y) * d)
                : new Pt(pts[i].X + n1.X * d, pts[i].Y + n1.Y * d));
        }
        return moved;
    }

    private static double Len(Pt p, Pt q) => Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);

    private static Pt Unit(Pt p, Pt q)
    {
        var len = Math.Max(0.001, Len(p, q));
        return new Pt((q.X - p.X) / len, (q.Y - p.Y) / len);
    }

    /// <summary>The unit vector across a stretch (to its right in the direction p → q, y pointing down).</summary>
    private static (double X, double Y) Normal(Pt p, Pt q)
    {
        var len = Math.Max(0.001, Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y));
        return (-(q.Y - p.Y) / len, (q.X - p.X) / len);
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
        // the middle of the bundle, across the first cable's lane (its longest stretch)
        var leadPts = result[at[0]].Points;
        var (lp, lq) = Enumerable.Range(0, leadPts.Count - 1).Select(i => (leadPts[i], leadPts[i + 1])).MaxBy(t => Len(t.Item1, t.Item2));
        var shift = (middle - lp.X) * Normal(lp, lq).X;
        // the ring's track: the lanes' run between the turns, along the first cable's route
        var total = RouteLabel.Length(leadPts);
        var (from, to) = (RouteLabel.Fraction(leadPts, new Pt(lp.X, top)) * total, RouteLabel.Fraction(leadPts, new Pt(lp.X, bottom)) * total);
        var run = from <= to ? new BondMark.Stretch(new Pt(middle, top), new Pt(middle, bottom), from, to, false)
                             : new BondMark.Stretch(new Pt(middle, bottom), new Pt(middle, top), to, from, false);
        var mark = new BondMark(bond.Text, new Pt(middle, (top + bottom) / 2), false, span / 2 + width / 2 + 4) { Middle = shift, Track = [run] };
        if (lead.Link.LabelAt is { } labelAt) mark = mark.Slide(labelAt * total, [.. obstacles.Select(o => o.Rect)]);
        result[at[0]] = result[at[0]] with { Bond = mark };
        return true;
    }

    // ---------------------------------------------------------------- ends that leave on the side of their row

    /// <summary>
    /// The ends whose port's links leave at the other edge of their card than the route's shape uses (an upper row's port and
    /// a card below): each leaves its port at its own edge, turns to the nearer side of its card for the other end and runs
    /// past the card there, to a point level with the edge the shape uses; the route goes on from that point as from a port
    /// there. The ways round one card nest, a port nearer the card's side turning closer to the card, so they don't cross.
    /// Where other cards leave no room for that, even with the lanes closer together, the whole route is found on the grid.
    /// </summary>
    /// <returns>Per card, how many lanes under its bottom edge those ways (and the loops there) take.</returns>
    private static Dictionary<string, int> WrapEnds(List<Pending> pending, List<(string Id, Rect Rect)> obstacles)
    {
        var under = new Dictionary<string, int>();
        // the lanes beside a card are shared by the ways round from its top and from its bottom
        var beside = new Dictionary<(NodeLayout, bool Left), int>();
        var ends = pending.SelectMany(x => new[] { (X: x, Upper: true, Port: x.UpperPort), (X: x, Upper: false, Port: x.LowerPort) })
            .Where(e => e.Port is not null)
            .Select(e => (e.X, e.Upper, Port: e.Port!.Value, Node: e.Upper ? e.X.UpperNode : e.X.LowerNode, Other: e.Upper ? e.X.Lower : e.X.Upper)).ToList();
        foreach (var grp in ends.GroupBy(e => (e.Node, e.Port.FromAbove)).OrderBy(g => g.Key.FromAbove ? 0 : 1))
        {
            var (node, up) = grp.Key;
            var card = node.Bounds;
            // past the left or the right side of the card: the shorter way to the other end
            var sided = grp.Select(e =>
            {
                var (px, ox) = (e.Port.Point.X, e.Other.Point.X);
                return (E: e, Left: px - card.X + Math.Abs(card.X - ox) <= card.Right - px + Math.Abs(card.Right - ox));
            }).ToList();
            var left = sided.Where(s => s.Left).OrderBy(s => s.E.Port.Point.X).Select(s => s.E).ToList();
            var right = sided.Where(s => !s.Left).OrderByDescending(s => s.E.Port.Point.X).Select(s => s.E).ToList();
            // the lanes along the edge: past those of the loops that leave the card there; the two sides' lanes apart where
            // their runs along the edge would meet
            var loops = pending.Count(x => x.U && x.Upper.FromAbove == up && x.UpperPort is null && x.LowerPort is null
                && (ReferenceEquals(x.UpperNode, node) || ReferenceEquals(x.LowerNode, node)));
            var first = up ? Math.Max(loops, 1) : loops;   // at the top: above the card's tab
            var meet = left.Count > 0 && right.Count > 0 && left[^1].Port.Point.X > right[^1].Port.Point.X;
            var others = obstacles.Where(o => o.Id != node.Node.Id).Select(o => o.Rect).ToList();
            var (leftFrom, rightFrom) = (beside.GetValueOrDefault((node, true)), beside.GetValueOrDefault((node, false)));
            List<Pt> Way(LinkEnd port, bool toLeft, int side, int edge, double gap)
            {
                var y = up ? port.Point.Y - UGap - edge * gap : port.Point.Y + UGap + edge * gap;
                var x = toLeft ? card.X - Clear - (leftFrom + side) * gap : card.Right + Clear + (rightFrom + side) * gap;
                return [port.Point, new Pt(port.Point.X, y), new Pt(x, y), new Pt(x, port.Opposite!.Value.Y)];
            }
            var ways = new List<((Pending X, bool Upper, LinkEnd Port, NodeLayout Node, LinkEnd Other) E, List<Pt> Pts)>();
            foreach (var gap in new[] { LaneGap, 12.0, 8.0 })
            {
                ways = [.. left.Select((e, i) => (e, Way(e.Port, true, i, first + i, gap))),
                        .. right.Select((e, i) => (e, Way(e.Port, false, i, first + i + (meet ? left.Count : 0), gap)))];
                if (!ways.Any(w => Hits(w.Pts, others))) break;
            }
            beside[(node, true)] = leftFrom + left.Count;
            beside[(node, false)] = rightFrom + right.Count;
            if (!up) under[node.Node.Id] = first + (meet ? left.Count + right.Count : Math.Max(left.Count, right.Count));
            foreach (var (e, pts) in ways)
            {
                if (e.X.Free || Hits(pts, others))
                {
                    // no room beside the card: both ends at their ports, on their own edges
                    e.X.Free = true;
                    e.X.Upper = e.X.UpperPort ?? e.X.Upper;
                    e.X.Lower = e.X.LowerPort ?? e.X.Lower;
                    continue;
                }
                var end = new LinkEnd(pts[^1], !up, false, e.Port.NodeId);
                if (e.Upper) (e.X.Upper, e.X.UpperWrap) = (end, pts);
                else (e.X.Lower, e.X.LowerWrap) = (end, pts);
            }
        }
        // a route found on the grid has no ways round of its own
        foreach (var x in pending.Where(x => x.Free)) (x.UpperWrap, x.LowerWrap) = (null, null);
        return under;
    }

    private static bool Hits(List<Pt> pts, List<Rect> cards) =>
        Enumerable.Range(0, pts.Count - 1).Any(i => cards.Any(r => SegmentHits(pts[i], pts[i + 1], r)));

    // ---------------------------------------------------------------- edge ports slide towards their peer

    private static void SlideEdgePorts(List<Pending> list)
    {
        var ends = new List<(Pending P, bool Upper)>();
        foreach (var x in list)
        {
            ends.Add((x, true));
            ends.Add((x, false));
        }
        foreach (var grp in ends.GroupBy(e => (Node: e.Upper ? e.P.Upper.NodeId : e.P.Lower.NodeId, Top: (e.Upper ? e.P.Upper : e.P.Lower).FromAbove)))
        {
            var items = grp.Select(e =>
            {
                var end = e.Upper ? e.P.Upper : e.P.Lower;
                var anchor = e.Upper ? e.P.UpperAnchor : e.P.LowerAnchor;
                var node = e.Upper ? e.P.UpperNode : e.P.LowerNode;
                var range = end.FromAbove ? anchor.SlideTop : anchor.SlideBottom;
                var other = e.Upper ? e.P.Lower : e.P.Upper;
                // (two ports of one card stay where they are: each would slide to the other's place)
                return (e, end, range, node, Want: range is { } r && !e.P.OneCard ? Math.Clamp(other.Point.X, node.X + r.Min, node.X + r.Max) : end.Point.X);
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

    /// <param name="under">Per card, the lanes under its bottom edge that are taken (see <see cref="WrapEnds"/>).</param>
    private static void AssignLanes(List<Pending> list, Dictionary<string, int> under)
    {
        foreach (var grp in list.GroupBy(x => (x.Upper.NodeId, x.U, x.Under)))
        {
            var g = grp.ToList();
            if (grp.Key.U)
            {
                var ordered = g.OrderBy(x => Math.Abs(x.Lower.Point.X - x.Upper.Point.X)).ToList();
                for (var i = 0; i < ordered.Count; i++)
                    ordered[i].Lane = grp.Key.Under ? UEdge(ordered[i]) + UGap + i * LaneGap : UEdge(ordered[i]) - UGap - i * LaneGap;
                continue;
            }
            var left = g.Where(x => x.Lower.Point.X < x.Upper.Point.X - 0.5).OrderBy(x => x.Upper.Point.X).ThenByDescending(x => x.Lower.Point.X).ToList();
            var right = g.Where(x => x.Lower.Point.X > x.Upper.Point.X + 0.5).OrderByDescending(x => x.Upper.Point.X).ThenBy(x => x.Lower.Point.X).ToList();
            var straight = g.Where(x => Math.Abs(x.Lower.Point.X - x.Upper.Point.X) <= 0.5);
            var lanes = left.Concat(right).ToList();
            foreach (var s in straight) s.Lane = (s.Upper.Point.Y + s.Lower.Point.Y) / 2;
            if (lanes.Count == 0) continue;
            var top = lanes.Min(x => x.Upper.Point.Y) + under.GetValueOrDefault(grp.Key.NodeId) * LaneGap;
            var bottom = lanes.Min(x => x.Lower.Point.Y);
            var gap = lanes.Count > 1 ? Math.Min(LaneGap, Math.Max(6, (bottom - top - 2 * FirstLane) / (lanes.Count - 1))) : 0;
            for (var i = 0; i < lanes.Count; i++)
                lanes[i].Lane = Math.Min(top + FirstLane + i * gap, (top + bottom) / 2 + i * gap);
        }
    }

    /// <summary>The height a side-by-side route starts from: the upper of its ends (the lower when it runs below the cards);
    /// between two ports of one card, that card's edge, so the loop is outside the card and its tab.</summary>
    private static double UEdge(Pending x)
    {
        var (a, b) = (x.Upper.Point.Y, x.Lower.Point.Y);
        if (x.Under) return x.OneCard ? Math.Max(Math.Max(a, b), x.UpperNode.Bounds.Bottom) : Math.Max(a, b);
        return x.OneCard ? Math.Min(Math.Min(a, b), x.UpperNode.Bounds.Y) : Math.Min(a, b);
    }

    // ---------------------------------------------------------------- candidates and scoring

    private static List<Pt> Best(Pending x, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        var a = x.Upper.Point;
        var b = x.Lower.Point;
        if (x.Free) return Around(x, a, b, blockers, occupied) ?? Clean([a, new Pt(a.X, (a.Y + b.Y) / 2), new Pt(b.X, (a.Y + b.Y) / 2), b]);
        var candidates = new List<List<Pt>>();

        if (x.U)
        {
            var edge = UEdge(x);
            var between = blockers.Where(r => r.Right > Math.Min(a.X, b.X) && r.X < Math.Max(a.X, b.X));
            var ys = x.Under
                ? new[] { x.Lane, edge + UGap }.Concat(between.Where(r => r.Y > edge).Select(r => r.Bottom + Clear))
                : new[] { x.Lane, edge - UGap }.Concat(between.Where(r => r.Bottom < edge).Select(r => r.Y - Clear));
            foreach (var y in ys) candidates.Add([a, new Pt(a.X, y), new Pt(b.X, y), b]);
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
        // every candidate runs through a card: the cheapest way round it on a grid
        if (bestScore >= Blocked && Around(x, a, b, blockers, occupied) is { } way && Score(way, blockers, occupied) < bestScore) best = way;
        return best ?? Clean([a, new Pt(a.X, x.Lane), new Pt(b.X, x.Lane), b]);
    }

    private const double Blocked = 100_000;

    /// <summary>A way from <paramref name="a"/> to <paramref name="b"/> round every card (also the two it joins), or null.</summary>
    private static List<Pt>? Around(Pending x, Pt a, Pt b, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        var upper = x.UpperNode.Bounds.Inflate(6);
        var lower = x.LowerNode.Bounds.Inflate(6);
        var walls = new List<Rect>(blockers) { upper };
        if (!ReferenceEquals(x.UpperNode, x.LowerNode)) walls.Add(lower);
        // out of each port to just past its card's edge, on the side the end is on: the upper one down, into the lower one
        // from above (side by side: both up, or both down)
        var (up, above) = (x.Upper.FromAbove, x.Lower.FromAbove);
        var from = up ? a with { Y = Math.Min(a.Y - 24, upper.Y - 12) } : a with { Y = Math.Max(a.Y + 24, upper.Bottom + 12) };
        var to = above ? b with { Y = Math.Min(b.Y - 24, lower.Y - 12) } : b with { Y = Math.Max(b.Y + 24, lower.Bottom + 12) };
        var mid = OrthoGrid.Find(from, up ? OrthoGrid.Heading.Up : OrthoGrid.Heading.Down, to, above ? OrthoGrid.Heading.Down : OrthoGrid.Heading.Up, walls, Clear, occupied,
            new OrthoGrid.Costs(Bend: 30, Beside: 4, Near: 3, Crossing: 25));
        return mid is null ? null : Clean([a, .. mid, b]);
    }

    private static double Score(List<Pt> pts, List<Rect> blockers, List<(Pt A, Pt B)> occupied)
    {
        double score = 0;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            score += Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y);
            foreach (var r in blockers)
                if (SegmentHits(p, q, r)) score += Blocked;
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

    /// <summary>
    /// The ends a hand-made route of the cable <paramref name="c"/> runs between, from the edges and spots its ends store (an
    /// end with neither leaves its port at the bottom); null when a port isn't drawn.
    /// </summary>
    public static (LinkEnd A, LinkEnd B)? HandEnds(IReadOnlyDictionary<string, NodeLayout> layouts, Link c)
    {
        if (!TryAnchor(layouts, c.A, out var la, out var pa) || !TryAnchor(layouts, c.B, out var lb, out var pb)) return null;
        static LinkEnd Below(NodeLayout l, PortAnchor an, string node) => new(l.Abs(an.Bottom), false, an.OnRow, node);
        return (Placed(c.A, la, pa, Below(la, pa, c.A.Node)), Placed(c.B, lb, pb, Below(lb, pb, c.B.Node)));
    }

    /// <summary>A hand-placed end: the chosen card edge and, for ports without a port row, the spot along it.</summary>
    private static LinkEnd Placed(PortRef r, NodeLayout node, PortAnchor anchor, LinkEnd auto)
    {
        var top = r.Side switch { PortSide.Top => true, PortSide.Bottom => false, _ => auto.FromAbove };
        var pt = node.Abs(top ? anchor.Top : anchor.Bottom);
        if (r.Side is null && r.At is null) pt = auto.Point;
        else if (r.At is { } at && (top ? anchor.SlideTop : anchor.SlideBottom) is { } range)
            pt = pt with { X = node.X + Math.Clamp(at, range.Min, range.Max) };
        return new LinkEnd(pt, top, anchor.OnRow, r.Node) { Opposite = node.Abs(top ? anchor.Bottom : anchor.Top) };
    }

    /// <summary>
    /// A route whose first leg from a port (at the start, or at the end when <paramref name="atStart"/> is false) runs into the
    /// port's own card (the port on its bottom edge and the route coming from above, or the other way round): it leaves the
    /// port on its own side instead and goes around the card, past the side the route comes from.
    /// </summary>
    public static List<Pt> AroundCard(List<Pt> pts, bool atStart, bool up, Rect card)
    {
        if (pts.Count < 3) return pts;
        var path = atStart ? pts : [.. Enumerable.Reverse(pts)];
        var (e, next, beyond) = (path[0], path[1], path[2]);
        if (Math.Abs(next.X - e.X) > 0.5 || (up ? next.Y <= e.Y + 0.5 : next.Y >= e.Y - 0.5)) return pts;
        var yOut = up ? card.Y - RouteEdit.Stub : card.Y + card.H + RouteEdit.Stub;
        var x = beyond.X < card.X + card.W / 2 ? card.X - RouteEdit.Stub : card.X + card.W + RouteEdit.Stub;
        List<Pt> around = [e, new Pt(e.X, yOut), new Pt(x, yOut), new Pt(x, next.Y), .. path.Skip(2)];
        if (!atStart) around.Reverse();
        return Clean(around);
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
