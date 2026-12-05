using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Mcp;

/// <summary>
/// Where things are drawn, for <c>get_node</c> and <c>route_link</c>: a card's rectangle and a link's route in diagram
/// coordinates (the ones <c>route_link</c> takes), and what a route runs through or along: the cards it passes under and the
/// links it lies on top of.
/// </summary>
internal static class RouteReport
{
    /// <summary>The diagram as the editor lays it out (a card without a position where the editor would put it); laid out once
    /// per project (one call after another on an unchanged diagram reads the same one).</summary>
    public static DiagramLayout Drawn(Project p) => Laid.GetValue(p, q =>
    {
        if (q.TopLevel.Any(n => n.X is null || n.Y is null)) q = AutoPlace.Apply(q);
        return new LayoutCache().Build(q, new RenderOptions { Editor = true });
    });

    private static readonly ConditionalWeakTable<Project, DiagramLayout> Laid = new();

    /// <summary>"x 120, y 340, 260 × 120": a rectangle in diagram px.</summary>
    public static string Box(Rect r) => string.Create(CultureInfo.InvariantCulture,
        $"x {Math.Round(r.X)}, y {Math.Round(r.Y)}, {Math.Round(r.W)} × {Math.Round(r.H)}");

    /// <summary>"[[120,340],[120,400]]": points as route_link takes them.</summary>
    public static string Points(IEnumerable<Pt> pts) =>
        "[" + string.Join(",", pts.Select(q => string.Create(CultureInfo.InvariantCulture, $"[{Math.Round(q.X)},{Math.Round(q.Y)}]"))) + "]";

    /// <summary>Where a node is drawn: a card's rectangle, or the box of a zone or item inside its card. Null when it isn't drawn.</summary>
    public static Rect? BoundsOf(DiagramLayout l, Project p, string id)
    {
        if (l.Nodes.TryGetValue(id, out var n)) return n.Bounds;
        return l.Nodes.TryGetValue(DiagramLayout.TopLevelOf(p, id), out var card) && card.Regions.FirstOrDefault(r => r.Id == id) is { } region
            ? card.Abs(region.Rect)
            : null;
    }

