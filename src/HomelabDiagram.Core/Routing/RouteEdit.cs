using System.Collections.Immutable;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// Editing a link's route by hand. A route is its two ends plus waypoints (see <see cref="CableRouter.ThroughWaypoints"/>):
/// every stretch of the drawn line is controlled by one coordinate of one waypoint, so dragging a stretch or a corner
/// changes waypoint coordinates. Stretches that touch a port get a short stub first, so the port stays where it is.
/// </summary>
public sealed record RouteEdit(Pt A, bool AUp, Pt B, bool BUp, ImmutableList<Pt> Waypoints)
{
    public const double Stub = 24;

    /// <summary>A stretch of the line. <see cref="Target"/>: the waypoint whose X (vertical) or Y (horizontal) it follows;
    /// -1 = the start port, <c>Waypoints.Count</c> = the end port (both fixed).</summary>
    public readonly record struct Seg(Pt P, Pt Q, bool Vertical, int Target)
    {
        public double Length => Math.Abs(P.X - Q.X) + Math.Abs(P.Y - Q.Y);
    }

    /// <summary>Ends without a port (the second router): the box each sits on and its edge, so a stored route keeps them there.</summary>
    public LinkEnd? EndA { get; init; }
    public LinkEnd? EndB { get; init; }

    /// <summary>Starts from what is drawn now (an automatic route becomes manual on the first edit).</summary>
    public static RouteEdit From(RoutedLink rc)
    {
        var wps = CableRouter.WaypointsOf(rc.Points);
        return new RouteEdit(rc.A.Point, rc.A.FromAbove, rc.B.Point, rc.B.FromAbove,
            [.. CableRouter.EffectiveWaypoints(rc.A.Point, rc.B.Point, wps)])
        {
            EndA = rc.A.Box is not null ? rc.A : null,
            EndB = rc.B.Box is not null ? rc.B : null,
        };
    }

    public List<Pt> Points() => CableRouter.Clean(CableRouter.ThroughWaypoints(A, B, Waypoints));

    /// <summary>All stretches in drawing order, including zero-length ones.</summary>
    public List<Seg> Segments()
    {
        var segs = new List<Seg>();
        var cur = A;
        for (var i = 0; i < Waypoints.Count; i++)
        {
            var w = Waypoints[i];
            var corner = new Pt(cur.X, w.Y);
            segs.Add(new Seg(cur, corner, true, i - 1));
            segs.Add(new Seg(corner, w, false, i));
            cur = w;
        }
        var last = new Pt(B.X, cur.Y);
        segs.Add(new Seg(cur, last, false, Waypoints.Count - 1));
        segs.Add(new Seg(last, B, true, Waypoints.Count));
        return segs;
    }

    /// <summary>The visible stretch nearest to <paramref name="p"/> (only upright ones or only level ones when
    /// <paramref name="vertical"/> says so), or -1.</summary>
    public int SegmentAt(Pt p, bool? vertical = null)
    {
        var segs = Segments();
        var best = -1;
        var bestD = double.MaxValue;
        for (var i = 0; i < segs.Count; i++)
        {
            if (segs[i].Length < 0.5 || (vertical is { } v && segs[i].Vertical != v)) continue;
            var d = Distance(p, segs[i]);
            if (d < bestD) (best, bestD) = (i, d);
        }
        return best;
    }

    /// <summary>Corners between two visible stretches: (index of the first stretch, point).</summary>
    public List<(int Index, Pt Point)> Corners()
    {
        var segs = Segments();
        var visible = Enumerable.Range(0, segs.Count).Where(i => segs[i].Length >= 0.5).ToList();
        var o = new List<(int, Pt)>();
        for (var k = 0; k < visible.Count - 1; k++)
        {
            var (s, t) = (segs[visible[k]], segs[visible[k + 1]]);
            if (s.Vertical != t.Vertical) o.Add((visible[k], s.Q));
        }
        return o;
    }

    /// <summary>Moves a stretch sideways to <paramref name="v"/> (X for vertical stretches, Y for horizontal ones).</summary>
    public RouteEdit MoveSegment(int index, double v)
    {
        var segs = Segments();
        if (index < 0 || index >= segs.Count) return this;
        return Move(segs[index], v);
    }

    /// <summary>Drags the corner that ends stretch <paramref name="index"/>.</summary>
    public RouteEdit MoveCorner(int index, Pt p)
    {
        var segs = Segments();
        var next = index + 1;
        while (next < segs.Count && segs[next].Length < 0.5) next++;
        if (index < 0 || next >= segs.Count) return this;
        var (s, t) = (segs[index], segs[next]);
        var (h, v) = s.Vertical ? (t, s) : (s, t);
        // the horizontal stretch only changes a coordinate; the vertical one may add a stub at a port
        return Move(h, p.Y).Move(v, p.X);
    }

