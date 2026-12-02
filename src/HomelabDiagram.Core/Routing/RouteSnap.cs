using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// Snapping while a link's corner or stretch is dragged by hand: to the x or y of the points that matter (the link's own two
/// ends, its corners, the ports of cards nearby) when one is within the tolerance, else to the grid. That way a stretch lines
/// up exactly with a port that isn't on the grid.
/// </summary>
public static class RouteSnap
{
    /// <summary>The grid a hand-made route snaps to when no point is near.</summary>
    public const double Grid = 4;

    /// <summary>A snapped coordinate, and the point it lines up with (null: the grid).</summary>
    public readonly record struct Axis(double Value, Pt? With);

    /// <summary>The X: to the nearest X of <paramref name="points"/> within <paramref name="tolerance"/>, else to the grid.</summary>
    public static Axis X(double x, IEnumerable<Pt> points, double tolerance) => Snap(x, points.Select(p => (p.X, p)), tolerance);

    /// <summary>The Y: to the nearest Y of <paramref name="points"/> within <paramref name="tolerance"/>, else to the grid.</summary>
    public static Axis Y(double y, IEnumerable<Pt> points, double tolerance) => Snap(y, points.Select(p => (p.Y, p)), tolerance);

    private static Axis Snap(double v, IEnumerable<(double V, Pt From)> targets, double tolerance)
    {
        // of points in line with each other the last one wins: ports and link ends come after the route's own corners
        (double V, Pt From)? best = null;
        foreach (var t in targets)
            if (Math.Abs(t.V - v) <= tolerance && (best is null || Math.Abs(t.V - v) <= Math.Abs(best.Value.V - v) + 0.001)) best = t;
        return best is { } b ? new Axis(b.V, b.From) : new Axis(Math.Round(v / Grid) * Grid, null);
    }

    /// <summary>
    /// The points a route being edited lines up with: its own ends and corners, and where links meet cards (ports, and the
    /// ends of other links) within <paramref name="radius"/> of <paramref name="near"/>.
    /// </summary>
    public static List<Pt> Targets(RouteEdit route, DiagramLayout layout, Pt near, double radius)
    {
        var pts = route.Points();
        bool Near(Pt q) => Math.Abs(q.X - near.X) <= radius && Math.Abs(q.Y - near.Y) <= radius;
        foreach (var n in layout.Nodes.Values)
        {
            if (n.Ports.Count == 0 || !n.Bounds.Inflate(radius).Contains(near)) continue;
            foreach (var a in n.Ports.Values)
                foreach (var q in new[] { n.Abs(a.Top), n.Abs(a.Bottom) })
                    if (Near(q)) pts.Add(q);
        }
        foreach (var l in layout.Links)
            foreach (var q in new[] { l.A.Point, l.B.Point })
                if (Near(q)) pts.Add(q);
        return pts;
    }
}
