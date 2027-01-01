using System.Runtime.InteropServices;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>A link's label, placed by the router: where it goes ("middle" = centred on the line, "start" = right of it).</summary>
public readonly record struct LabelSpot(double X, double Y, string Anchor);

/// <summary>
/// The second router, for links that don't go from port to port (power, Wi-Fi, flows, and console or tunnel links with an end
/// on a card). Each end is the rectangle of its node: a card, or a zone or chip inside one.
/// <list type="bullet">
/// <item>Two boxes that line up are joined by a straight line, at a spot no other link uses.</item>
/// <item>Otherwise every way out of both ends (each side of a card; a chip from the side, by the gap beside its column) is joined
/// by orthogonal candidates, and the cheapest wins: crossing a card, a chip or a card's text costs most, then length, bends and
/// running along another link (of another kind or not) or close beside a card: a line keeps 12 px from the cards it passes, or
/// takes the middle of a narrower gap. Ends spread along an edge instead of sharing a point.</item>
/// <item>Links of one kind (and link type) from one node with the same label and network (Wi-Fi to three clients) form a bundle: they leave
/// together, share a trunk and fan out near their ends, with the label drawn once.</item>
/// <item>A label goes on the longest stretch where it covers no card, chip or other label; with no such stretch it is left out.
/// (Once the cables are routed too, <see cref="LinkLabels"/> gives links that run together one label and keeps labels apart.)</item>
/// </list>
/// Every edit routes again, in the browser too, so the search is kept cheap: the most promising ways out first, candidates
/// dropped on length and bends before anything dearer is checked, and nothing allocated for a candidate that loses.
/// A named port is a fixed end, as on a cable. Hand-made routes (waypoints, placed ends) are kept.
/// </summary>
public static class LinkRouter
{
    /// <summary>The stub a line leaves an edge with, and the distance it keeps from a box it goes round.</summary>
    private const double Gap = 24;
    /// <summary>The stub a line leaves a box in a card with, towards another box of the card (the gaps between them are narrower).</summary>
    private const double BoxStub = 16;
    /// <summary>Distance between ends that share an edge, and between lines side by side.</summary>
    private const double Spread = 14;
    /// <summary>Ends keep this far from a corner (cards have rounded corners).</summary>
    private const double Inset = 12;
    private const double Cross = 100_000, Bend = 40, UsedEnd = 600;
    /// <summary>
    /// A line keeps this far from the cards it passes, or it looks like the card's frame (a selection): closer costs
    /// <see cref="Hug"/> × (Clear − distance)² per px, so in a narrower gap the middle is cheapest.
    /// </summary>
    private const double Clear = 12, Hug = 0.1;
    /// <summary>Lines closer than this side by side look like one; that costs <see cref="Beside"/> per px (other than a bundle's own).</summary>
    private const double Near = 8, Beside = 30;
    /// <summary>A route that runs longer than this beside other links (px) is tried again on a grid.</summary>
    private const double Crowded = 120;

    private enum Dir { None, Up, Down, Left, Right }

    /// <summary>One end: the box it sits on (diagram coordinates), or a fixed port anchor; then the point the route chose.</summary>
    private sealed class End
    {
        public required PortRef Ref;
        public required Rect Box;
        public required string Card;
        public required bool Nested;
        public bool Item;
        /// <summary>A box in a card: to another box of the same card, it is left and reached on any side, as a card.</summary>
        public bool CardBox;
        public NodeLayout? Layout;
        public PortAnchor? Anchor;
        public PortSide Side;
        public Pt Point;
    }

    private sealed class Pending
    {
        public required Link Link;
        public required End A, B;
        public List<Pt>? Path;
        /// <summary>Members of one bundle share this list (the first is the one that carries the label).</summary>
        public List<Pending>? Bundle;
        public Approach? FromA;
        public LabelSpot? Label;
    }

    /// <summary>A way out of an end: where it touches the box, and the stretch from there to a point outside (attach first).</summary>
    private sealed record Approach(Pt Attach, PortSide Side, List<Pt> Tail, Dir Out, double Cost, bool Inner);

    private sealed class Scene
    {
        public required List<(string Id, Rect Rect)> Cards;
        public required IReadOnlyDictionary<string, NodeLayout> Layouts;
        private readonly Dictionary<string, List<(string Id, Rect Rect)>> _inner = [];

        /// <summary>Inside a card: chips, zones' headings, header text, tiles, jacks (diagram coordinates).</summary>
        public List<(string Id, Rect Rect)> Inner(string card)
        {
            if (_inner.TryGetValue(card, out var list)) return list;
            list = Layouts.TryGetValue(card, out var n)
                ? [.. n.Regions.Where(r => r.Kind is "item" or "block").Select(r => (r.Id, n.Abs(r.Rect)))]
                : [];
            _inner[card] = list;
            return list;
        }
        public readonly List<(Pt A, Pt B, Pending? Owner)> Occupied = [];
        public readonly HashSet<(double, double)> UsedEnds = [];
        public readonly List<Rect> Labels = [];
        /// <summary>The middles of the gaps between two cards too narrow for a lane <see cref="Clear"/> from both: x of the gaps
        /// side by side, y of the gaps one above the other.</summary>
        public List<double> GapXs = [], GapYs = [];
        /// <summary>Lanes <see cref="Near"/> beside those middles where that still keeps <see cref="Clear"/> from both cards: a
        /// second link through the gap.</summary>
        public List<double> SideXs = [], SideYs = [];
    }