    /// <summary>
    /// Removes the corner that ends stretch <paramref name="index"/> (see <see cref="Corners"/>): one of its two stretches shrinks
    /// to nothing, so the stretches on either side join up straight, as when a corner is dragged in line with its neighbour (an
    /// orthogonal line loses corners in pairs). Of the ways that keep both ports' stubs, the one that moves the line least. Null
    /// when the cable needs the corner: a route with two corners, or one next to a port's stub with no stretch beyond it to move.
    /// </summary>
    public RouteEdit? WithoutCorner(int index)
    {
        if (Corners().Where(c => c.Index == index).Select(c => (Pt?)c.Point).FirstOrDefault() is not { } corner) return null;
        var pts = Points();
        var j = pts.FindIndex(q => Math.Abs(q.X - corner.X) < 0.01 && Math.Abs(q.Y - corner.Y) < 0.01);
        var last = pts.Count - 2;   // the last stretch, into the end port
        if (j < 1 || j > last) return null;
        List<Pt>? best = null;
        var bestLen = double.MaxValue;
        // stretch s (pts[s] → pts[s + 1]) shrinks to nothing when its neighbour t moves onto its far end; neither may be a
        // port's stub. The first two give the same line (the corner's two neighbours meet), so they win a tie.
        foreach (var (s, t) in new[] { (j - 1, j), (j, j - 1), (j - 1, j - 2), (j, j + 1) })
        {
            if (s < 1 || s >= last || t < 1 || t >= last) continue;
            var len = Math.Abs(pts[s].X - pts[s + 1].X) + Math.Abs(pts[s].Y - pts[s + 1].Y);
            if (len >= bestLen - 0.01) continue;
            var far = t > s ? pts[s] : pts[s + 1];
            var vertical = Math.Abs(pts[t].X - pts[t + 1].X) < 0.01;
            var moved = new List<Pt>(pts);
            for (var i = t; i <= t + 1; i++) moved[i] = vertical ? moved[i] with { X = far.X } : moved[i] with { Y = far.Y };
            (best, bestLen) = (moved, len);
        }
        return best is null ? null : this with { Waypoints = [.. CableRouter.WaypointsOf(CableRouter.Clean(best))] };
    }

    private RouteEdit Move(Seg s, double v)
    {
        var wps = Waypoints.ToBuilder();
        var n = wps.Count;
        if (s.Vertical)
        {
            if (s.Target == -1)
                wps.Insert(0, new Pt(v, Out(A, AUp, n > 0 ? wps[0].Y : null)));   // leave the start port straight, then turn
            else if (s.Target >= n)
            {
                if (n > 0) wps[n - 1] = wps[n - 1] with { X = v };
                wps.Add(new Pt(B.X, Out(B, BUp, n > 0 ? wps[n - 1].Y : null)));    // turn back above/below the end port
            }
            else wps[s.Target] = wps[s.Target] with { X = v };
        }
        else if (s.Target >= 0 && s.Target < n) wps[s.Target] = wps[s.Target] with { Y = v };
        return this with { Waypoints = wps.ToImmutable() };
    }

    /// <summary>
    /// The height of the turn just outside a port: <see cref="Stub"/> px out, or halfway to the stretch beside it when that runs
    /// closer to the port (else the route would double back in a hairpin).
    /// </summary>
    private static double Out(Pt port, bool up, double? beside)
    {
        var o = up ? -1 : 1;
        return beside is { } y && (y - port.Y) * o is var d && d > 0 && d < Stub ? port.Y + o * d / 2 : port.Y + o * Stub;
    }

    /// <summary>Adds a small detour (four new corners) in the stretch at <paramref name="p"/>, to drag from there.</summary>
    public RouteEdit AddBend(Pt p)
    {
        var segs = Segments();
        var i = SegmentAt(p);
        if (i < 0) return this;
        var s = segs[i];
        var pts = new List<Pt>();
        foreach (var seg in segs.Take(i)) pts.Add(seg.P);
        pts.Add(s.P);
        var half = Math.Min(24, s.Length / 3);
        if (s.Vertical)
        {
            var dir = Math.Sign(s.Q.Y - s.P.Y);
            var y = Math.Clamp(p.Y, Math.Min(s.P.Y, s.Q.Y) + half, Math.Max(s.P.Y, s.Q.Y) - half);
            var x = s.P.X + 32;
            pts.AddRange([new Pt(s.P.X, y - dir * half), new Pt(x, y - dir * half), new Pt(x, y + dir * half), new Pt(s.P.X, y + dir * half)]);
        }
        else
        {
            var dir = Math.Sign(s.Q.X - s.P.X);
            var x = Math.Clamp(p.X, Math.Min(s.P.X, s.Q.X) + half, Math.Max(s.P.X, s.Q.X) - half);
            var y = s.P.Y - 32;
            pts.AddRange([new Pt(x - dir * half, s.P.Y), new Pt(x - dir * half, y), new Pt(x + dir * half, y), new Pt(x + dir * half, s.P.Y)]);
        }
        foreach (var seg in segs.Skip(i)) pts.Add(seg.Q);
        return this with { Waypoints = [.. CableRouter.WaypointsOf(CableRouter.Clean(pts))] };
    }