    /// <summary>
    /// The link's route as drawn: automatic or by hand, its points from end a to end b and the edges its ends touch, then the
    /// cards it runs under (other than its ends'), its ends' own cards when it runs back across them, and the links it lies on
    /// top of. Null when it isn't drawn.
    /// </summary>
    public static string? Describe(DiagramLayout l, Project p, string linkId)
    {
        if (l.Links.FirstOrDefault(x => x.Link.Id == linkId) is not { } drawn) return null;
        var link = drawn.Link;
        var pts = CableRouter.Clean([.. drawn.Points]);
        // the stretches between the stubs out of its ends: a port sits a little inside its card (below a device's tab strip)
        var middle = Segments(pts).Skip(1).SkipLast(1).ToList();
        var sb = new StringBuilder();
        sb.Append(link.Manual ? "Route (by hand" : "Route (automatic")
          .Append(", diagram px, end a to end b): ").Append(Points(pts))
          .Append("; a leaves its ").Append(Side(drawn.A.Side)).Append(" edge, b is entered at its ").Append(Side(drawn.B.Side)).Append(" edge.\n");
        if (Bonds.For(p, linkId) is { } bond && bond.Members[0].Id != linkId)
            sb.Append("It follows the route of its bond's first cable, ").Append(bond.Members[0].Id).Append(".\n");

        var (ta, tb) = (DiagramLayout.TopLevelOf(p, link.A.Node), DiagramLayout.TopLevelOf(p, link.B.Node));
        var under = new List<string>();
        var own = new List<string>();
        foreach (var card in l.Cards)
        {
            var id = card.Node.Id;
            var mine = id == ta || id == tb;
            // a link into a zone or item runs over its own card on purpose: only the box it ends on counts there
            var box = card.Bounds;
            if (mine && (id == ta && link.A.Node != id || id == tb && link.B.Node != id)) continue;
            if (!(mine ? middle : Segments(pts)).Any(s => Through(s.P, s.Q, box))) continue;
            (mine ? own : under).Add(id);
        }
        foreach (var (end, top) in new[] { (link.A.Node, ta), (link.B.Node, tb) })
            if (end != top && BoundsOf(l, p, end) is { } box && middle.Any(s => Through(s.P, s.Q, box)))
                own.Add(end);

        // other links on the same line (not its bond, not its bundle: those share their way on purpose)
        var bonded = Bonds.Of(p).SelectMany(b => b.Members.Select(m => (m.Id, First: b.Members[0].Id))).ToDictionary(t => t.Id, t => t.First);
        string Group(Link x) => bonded.TryGetValue(x.Id, out var first) ? "bond " + first : $"{x.A.Node}|{x.A.Port}|{x.Kind}|{x.Label}|{x.Vlan}";
        var mineGroup = Group(link);
        var along = new Dictionary<string, double>();
        var crossings = 0;
        foreach (var other in l.Links.Where(x => x.Link.Id != linkId && Group(x.Link) != mineGroup))
            foreach (var s in Segments(pts))
                foreach (var o in Segments(other.Points))
                {
                    var shared = Shared(s.P, s.Q, o.P, o.Q);
                    if (shared > 4) along[other.Link.Id] = along.GetValueOrDefault(other.Link.Id) + shared;
                    else if (Crosses(s.P, s.Q, o.P, o.Q)) crossings++;
                }

        if (under.Count == 0 && own.Count == 0) sb.Append("It runs under no card");
        else
        {
            if (under.Count > 0) sb.Append("It runs under ").AppendJoin(", ", under);
            if (own.Count > 0) sb.Append(under.Count > 0 ? "; and back across " : "It runs back across ").AppendJoin(", ", own).Append(" (the box it ends on: use the other edge)");
        }
        sb.Append(along.Count == 0 ? ", lies on top of no other link" : "; it lies on top of ")
          .AppendJoin(", ", along.OrderByDescending(kv => kv.Value).Select(kv => string.Create(CultureInfo.InvariantCulture, $"{kv.Key} for {Math.Round(kv.Value)} px")));
        sb.Append(crossings switch { 0 => " and crosses no other link.", 1 => " and crosses 1 other link.", _ => $" and crosses {crossings} other links." });
        return sb.ToString();
    }

    private static string Side(PortSide s) => s.ToString().ToLowerInvariant();

    private static IEnumerable<(Pt P, Pt Q)> Segments(IReadOnlyList<Pt> pts)
    {
        for (var i = 0; i < pts.Count - 1; i++) yield return (pts[i], pts[i + 1]);
    }

    /// <summary>Does an orthogonal stretch run through the inside of a rectangle (more than touching its edge)?</summary>
    private static bool Through(Pt p, Pt q, Rect r)
    {
        if (Math.Abs(p.Y - q.Y) < 0.01)
            return p.Y > r.Y + 1 && p.Y < r.Bottom - 1 && Math.Max(p.X, q.X) > r.X + 1 && Math.Min(p.X, q.X) < r.Right - 1;
        return p.X > r.X + 1 && p.X < r.Right - 1 && Math.Max(p.Y, q.Y) > r.Y + 1 && Math.Min(p.Y, q.Y) < r.Bottom - 1;
    }

    /// <summary>How long two stretches run on the same line (within 3 px).</summary>
    private static double Shared(Pt p, Pt q, Pt u, Pt v)
    {
        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
        if (h1 != (Math.Abs(u.Y - v.Y) < 0.01) || (h1 ? Math.Abs(p.Y - u.Y) : Math.Abs(p.X - u.X)) > 3) return 0;
        var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
        return Math.Max(0, Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)));
    }

    private static bool Crosses(Pt p, Pt q, Pt u, Pt v)
    {
        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
        if (h1 == (Math.Abs(u.Y - v.Y) < 0.01)) return false;
        var (h, hb, vt, vb) = h1 ? (p, q, u, v) : (u, v, p, q);
        return vt.X > Math.Min(h.X, hb.X) && vt.X < Math.Max(h.X, hb.X) && h.Y > Math.Min(vt.Y, vb.Y) && h.Y < Math.Max(vt.Y, vb.Y);
    }
}