    public static List<RoutedLink> Route(RenderContext ctx, IReadOnlyDictionary<string, NodeLayout> layouts, IReadOnlyList<RoutedLink>? cables = null)
    {
        var p = ctx.Project;
        var list = new List<Pending>();
        foreach (var link in p.Links)
        {
            if (link.PortToPort || !p.Shows(link)) continue;
            if (Resolve(p, layouts, link.A) is not { } a || Resolve(p, layouts, link.B) is not { } b) continue;
            list.Add(new Pending { Link = link, A = a, B = b });
        }
        var scene = new Scene
        {
            Cards = [.. layouts.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, n.Bounds))],
            Layouts = layouts,
        };
        foreach (var c in cables ?? []) Take(scene, c.Points, null);
        Gaps(scene);

        // hand-made routes are fixed
        foreach (var x in list.Where(x => x.Link.Manual))
        {
            DefaultEnds(x);
            Place(x.A, x.Link.A);
            Place(x.B, x.Link.B);
            x.Path = CableRouter.Clean(CableRouter.ThroughWaypoints(x.A.Point, x.B.Point,
                CableRouter.EffectiveWaypoints(x.A.Point, x.B.Point, x.Link.Waypoints)));
            Take(scene, x.Path, x);
        }
        var auto = list.Where(x => !x.Link.Manual).ToList();
        // bundles: the same kind (and link type) from the same node (and port) with the same label and network
        foreach (var g in auto.GroupBy(x => (x.A.Ref.Node, x.A.Anchor, x.Link.Kind, x.Link.Type, x.Link.Label, x.Link.Vlan)).Where(g => g.Count() > 1))
        {
            var members = g.ToList();
            foreach (var m in members) m.Bundle = members;
        }
        // straight lines first (they have the least choice), then an end inside its own box, then everything else, bundles together
        // a bundle's later members only go straight when its first one could not (then they all share its way out)
        foreach (var x in auto.Where(x => x.Bundle is null || x.Bundle[0] == x || x.Bundle[0].Path is null))
        {
            WorkBudget.Check();
            TryStraight(x, scene);
        }
        foreach (var x in auto.Where(x => x.Path is null && (Holds(x.A.Box, x.B.Box) || Holds(x.B.Box, x.A.Box)))) Bracket(x, scene);
        foreach (var x in auto.Where(x => x.Path is null).OrderBy(x => x.Bundle is null ? auto.IndexOf(x) : auto.IndexOf(x.Bundle[0])))
            BestPath(x, scene);
        foreach (var x in list)
        {
            WorkBudget.Check();
            PlaceLabel(ctx, x, scene);
        }

        return [.. list.Select(x => new RoutedLink(x.Link, x.Path!, EndOf(x.A), EndOf(x.B))
        {
            Over = x.A.Nested || x.B.Nested,
            Label = x.Label,
            LabelPlaced = true,
        })];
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
            var anchor = nl.Anchor(r);
            return new End { Ref = r, Box = nl.Bounds, Card = nl.Node.Id, Nested = false, Layout = nl, Anchor = anchor };
        }
        var top = DiagramLayout.TopLevelOf(p, r.Node);
        if (!layouts.TryGetValue(top, out var tl) || tl.Regions.FirstOrDefault(x => x.Id == r.Node) is not { } region) return null;
        return new End { Ref = r, Box = tl.Abs(region.Rect), Card = top, Nested = true, Item = region.Kind == "item" && !region.Box, CardBox = region.Box, Layout = tl };
    }

    // ---------------------------------------------------------------- edges

    /// <summary>The highest point a line may touch the left or right edge: below a device's folder tab.</summary>
    private static double SideTop(End e) =>
        e.Box.Y + (!e.Nested && e.Layout is { BodyTop: > 0 } l ? l.BodyTop : 0) + Math.Min(Inset, e.Box.H / 2);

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

    /// <summary>
    /// Where a hand-made route of <paramref name="link"/> (any link but a cable) starts and ends, and on which edges: from the
    /// edges and spots its ends store, else the facing top and bottom edges (an end on a port: the port's top or bottom,
    /// whichever faces the other end). Null when an end isn't drawn.
    /// </summary>
    public static (Pt A, PortSide SideA, Pt B, PortSide SideB)? HandEnds(Project p, IReadOnlyDictionary<string, NodeLayout> layouts, Link link)
    {
        if (Resolve(p, layouts, link.A) is not { } a || Resolve(p, layouts, link.B) is not { } b) return null;
        var x = new Pending { Link = link, A = a, B = b };
        DefaultEnds(x);
        Place(x.A, link.A);
        Place(x.B, link.B);
        return (x.A.Point, x.A.Side, x.B.Point, x.B.Side);
    }

    /// <summary>Ends of a hand-made route without a placed side: the facing top and bottom edges, as before it was edited.</summary>
    private static void DefaultEnds(Pending x)
    {
        var down = x.A.Box.Cy <= x.B.Box.Cy;
        SetEnd(x.A, down ? PortSide.Bottom : PortSide.Top, x.A.Box.Cx);
        SetEnd(x.B, down ? PortSide.Top : PortSide.Bottom, x.B.Box.Cx);
    }

    private static void SetEnd(End e, PortSide side, double along)
    {
        if (e.Anchor is { } an && e.Layout is { } l)
        {
            e.Side = side == PortSide.Top ? PortSide.Top : PortSide.Bottom;
            e.Point = l.Abs(e.Side == PortSide.Top ? an.Top : an.Bottom);
            return;
        }
        e.Side = side;
        e.Point = EdgePoint(e, side, along);
    }

    /// <summary>A hand-placed end: the stored edge and spot, else the default one.</summary>
    private static void Place(End e, PortRef r)
    {
        if (e.Anchor is not null && r.Outlet is not null && r.Side is PortSide.Top or PortSide.Bottom)
            SetEnd(e, r.Side.Value, 0);
        if (e.Anchor is not null || r.Side is not { } side) return;
        e.Side = side;
        var r0 = e.Box;
        var along = side is PortSide.Left or PortSide.Right ? r0.Y + (r.At ?? r0.H / 2) : r0.X + (r.At ?? r0.W / 2);
        e.Point = EdgePoint(e, side, along);
    }

    // ---------------------------------------------------------------- what a link must keep off

    /// <summary>
    /// Cards a link runs past, and inside the cards its ends sit in, the chips and text it must not cross (not its own ends).
    /// <paramref name="inside"/>: the cards a route between two things in one card may run through (it stays inside).
    /// </summary>
    private static List<Rect> Blockers(Pending x, Scene s, bool inside)
    {
        var list = new List<Rect>();
        foreach (var (id, r) in s.Cards)
        {
            var nestedHere = (x.A.Nested && x.A.Card == id) || (x.B.Nested && x.B.Card == id);
            if (nestedHere && inside) continue;
            // keep a little clear of the cards it passes (not of its own: it starts and ends on their edges)
            var own = id == x.A.Card || id == x.B.Card;
            list.Add(own ? r : r.Inflate(5));
        }
        // (not the guest card an end is inside of, a VM around its pool: the link leaves through it)
        foreach (var card in new[] { x.A, x.B }.Where(e => e.Nested).Select(e => e.Card).Distinct())
            list.AddRange(s.Inner(card).Where(i => i.Id != x.A.Ref.Node && i.Id != x.B.Ref.Node && !Around(i.Rect, x.A) && !Around(i.Rect, x.B))
                .Select(i => i.Rect));
        // and the chips and zones it ends on: it reaches them at their edge, not across them (a pool's disks, a zone's chips)
        foreach (var e in new[] { x.A, x.B }.Where(e => e.Nested)) list.Add(e.Box);
        return list;
    }

    /// <summary>Is a nested end inside this box (a pool inside its VM's card)?</summary>
    private static bool Around(Rect r, End e) => e.Nested && e.Box != r && Holds(r, e.Box);

    /// <summary>How many blockers the stretches run through; counting stops once it is past <paramref name="enough"/>.</summary>
    private static int Crossings(IReadOnlyList<Pt> pts, List<Rect> blockers, double enough = double.MaxValue)
    {
        var n = 0;
        for (var i = 0; i < pts.Count - 1; i++)
            foreach (var r in blockers)
                if (Hits(pts[i], pts[i + 1], r) && ++n > enough) return n;
        return n;
    }

    /// <summary>Does an orthogonal segment run through the inside of a rectangle?</summary>
    private static bool Hits(Pt p, Pt q, Rect r)
    {
        if (Math.Abs(p.Y - q.Y) < 0.01)
            return p.Y > r.Y + 0.5 && p.Y < r.Bottom - 0.5 && Math.Max(p.X, q.X) > r.X + 0.5 && Math.Min(p.X, q.X) < r.Right - 0.5;
        return p.X > r.X + 0.5 && p.X < r.Right - 0.5 && Math.Max(p.Y, q.Y) > r.Y + 0.5 && Math.Min(p.Y, q.Y) < r.Bottom - 0.5;
    }

    private static void Take(Scene s, IReadOnlyList<Pt> pts, Pending? owner)
    {
        for (var i = 0; i < pts.Count - 1; i++) s.Occupied.Add((pts[i], pts[i + 1], owner));
    }

    /// <summary>What running close along the cards costs (see <see cref="Clear"/>): only outside a card, beside its edge.</summary>
    private static double Hugging(ReadOnlySpan<Pt> pts, Scene s, double enough)
    {
        double cost = 0;
        for (var i = 0; i < pts.Length - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            var across = Math.Abs(p.Y - q.Y) < 0.01;
            if (!across && Math.Abs(p.X - q.X) >= 0.01) continue;
            var (a0, a1, at) = across ? (Math.Min(p.X, q.X), Math.Max(p.X, q.X), p.Y) : (Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y), p.X);
            foreach (var (_, r) in s.Cards)
            {
                var (lo, hi, b0, b1) = across ? (r.Y, r.Bottom, r.X, r.Right) : (r.X, r.Right, r.Y, r.Bottom);
                var d = at < lo ? lo - at : at > hi ? at - hi : -1;
                if (d < 0 || d >= Clear) continue;
                var along = Math.Min(a1, b1) - Math.Max(a0, b0);
                if (along <= 0) continue;
                cost += along * (Clear - d) * (Clear - d) * Hug;
                if (cost > enough) return cost;
            }
        }
        return cost;
    }

    /// <summary>The middles of the gaps between cards side by side (or one above the other) narrower than two clear lanes.</summary>
    private static void Gaps(Scene s)
    {
        var xs = new HashSet<double>();
        var ys = new HashSet<double>();
        var sx = new HashSet<double>();
        var sy = new HashSet<double>();
        static void Add(HashSet<double> mids, HashSet<double> sides, double lo, double hi)
        {
            var mid = Math.Round((lo + hi) / 2);
            mids.Add(mid);
            if ((hi - lo) / 2 - Near < Clear) return;
            sides.Add(mid - Near);
            sides.Add(mid + Near);
        }
        foreach (var (_, a) in s.Cards)
            foreach (var (_, b) in s.Cards)
            {
                var gx = b.X - a.Right;
                if (gx > 0 && gx < 2 * (Gap + 5) && b.Y < a.Bottom && b.Bottom > a.Y) Add(xs, sx, a.Right, b.X);
                var gy = b.Y - a.Bottom;
                if (gy > 0 && gy < 2 * (Gap + 5) && b.X < a.Right && b.Right > a.X) Add(ys, sy, a.Bottom, b.Y);
            }
        (s.GapXs, s.GapYs, s.SideXs, s.SideYs) = ([.. xs], [.. ys], [.. sx], [.. sy]);
    }

    /// <summary>
    /// What running along and across the stretches already taken costs: side by side (closer than <see cref="Near"/>)
    /// <see cref="Beside"/> per px, a crossing 25.
    /// Running along a stretch of the same bundle is cheap: that is how a bundle shares its trunk.
    /// </summary>
    private static double Shared(ReadOnlySpan<Pt> pts, Pending x, Scene s, double enough = double.MaxValue)
    {
        double cost = 0;
        for (var i = 0; i < pts.Length - 1; i++)
            foreach (var (u, v, owner) in s.Occupied)
            {
                if (cost > enough) return cost;
                var (p, q) = (pts[i], pts[i + 1]);
                var h1 = Math.Abs(p.Y - q.Y) < 0.01;
                var h2 = Math.Abs(u.Y - v.Y) < 0.01;
                var mine = false;
                if (h1 == h2)
                {
                    if (h1 ? Math.Abs(p.Y - u.Y) >= Near : Math.Abs(p.X - u.X) >= Near) continue;
                    mine = owner is not null && x.Bundle is not null && x.Bundle.Contains(owner);
                    var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
                    var overlap = Math.Max(0, Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)));
                    cost += overlap * (mine ? -0.7 : Beside);
                    continue;
                }
                if (owner is not null && x.Bundle is not null && x.Bundle.Contains(owner)) continue;
                var (h, hb, vt, vb) = h1 ? (p, q, u, v) : (u, v, p, q);
                if (vt.X > Math.Min(h.X, hb.X) && vt.X < Math.Max(h.X, hb.X) && h.Y > Math.Min(vt.Y, vb.Y) && h.Y < Math.Max(vt.Y, vb.Y)) cost += 25;
            }
        return cost;
    }

    private static (double, double) Key(Pt p) => (Math.Round(p.X), Math.Round(p.Y));

    private static bool Holds(Rect outer, Rect inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    /// <summary>How long a path runs side by side (within a few px) with links already routed, other than its own bundle.</summary>
    private static double Along(List<Pt> pts, Pending x, Scene s)
    {
        double len = 0;
        for (var i = 0; i < pts.Count - 1; i++)
            foreach (var (u, v, owner) in s.Occupied)
            {
                if (owner is not null && x.Bundle is not null && x.Bundle.Contains(owner)) continue;
                var (p, q) = (pts[i], pts[i + 1]);
                var h1 = Math.Abs(p.Y - q.Y) < 0.01;
                if (h1 != (Math.Abs(u.Y - v.Y) < 0.01) || (h1 ? Math.Abs(p.Y - u.Y) >= Near : Math.Abs(p.X - u.X) >= Near)) continue;
                var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
                len += Math.Max(0, Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)));
            }
        return len;
    }

    // ---------------------------------------------------------------- straight lines

    /// <summary>
    /// Two boxes that line up: a straight line between the facing edges, at a spot along the overlap that crosses nothing, runs
    /// along no other link and touches no edge point another link uses. A chip is only ever reached from the side.
    /// </summary>
    private static void TryStraight(Pending x, Scene s)
    {
        var (a, b) = (x.A, x.B);
        if (a.Anchor is not null || b.Anchor is not null) return;
        var sameCard = a.Nested && b.Nested && a.Card == b.Card;
        var blockers = Blockers(x, s, inside: sameCard);
        var (ra, rb) = (a.Box, b.Box);
        var gapY = Math.Max(rb.Y - ra.Bottom, ra.Y - rb.Bottom);
        var gapX = Math.Max(rb.X - ra.Right, ra.X - rb.Right);
        if (gapY >= Gap && !a.Item && !b.Item)
        {
            var (lo, hi) = (Math.Max(ra.X, rb.X) + Inset, Math.Min(ra.Right, rb.Right) - Inset);
            var down = ra.Bottom <= rb.Y;
            if (hi >= lo && Straight(x, s, blockers, lo, hi, down ? PortSide.Bottom : PortSide.Top, down ? PortSide.Top : PortSide.Bottom)) return;
        }
        if (gapX >= Gap)
        {
            var (lo, hi) = (Math.Max(SideTop(a), SideTop(b)), Math.Min(ra.Bottom, rb.Bottom) - Inset);
            var right = ra.Right <= rb.X;
            if (hi >= lo) Straight(x, s, blockers, lo, hi, right ? PortSide.Right : PortSide.Left, right ? PortSide.Left : PortSide.Right);
        }
    }

    private static bool Straight(Pending x, Scene s, List<Rect> blockers, double lo, double hi, PortSide sa, PortSide sb)
    {
        var mid = Math.Round((lo + hi) / 2);
        // spots near the middle, then the middles of narrow gaps between cards it could pass through
        var across = sa is PortSide.Top or PortSide.Bottom;
        var spots = Enumerable.Range(0, 9).Select(k => (At: mid + (k % 2 == 0 ? k / 2 : -(k + 1) / 2) * Spread, Gap: false))
            .Concat((across ? s.GapXs : s.GapYs).Where(g => g >= lo && g <= hi).OrderBy(g => Math.Abs(g - mid)).Select(g => (At: g, Gap: true)));
        foreach (var (at, gap) in spots)
        {
            if (at < lo || at > hi) continue;
            var pa = EdgePoint(x.A, sa, at);
            var pb = EdgePoint(x.B, sb, at);
            var aligned = sa is PortSide.Left or PortSide.Right ? Math.Abs(pa.Y - pb.Y) < 0.5 : Math.Abs(pa.X - pb.X) < 0.5;
            if (!aligned || s.UsedEnds.Contains(Key(pa)) || s.UsedEnds.Contains(Key(pb))) continue;
            List<Pt> pts = [pa, pb];
            // (between the boxes: a device's top edge right of its tab is the body's, below the box's top)
            List<Pt> between = [OnBox(pa, x.A.Box, sa), OnBox(pb, x.B.Box, sb)];
            // (the middle of a gap narrower than two clear lanes is as clear as it gets)
            if (Crossings(between, blockers) > 0 || Along(pts, x, s) > 0 || (!gap && Hugging(CollectionsMarshal.AsSpan(between), s, 0) > 0)) continue;
            (x.A.Side, x.A.Point, x.B.Side, x.B.Point) = (sa, pa, sb, pb);
            // the rest of a bundle leaves from the same spot
            var (dx, dy, dir) = sa switch
            {
                PortSide.Top => (0, -1, Dir.Up),
                PortSide.Bottom => (0, 1, Dir.Down),
                PortSide.Left => (-1, 0, Dir.Left),
                _ => (1, 0, Dir.Right),
            };
            // (out to the middle of the gap, so they can turn there without brushing the other card)
            var half = Math.Round((Math.Abs(pb.X - pa.X) + Math.Abs(pb.Y - pa.Y)) / 2);
            x.FromA = new Approach(pa, sa, [pa, new Pt(pa.X + dx * half, pa.Y + dy * half)], dir, 0, false);
            Commit(x, pts, s);
            return true;
        }
        return false;
    }

    /// <summary>Where a straight line through <paramref name="p"/> meets the side of the box (not the inner edge below a tab).</summary>
    private static Pt OnBox(Pt p, Rect box, PortSide side) => side switch
    {
        PortSide.Top => p with { Y = box.Y },
        PortSide.Bottom => p with { Y = box.Bottom },
        PortSide.Left => p with { X = box.X },
        _ => p with { X = box.Right },
    };

    /// <summary>One box holds the other (a card and a chip of its own): round the right-hand side.</summary>
    private static void Bracket(Pending x, Scene s)
    {
        var lane = Math.Max(x.A.Box.Right, x.B.Box.Right) + Gap;
        while (s.Occupied.Any(o => Math.Abs(o.A.X - lane) < 1 && Math.Abs(o.B.X - lane) < 1)) lane += Spread;
        SetEnd(x.A, PortSide.Right, x.A.Box.Cy);
        SetEnd(x.B, PortSide.Right, x.B.Box.Cy);
        if (s.UsedEnds.Contains(Key(x.B.Point))) SetEnd(x.B, PortSide.Right, x.B.Box.Cy + Spread);
        Commit(x, CableRouter.Clean([x.A.Point, new Pt(lane, x.A.Point.Y), new Pt(lane, x.B.Point.Y), x.B.Point]), s);
    }

    private static void Commit(Pending x, List<Pt> pts, Scene s)
    {
        x.Path = pts;
        Take(s, pts, x);
        s.UsedEnds.Add(Key(x.A.Point));
        s.UsedEnds.Add(Key(x.B.Point));
    }

    // ---------------------------------------------------------------- every other route

    /// <summary>The ways out of an end. Slot k moves the point along its edge by k × Spread (0 = the middle).</summary>
    private static IEnumerable<Approach> Approaches(End e, End other, bool sameCard, int slot)
    {
        var shift = slot * Spread;
        if (e.Anchor is { } an && e.Layout is { } l)
        {
            // a port: up or down out of it, like a cable
            var top = l.Abs(an.Top);
            var bottom = l.Abs(an.Bottom);
            // (a jack whose links leave on the side of its row: only out of that edge)
            if (an.LeavesUp != false) yield return new Approach(top, PortSide.Top, [top, top with { Y = top.Y - Gap }], Dir.Up, 0, false);
            if (an.LeavesUp != true) yield return new Approach(bottom, PortSide.Bottom, [bottom, bottom with { Y = bottom.Y + Gap }], Dir.Down, 0, false);
            yield break;
        }
        var r = e.Box;
        var to = new Pt(other.Box.Cx - r.Cx, other.Box.Cy - r.Cy);
        if (!e.Nested)
        {
            // a card: out of any side that doesn't face away from the other end
            foreach (var side in new[] { PortSide.Top, PortSide.Bottom, PortSide.Left, PortSide.Right })
            {
                var (dx, dy) = side switch { PortSide.Top => (0, -1), PortSide.Bottom => (0, 1), PortSide.Left => (-1, 0), _ => (1, 0) };
                var facing = dx * to.X + dy * to.Y;
                var across = Math.Abs(dx != 0 ? to.Y : to.X);
                if (facing < 0 && -facing > across * 0.3) continue;
                var p = EdgePoint(e, side, (dx != 0 ? r.Cy : r.Cx) + shift);
                // out past the card's bounds (above a device's top edge is its tab's strip)
                var o = side == PortSide.Top ? new Pt(p.X, r.Y - Gap) : new Pt(p.X + dx * Gap, p.Y + dy * Gap);
                yield return new Approach(p, side, [p, o], side switch { PortSide.Top => Dir.Up, PortSide.Bottom => Dir.Down, PortSide.Left => Dir.Left, _ => Dir.Right },
                    facing < 0 ? 200 : 0, false);
            }
            yield break;
        }
        // a box in a card, to another box of the card: out of any side that doesn't face away, staying inside the card
        if (e.CardBox && sameCard)
        {
            foreach (var side in new[] { PortSide.Top, PortSide.Bottom, PortSide.Left, PortSide.Right })
            {
                var (dx, dy) = side switch { PortSide.Top => (0, -1), PortSide.Bottom => (0, 1), PortSide.Left => (-1, 0), _ => (1, 0) };
                var facing = dx * to.X + dy * to.Y;
                var across = Math.Abs(dx != 0 ? to.Y : to.X);
                if (facing < 0 && -facing > across * 0.3) continue;
                var p = EdgePoint(e, side, (dx != 0 ? r.Cy : r.Cx) + shift);
                var o = new Pt(p.X + dx * BoxStub, p.Y + dy * BoxStub);
                yield return new Approach(p, side, [p, o], side switch { PortSide.Top => Dir.Up, PortSide.Bottom => Dir.Down, PortSide.Left => Dir.Left, _ => Dir.Right },
                    facing < 0 ? 200 : 0, true);
            }
            yield break;
        }
        // a chip or a zone inside a card: from the side, by the gap beside its column; then sideways out of the card, or up or
        // down that gap and out over the card's edge (or, to something in the same card, along the gap)
        var card = e.Layout!.Bounds;
        var gutter = e.Item ? 7.0 : 10.0;
        var cy = Math.Round(r.Cy + shift);
        if (cy < r.Y + 8 || cy > r.Bottom - 8) yield break;
        // another slot also takes another lane in the gap, so two links along one column don't lie on top of each other
        var lane = slot switch { < 0 => 4.0, > 0 => -3.0, _ => 0 };
        foreach (var side in new[] { PortSide.Left, PortSide.Right })
        {
            var attach = new Pt(side == PortSide.Left ? r.X : r.Right, cy);
            var gx = side == PortSide.Left ? r.X - gutter - lane : r.Right + gutter + lane;
            var g = new Pt(gx, cy);
            var away = side == PortSide.Left ? to.X > r.W : to.X < -r.W;   // the other end is well to the other side
            var bias = away ? 150 : 0;
            if (sameCard)
            {
                yield return new Approach(attach, side, [attach, g], Dir.None, bias, true);
                continue;
            }
            var outX = side == PortSide.Left ? card.X - Gap : card.Right + Gap;
            yield return new Approach(attach, side, [attach, new Pt(outX, cy)], side == PortSide.Left ? Dir.Left : Dir.Right, bias, false);
            yield return new Approach(attach, side, [attach, g, new Pt(gx, card.Y - Gap)], Dir.Up, bias, false);
            yield return new Approach(attach, side, [attach, g, new Pt(gx, card.Bottom + Gap)], Dir.Down, bias, false);
        }
    }

    /// <summary>
    /// Lanes for the stretch between P and Q, nearest the middle first: halfway, just outside, and beside each blocker.
    /// <paramref name="horizontal"/>: lanes across (P → up or down to the lane → across → Q), at a y near the ends' y
    /// <paramref name="a"/> and <paramref name="b"/>; else lanes up and down, at an x near the ends' x.
    /// <paramref name="fine"/>: inside a card, where the gaps between chips are narrow.
    /// </summary>
    private static List<double> Lanes(double a, double b, List<Rect> blockers, bool fine, bool horizontal, Scene s)
    {
        var (lo, hi) = (Math.Min(a, b), Math.Max(a, b));
        var near = new Nearest((a + b) / 2);
        near.Add(Math.Round((a + b) / 2));
        near.Add(lo - Spread);
        near.Add(hi + Spread);
        var (n0, n1) = fine ? (7.0, 10.0) : (Gap, Gap + Spread);
        foreach (var r in blockers)
        {
            var (r0, r1) = horizontal ? (r.Y, r.Bottom) : (r.X, r.Right);
            if (r1 <= lo - 600 || r0 >= hi + 600) continue;
            near.Add(r0 - n0);
            near.Add(r1 + n0);
            near.Add(r0 - n1);
            near.Add(r1 + n1);
        }
        // and through the narrow gaps between cards, in the middle (or beside it, for a second link through the gap)
        if (!fine)
            foreach (var g in horizontal ? s.GapYs.Concat(s.SideYs) : s.GapXs.Concat(s.SideXs))
                if (g > lo - 600 && g < hi + 600) near.Add(g);
        return near.Values();
    }

    /// <summary>The 32 different values nearest to a middle, nearest first (of equally near ones the first added), kept as they come.</summary>
    private sealed class Nearest(double middle)
    {
        private const int Size = 32;
        private readonly double[] _values = new double[Size], _distances = new double[Size];
        private int _count;

        public void Add(double v)
        {
            // a value seen before is left out (one that dropped out again ranks no better the second time)
            for (var i = 0; i < _count; i++)
                if (_values[i] == v) return;
            var d = Math.Abs(v - middle);
            if (_count == Size && d >= _distances[Size - 1]) return;
            var at = _count < Size ? _count++ : Size - 1;
            for (; at > 0 && _distances[at - 1] > d; at--)
                (_values[at], _distances[at]) = (_values[at - 1], _distances[at - 1]);
            (_values[at], _distances[at]) = (v, d);
        }

        public List<double> Values() => [.. _values.AsSpan(0, _count)];
    }

    /// <summary>Does the first stretch of P → C1 → C2 → Q leave in direction <paramref name="d"/> (not back into the box)?
    /// <paramref name="fromQ"/>: the same, walked from Q.</summary>
    private static bool Leaves(Pt p, Pt c1, Pt c2, Pt q, Dir d, bool fromQ)
    {
        if (d == Dir.None) return true;
        var (a, b, c, e) = fromQ ? (q, c2, c1, p) : (p, c1, c2, q);
        return Away(a, b, d) ?? Away(b, c, d) ?? Away(c, e, d) ?? true;
    }

    /// <summary>Does the stretch U → V go in direction <paramref name="d"/>? Null when it has no length.</summary>
    private static bool? Away(Pt u, Pt v, Dir d)
    {
        var (dx, dy) = (v.X - u.X, v.Y - u.Y);
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) return null;
        return d switch
        {
            Dir.Up => dy <= 0.01,
            Dir.Down => dy >= -0.01,
            Dir.Left => dx <= 0.01,
            _ => dx >= -0.01,
        };
    }

    /// <summary>Appends a point as <see cref="CableRouter.Clean"/> would: no repeats, no point in the middle of a straight run.</summary>
    private static int Push(Pt[] o, int n, Pt p)
    {
        if (n > 0 && Math.Abs(o[n - 1].X - p.X) < 0.01 && Math.Abs(o[n - 1].Y - p.Y) < 0.01) return n;
        if (n >= 2)
        {
            var (p0, p1) = (o[n - 2], o[n - 1]);
            if ((Math.Abs(p0.X - p1.X) < 0.01 && Math.Abs(p1.X - p.X) < 0.01) || (Math.Abs(p0.Y - p1.Y) < 0.01 && Math.Abs(p1.Y - p.Y) < 0.01)) n--;
        }
        o[n] = p;
        return n + 1;
    }

    /// <summary>How many blockers P → C1 → C2 → Q runs through (stretches of no length left out); stops past <paramref name="enough"/>.</summary>
    private static int Crossings(Pt p, Pt c1, Pt c2, Pt q, List<Rect> blockers, double enough)
    {
        var n = Crossings(p, c1, blockers, 0, enough);
        if (n <= enough) n = Crossings(c1, c2, blockers, n, enough);
        if (n <= enough) n = Crossings(c2, q, blockers, n, enough);
        return n;
    }

    private static int Crossings(Pt u, Pt v, List<Rect> blockers, int n, double enough)
    {
        if (Math.Abs(u.X - v.X) < 0.01 && Math.Abs(u.Y - v.Y) < 0.01) return n;
        foreach (var r in blockers)
            if (Hits(u, v, r) && ++n > enough) return n;
        return n;
    }

    private static OrthoGrid.Heading Heading(Dir d) => d switch
    {
        Dir.Up => OrthoGrid.Heading.Up,
        Dir.Down => OrthoGrid.Heading.Down,
        Dir.Left => OrthoGrid.Heading.Left,
        _ => OrthoGrid.Heading.Right,
    };

    private static double Length(ReadOnlySpan<Pt> pts)
    {
        var len = 0.0;
        for (var i = 0; i < pts.Length - 1; i++) len += Math.Abs(pts[i + 1].X - pts[i].X) + Math.Abs(pts[i + 1].Y - pts[i].Y);
        return len;
    }

    private static void BestPath(Pending x, Scene s)
    {
        WorkBudget.Check();
        var sameCard = x.A.Nested && x.B.Nested && x.A.Card == x.B.Card;
        var inner = Blockers(x, s, inside: true);
        var outer = Blockers(x, s, inside: false);
        // a later member of a bundle leaves where the first one does
        var lead = x.Bundle is { } bundle && bundle[0] != x && bundle[0].FromA is { } fa ? fa : null;
        List<Pt> along = x.Bundle is null ? [] : [.. x.Bundle.Where(m => m != x && m.Path is not null).SelectMany(m => m.Path!).Distinct()];

        (double Cost, List<Pt> Pts, Approach A, Approach B, Pt C1, Pt C2, int Crossings)? best = null;
        // running along the bundle's own routes earns up to 0.7 per px and stretch back (see Shared): a candidate can only
        // be skipped early when it is dearer than the best one even with that rebate
        var rebate = x.Bundle is null ? 0 : 0.7 * x.Bundle.Where(m => m != x && m.Path is not null).Sum(m => m.Path!.Count - 1);
        var bestCost = double.MaxValue;   // (best?.Cost, kept apart: it is read for every candidate)
        bool Dearer(double lowest) => lowest >= bestCost;
        var buf = new Pt[16];

        // the stretch inside a card (a chip's way out) must keep off the other chips and the text
        double Inside(Approach t, End e) => e.Nested ? Crossings(t.Tail, inner) * Cross : 0;
        double CostA(Approach aa) => aa.Cost + Inside(aa, x.A) + (lead is null && s.UsedEnds.Contains(Key(aa.Attach)) ? UsedEnd : 0);
        double CostB(Approach bb) => bb.Cost + Inside(bb, x.B) + (s.UsedEnds.Contains(Key(bb.Attach)) ? UsedEnd : 0);
        double TailCost(Approach aa, Approach bb) => CostA(aa) + CostB(bb);

        // every candidate is checked in order of cost: length and bends (cheap, and most are already dearer than the best
        // one by then), crossings (stopping as soon as they make it dearer), then the stretches it shares with other links
        void Try(Approach aa, Approach bb, double tailCost, (Pt C1, Pt C2)? hint)
        {
            var both = aa.Inner && bb.Inner;
            var mids = both ? inner : outer;
            var p = aa.Tail[^1];
            var q = bb.Tail[^1];

            // one candidate: P → C1 → C2 → Q between the two ways out (C1 = C2 for an L, both P for a straight line)
            void Candidate(Pt c1, Pt c2)
            {
                if (!Leaves(p, c1, c2, q, aa.Out, false) || !Leaves(p, c1, c2, q, bb.Out, true)) return;
                var n = 0;
                foreach (var t in aa.Tail) n = Push(buf, n, t);
                n = Push(buf, n, c1);
                n = Push(buf, n, c2);
                for (var i = bb.Tail.Count - 1; i >= 0; i--) n = Push(buf, n, bb.Tail[i]);
                var pts = buf.AsSpan(0, n);
                var len = Length(pts);
                var cost = tailCost + len + (n - 2) * Bend;
                if (Dearer(cost - rebate * len)) return;
                var crossings = Crossings(p, c1, c2, q, mids, (bestCost - cost + rebate * len) / Cross);
                cost += crossings * Cross;
                if (Dearer(cost - rebate * len)) return;
                cost += Hugging(pts, s, bestCost - cost + rebate * len);
                if (Dearer(cost - rebate * len)) return;
                cost += Shared(pts, x, s, rebate == 0 ? bestCost - cost : double.MaxValue);
                if (cost < bestCost)
                {
                    best = (cost, [.. pts], aa, bb, c1, c2, crossings);
                    bestCost = cost;
                }
            }

            // ends moved along their edges (the hint is the lane the best route takes): that lane and the ones next to it
            if (hint is { } h)
                foreach (var d in (ReadOnlySpan<double>)[0, -Spread, Spread, -2 * Spread, 2 * Spread])
                {
                    if (Math.Abs(h.C1.Y - h.C2.Y) < 0.01) Candidate(new Pt(p.X, h.C1.Y + d), new Pt(q.X, h.C1.Y + d));
                    else Candidate(new Pt(h.C1.X + d, p.Y), new Pt(h.C1.X + d, q.Y));
                }
            foreach (var c in along)
            {
                Candidate(new Pt(p.X, c.Y), new Pt(q.X, c.Y));
                Candidate(new Pt(c.X, p.Y), new Pt(c.X, q.Y));
            }
            if (Math.Abs(p.X - q.X) < 0.5 || Math.Abs(p.Y - q.Y) < 0.5) Candidate(p, p);
            Candidate(new Pt(p.X, q.Y), new Pt(p.X, q.Y));
            Candidate(new Pt(q.X, p.Y), new Pt(q.X, p.Y));
            if (hint is not null) return;
            // lanes come nearest the middle first, so the detour past P and Q only grows: once a lane is dearer than the
            // best route by length alone, so are the rest (not for a bundle, whose shared trunk earns some back)
            var exact = rebate == 0 && aa.Out != Dir.None && bb.Out != Dir.None;
            var ends = tailCost + Length(CollectionsMarshal.AsSpan(aa.Tail)) + Length(CollectionsMarshal.AsSpan(bb.Tail));
            // the least a lane can cost: its length, and two bends when it turns twice (a lane level with P or Q is one of
            // the two Ls above, already tried)
            double Least(double across, double a, double b) => ends + across + a + b + (across > 0.01 && a > 0.01 && b > 0.01 ? 2 * Bend : 0);
            bool Level(double a, double b) => a <= 0.01 || b <= 0.01;
            var (dx, dy) = (Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y));
            if (!exact || !Dearer(Least(dx, dy / 2, dy / 2)))
                foreach (var y in Lanes(p.Y, q.Y, mids, both, horizontal: true, s))
                {
                    var (a, b) = (Math.Abs(p.Y - y), Math.Abs(y - q.Y));
                    if (exact && Level(a, b) && dx > 0.01) continue;
                    if (exact && Dearer(Least(dx, a, b))) break;
                    Candidate(new Pt(p.X, y), new Pt(q.X, y));
                }
            if (!exact || !Dearer(Least(dy, dx / 2, dx / 2)))
                foreach (var x0 in Lanes(p.X, q.X, mids, both, horizontal: false, s))
                {
                    var (a, b) = (Math.Abs(p.X - x0), Math.Abs(x0 - q.X));
                    if (exact && Level(a, b) && dy > 0.01) continue;
                    if (exact && Dearer(Least(dy, a, b))) break;
                    Candidate(new Pt(x0, p.Y), new Pt(x0, q.Y));
                }
        }

        // pairs of ways out, the most promising first (fewest costs before the route, the shortest distance), so a good
        // route is found early and most others are skipped on their length alone
        void TryAll(List<(Approach A, Approach B)> pairs, (Pt C1, Pt C2)? hint = null)
        {
            var ranked = pairs.Select((pr, i) =>
            {
                var tc = TailCost(pr.A, pr.B);
                var (a, b) = (pr.A.Attach, pr.B.Attach);
                var bends = Math.Abs(a.X - b.X) > 0.01 && Math.Abs(a.Y - b.Y) > 0.01 ? Bend : 0;
                return (pr.A, pr.B, Tail: tc, Lowest: rebate > 0 ? tc : tc + Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + bends, I: i);
            }).OrderBy(t => t.Lowest).ThenBy(t => t.I).ToList();
            foreach (var t in ranked)
            {
                // a pair whose ways out alone cost as much as the best route is not tried
                if (t.Tail >= bestCost) continue;
                if (rebate == 0 && Dearer(t.Lowest)) continue;
                Try(t.A, t.B, t.Tail, hint);
            }
        }

        List<Approach> FromA(int slot) => lead is not null ? (slot == 0 ? [lead] : []) : [.. Approaches(x.A, x.B, sameCard, slot)];
        var fromB = Approaches(x.B, x.A, sameCard, 0).ToList();
        TryAll([.. FromA(0).SelectMany(aa => fromB.Select(bb => (aa, bb)))]);
        // then the same ways out, moved along their edges: the free spot next to a used one, a lane next to a taken one
        if (best is { } chosen)
        {
            bool Like(Approach o, Approach c) => o.Side == c.Side && o.Out == c.Out && o.Inner == c.Inner;
            var slots = Enumerable.Range(-2, 5).ToList();
            var ways = slots.ToDictionary(k => k, k => (A: FromA(k).Where(o => Like(o, chosen.A)).ToList(),
                B: Approaches(x.B, x.A, sameCard, k).Where(o => Like(o, chosen.B)).ToList()));
            var moved = new List<(Approach, Approach)>();
            foreach (var ka in slots)
                foreach (var kb in slots)
                {
                    if (ka == 0 && kb == 0) continue;
                    foreach (var aa in ways[ka].A)
                        foreach (var bb in ways[kb].B)
                            moved.Add((aa, bb));
                }
            TryAll(moved, (chosen.C1, chosen.C2));
        }
        // every candidate runs through a card, or a long way on top of other links: the cheapest way on a grid, out of the most
        // promising ways out
        if (best is not { } found || found.Crossings > 0 || Along(found.Pts, x, s) > Crowded)
        {
            var taken = s.Occupied.Where(o => o.Owner is null || x.Bundle is null || !x.Bundle.Contains(o.Owner)).Select(o => (o.A, o.B)).ToList();
            var outA = FromA(0).Where(a => a.Out != Dir.None).ToList();
            var outB = fromB.Where(b => b.Out != Dir.None).ToList();
            double Way(Approach t) => Length(CollectionsMarshal.AsSpan(t.Tail)) + (t.Tail.Count - 2) * Bend;
            if (OrthoGrid.Find(
                    [.. outA.Select(a => new OrthoGrid.Spot(a.Tail[^1], Heading(a.Out), CostA(a) + Way(a)))],
                    [.. outB.Select(b => new OrthoGrid.Spot(b.Tail[^1], OrthoGrid.Opposite(Heading(b.Out)), CostB(b) + Way(b)))],
                    outer, Gap, taken, new OrthoGrid.Costs(Bend, Beside, Near, 25, Clear, Hug), [.. s.Cards.Select(c => c.Rect)]) is var (mid, ia, ib))
            {
                var (aa, bb) = (outA[ia], outB[ib]);
                var pts = CableRouter.Clean([.. aa.Tail, .. mid, .. Enumerable.Reverse(bb.Tail)]);
                var span = CollectionsMarshal.AsSpan(pts);
                var crossings = Crossings(mid, outer);
                var cost = TailCost(aa, bb) + Length(span) + (pts.Count - 2) * Bend + crossings * Cross + Hugging(span, s, double.MaxValue)
                    + Shared(span, x, s);
                if (cost < bestCost) (best, bestCost) = ((cost, pts, aa, bb, mid[0], mid[0], crossings), cost);
            }
        }
        if (best is not { } win)
        {
            // nothing to choose from (a chip too small for its spots): the plain line between the middles of the facing edges
            DefaultEnds(x);
            Commit(x, CableRouter.Clean([x.A.Point, new Pt(x.A.Point.X, (x.A.Point.Y + x.B.Point.Y) / 2), new Pt(x.B.Point.X, (x.A.Point.Y + x.B.Point.Y) / 2), x.B.Point]), s);
            return;
        }
        (x.A.Side, x.A.Point, x.B.Side, x.B.Point) = (win.A.Side, win.A.Attach, win.B.Side, win.B.Attach);
        x.FromA = win.A;
        Commit(x, win.Pts, s);
    }

    // ---------------------------------------------------------------- labels

    private const double LabelSize = 11.5, ArrowRoom = 12;

    /// <summary>
    /// Where the label goes: on the longest stretch where its box covers no card, chip, card text or other label (a bundle's
    /// label once, on the stretch all its members share). No such stretch: no label.
    /// </summary>
    private static void PlaceLabel(RenderContext ctx, Pending x, Scene s)
    {
        if (string.IsNullOrWhiteSpace(x.Link.Label) || x.Path is not { Count: >= 2 } pts) return;
        // (a bundle's label is its first link's; one moved by hand along another's line stays there, see LinkLabels)
        if (x.Bundle is { } bundle && bundle[0] != x && x.Link.LabelAt is null) return;
        var w = Draw.LabelWidth(ctx, ctx.LinkLabel(x.Link)!, LabelSize);
        var blockers = new List<Rect>();
        foreach (var (id, r) in s.Cards)
            if (!((x.A.Nested && x.A.Card == id) || (x.B.Nested && x.B.Card == id))) blockers.Add(r);
        foreach (var card in new[] { x.A, x.B }.Where(e => e.Nested).Select(e => e.Card).Distinct())
            blockers.AddRange(s.Inner(card).Select(i => i.Rect));
        if (x.Link.LabelAt is { } at)
        {
            // moved along the line by hand: there, or the nearest place along it clear of the cards and chips
            x.Label = RouteLabel.Spot(pts, at, w, LinkRenderer.LookOf(ctx, x.Link).Width, blockers);
            var b = x.Label.Value;
            s.Labels.Add(new Rect(b.Anchor == "middle" ? b.X - w / 2 : b.Anchor == "start" ? b.X : b.X - w, b.Y - 13.5, w, 19.5));
            return;
        }
        blockers.AddRange(s.Labels);

        bool OnAll(Pt p, Pt q) => x.Bundle is null || x.Bundle.All(m => m.Path is { } mp && Enumerable.Range(0, mp.Count - 1).Any(i =>
            Same(mp[i], mp[i + 1], p, q)));
        var segs = Enumerable.Range(0, pts.Count - 1).Select(i => (P: pts[i], Q: pts[i + 1]))
            .OrderByDescending(t => OnAll(t.P, t.Q)).ThenByDescending(t => Math.Abs(t.Q.X - t.P.X) + Math.Abs(t.Q.Y - t.P.Y));
        foreach (var (p, q) in segs)
        {
            var vertical = Math.Abs(p.X - q.X) < 0.5;
            var len = Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y);
            var spots = new List<(LabelSpot Spot, Rect Box)>();
            foreach (var f in new[] { 0.5, 0.3, 0.7 })
            {
                var (mx, my) = (p.X + (q.X - p.X) * f, p.Y + (q.Y - p.Y) * f);
                if (vertical)
                {
                    if (len < 40) continue;
                    spots.Add((new LabelSpot(mx + 6, my + 4, "start"), new Rect(mx + 6, my - 9.5, w, 19.5)));
                    spots.Add((new LabelSpot(mx - 6, my + 4, "end"), new Rect(mx - 6 - w, my - 9.5, w, 19.5)));
                }
                else if (len >= w + 2 * ArrowRoom)
                    spots.Add((new LabelSpot(mx, my + 4, "middle"), new Rect(mx - w / 2, my - 9.5, w, 19.5)));
                else
                    spots.Add((new LabelSpot(mx, my - 9, "middle"), new Rect(mx - w / 2, my - 22.5, w, 19.5)));   // above a short line
            }
            foreach (var (spot, box) in spots)
            {
                if (blockers.Any(b => b.Intersects(box))) continue;
                x.Label = spot;
                s.Labels.Add(box);
                return;
            }
        }
    }

    /// <summary>Do two stretches lie on the same line and overlap?</summary>
    private static bool Same(Pt p, Pt q, Pt u, Pt v)
    {
        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
        if (h1 != (Math.Abs(u.Y - v.Y) < 0.01)) return false;
        if (h1 ? Math.Abs(p.Y - u.Y) > 1 : Math.Abs(p.X - u.X) > 1) return false;
        var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
        return Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)) > 1;
    }
}