    /// <summary>Moves one end along its card: the edge nearest to <paramref name="p"/>, and along it when the port can slide.</summary>
    public RouteEdit MoveEnd(bool startEnd, Pt p, NodeLayout node, PortAnchor anchor)
    {
        var up = p.Y < node.Y + node.Height / 2;
        var pt = node.Abs(up ? anchor.Top : anchor.Bottom);
        if ((up ? anchor.SlideTop : anchor.SlideBottom) is { } range)
            pt = pt with { X = node.X + Math.Clamp(Math.Round(p.X - node.X), range.Min, range.Max) };
        var moved = startEnd ? this with { A = pt, AUp = up } : this with { B = pt, BUp = up };
        // on the other side of the card than the route comes from: around the card, not across it
        var pts = moved.Points();
        var around = CableRouter.AroundCard(pts, startEnd, up, node.Bounds);
        return ReferenceEquals(around, pts) ? moved : moved with { Waypoints = [.. CableRouter.WaypointsOf(around)] };
    }

    /// <summary>
    /// Moves an end without a port (a Wi-Fi, flow, power or tunnel link on a card or chip) to the edge of its box nearest to
    /// <paramref name="p"/>, at the spot along it nearest to <paramref name="p"/>. The line is drawn fresh from there (the corners
    /// made by hand go; drag its stretches afterwards): around the <paramref name="cards"/> on the routers' grid when they are
    /// given, else straight out of a left or right edge and then across. Null when that end sits on a port.
    /// </summary>
    public RouteEdit? MoveBoxEnd(bool startEnd, Pt p, IReadOnlyList<Rect>? cards = null)
    {
        if ((startEnd ? EndA : EndB) is not { Box: { } r } end) return null;
        static double Gap(double v, double lo, double hi) => Math.Max(Math.Max(lo - v, 0), v - hi);
        var side = new[]
        {
            (Side: PortSide.Top, D: Math.Abs(p.Y - r.Y) + Gap(p.X, r.X, r.Right)),
            (Side: PortSide.Bottom, D: Math.Abs(p.Y - r.Bottom) + Gap(p.X, r.X, r.Right)),
            (Side: PortSide.Left, D: Math.Abs(p.X - r.X) + Gap(p.Y, r.Y, r.Bottom)),
            (Side: PortSide.Right, D: Math.Abs(p.X - r.Right) + Gap(p.Y, r.Y, r.Bottom)),
        }.MinBy(e => e.D).Side;
        const double Inset = 12;
        var (ix, iy) = (Math.Min(Inset, r.W / 2), Math.Min(Inset, r.H / 2));
        var pt = side switch
        {
            PortSide.Left or PortSide.Right => new Pt(side == PortSide.Left ? r.X : r.Right, Math.Round(Math.Clamp(p.Y, r.Y + iy, r.Bottom - iy))),
            _ => new Pt(Math.Round(Math.Clamp(p.X, r.X + ix, r.Right - ix)), side == PortSide.Top ? r.Y : r.Bottom),
        };
        var up = side == PortSide.Top;
        var moved = end with { Point = pt, FromAbove = up, Edge = side is PortSide.Left or PortSide.Right ? side : null };
        var edit = startEnd ? this with { A = pt, AUp = up, EndA = moved } : this with { B = pt, BUp = up, EndB = moved };
        var (sideA, sideB) = (edit.EndA?.Side ?? (edit.AUp ? PortSide.Top : PortSide.Bottom), edit.EndB?.Side ?? (edit.BUp ? PortSide.Top : PortSide.Bottom));
        if (cards is not null && Around(edit.A, sideA, edit.B, sideB, cards) is { } path)
            return edit with { Waypoints = [.. CableRouter.WaypointsOf(path)] };
        // out of a side edge straight first (both ends), then across
        var corners = new List<Pt>();
        void Out(Pt at, PortSide s)
        {
            if (s is PortSide.Left or PortSide.Right) corners.Add(new Pt(at.X + (s == PortSide.Left ? -Stub : Stub), at.Y));
        }
        Out(edit.A, sideA);
        Out(edit.B, sideB);
        var line = CableRouter.Clean(CableRouter.ThroughWaypoints(edit.A, edit.B, corners));
        return edit with { Waypoints = [.. CableRouter.WaypointsOf(line)] };
    }

    /// <summary>
    /// A line from <paramref name="a"/> to <paramref name="b"/> that leaves and enters their edges straight and goes around the
    /// cards on the routers' grid (a card holding an end, such as the device around a chip, is not in the way); null when none.
    /// </summary>
    private static List<Pt>? Around(Pt a, PortSide sideA, Pt b, PortSide sideB, IReadOnlyList<Rect> cards)
    {
        static (Pt At, OrthoGrid.Heading Out) Stubbed(Pt at, PortSide s) => s switch
        {
            PortSide.Top => (new Pt(at.X, at.Y - Stub), OrthoGrid.Heading.Up),
            PortSide.Bottom => (new Pt(at.X, at.Y + Stub), OrthoGrid.Heading.Down),
            PortSide.Left => (new Pt(at.X - Stub, at.Y), OrthoGrid.Heading.Left),
            _ => (new Pt(at.X + Stub, at.Y), OrthoGrid.Heading.Right),
        };
        var (sa, ha) = Stubbed(a, sideA);
        var (sb, hb) = Stubbed(b, sideB);
        static bool Inside(Rect r, Pt q) => q.X > r.X && q.X < r.Right && q.Y > r.Y && q.Y < r.Bottom;
        var walls = cards.Where(r => !Inside(r, sa) && !Inside(r, sb)).ToList();
        var mid = OrthoGrid.Find(sa, ha, sb, OrthoGrid.Opposite(hb), walls, 12, [], new OrthoGrid.Costs(40, 0, 8, 0, 12, 0.1));
        return mid is null ? null : CableRouter.Clean([a, .. mid, b]);
    }

    /// <summary>The command that stores this route on the link.</summary>
    public SetLinkRoute ToCommand(Link c, IReadOnlyDictionary<string, NodeLayout> layouts)
    {
        double? At(PortRef r, Pt pt, bool up) =>
            layouts.TryGetValue(r.Node, out var n) && r.Port is not null && n.Ports.TryGetValue(r.Port, out var an) && (up ? an.SlideTop : an.SlideBottom) is not null
                ? pt.X - n.X : null;
        // an end on a box keeps its edge (also the left or right one) and its spot along it
        static PortSide SideOf(LinkEnd? box, bool up) => box?.Edge ?? (up ? PortSide.Top : PortSide.Bottom);
        static double? Along(LinkEnd e, Pt pt) => e.Box is not { } r ? null
            : e.Edge is PortSide.Left or PortSide.Right ? pt.Y - r.Y : pt.X - r.X;
        var wps = CableRouter.WaypointsOf(Points());
        return new SetLinkRoute
        {
            Id = c.Id,
            Waypoints = [.. wps],
            SideA = SideOf(EndA, AUp),
            AtA = EndA is { } ea ? Along(ea, A) : At(c.A, A, AUp),
            SideB = SideOf(EndB, BUp),
            AtB = EndB is { } eb ? Along(eb, B) : At(c.B, B, BUp),
        };
    }

    /// <summary>
    /// The command that stores this route, for a link of a bond too: a bond has one route, kept on its first cable (this edit
    /// is of that one); the others follow it and drop corners of their own (an old file may have some), in the same undo step.
    /// An edit of another cable of a bond (an end moved along its card) keeps only where its ends sit.
    /// </summary>
    public Command ToCommand(Project p, Link c, IReadOnlyDictionary<string, NodeLayout> layouts)
    {
        var set = ToCommand(c, layouts);
        if (Bonds.For(p, c.Id) is not { } bond) return set;
        if (bond.Members[0].Id != c.Id) return set with { Waypoints = [] };
        var others = bond.Members.Skip(1).Where(m => !m.Waypoints.IsEmpty)
            .Select(m => (Command)new SetLinkRoute { Id = m.Id, SideA = m.A.Side, AtA = m.A.At, SideB = m.B.Side, AtB = m.B.At }).ToList();
        return others.Count == 0 ? set : new Batch { Commands = [set, .. others], Name = "Route link" };
    }

    private static double Distance(Pt p, Seg s)
    {
        var (x0, x1) = (Math.Min(s.P.X, s.Q.X), Math.Max(s.P.X, s.Q.X));
        var (y0, y1) = (Math.Min(s.P.Y, s.Q.Y), Math.Max(s.P.Y, s.Q.Y));
        var dx = Math.Max(Math.Max(x0 - p.X, 0), p.X - x1);
        var dy = Math.Max(Math.Max(y0 - p.Y, 0), p.Y - y1);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
