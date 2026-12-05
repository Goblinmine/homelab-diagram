using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Mcp;

/// <summary>The tools that change the layout: <c>arrange</c> (the editor's Arrange) and <c>route_link</c> (a route by hand).</summary>
internal static partial class ChangeTools
{
    // ------------------------------------------------------------------ arrange

    private static ToolOutcome Arrange(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        if (p.TopLevel.Any(n => n.X is null || n.Y is null))
            throw new Refused("Some cards have no place yet: the editor places them when it draws the diagram. Call arrange again after this call's answer.");
        var bounds = ctx.CardBounds ?? RouteReport.Drawn(p).Nodes.ToDictionary(kv => kv.Key, kv => kv.Value.Bounds);
        var map = !p.TopLevel.Any(n => n is AreaNode) ? AreaMap.Empty : ctx.Areas.IsEmpty ? Areas.Of(p, bounds) : ctx.Areas;
        AreaNode? area = null;
        if (Text(a, "area") is { } areaId)
        {
            var n = NodeArg(p, areaId, "area");
            area = n as AreaNode ?? throw new Refused($"{Named(n)} is {A(n)}, not an area (a room, rack or site): arrange takes an area's id, or nothing for the whole diagram.");
            if (Locks.IsPinned(area)) throw new Refused($"{Named(area)} is locked in place by the user; ask them to unlock it first.");
        }

        var batch = area is null ? AutoPlace.ArrangeAll(p, map) : AutoPlace.ArrangeArea(p, map, area.Id);
        var w = new Work(p);
        w.DoAll(batch.Commands);

        var moved = batch.Commands.OfType<MoveNode>().Where(m => p.Find(m.Id) is { } n && (n.X != m.X || n.Y != m.Y)).Select(m => m.Id).ToHashSet();
        var resized = batch.Commands.OfType<SetNodeProps>().Select(c => c.Id).Distinct()
            .Count(id => p.Find(id) is AreaNode was && w.P.Find(id) is AreaNode now && (was.W != now.W || was.H != now.H));
        var routes = batch.Commands.OfType<SetLinkRoute>().Select(c => c.Id).Distinct().Count();
        var locked = p.TopLevel.Count(n => Locks.IsPinned(n) && (area is null || map.Inside(area.Id).Contains(n.Id)));
        var what = area is null ? "the whole diagram" : Named(area);
        var parts = new List<string> { $"{moved.Count(id => p.Find(id) is not AreaNode)} card{S(moved.Count(id => p.Find(id) is not AreaNode))} moved" };
        if (moved.Any(id => p.Find(id) is AreaNode)) parts.Add($"{moved.Count(id => p.Find(id) is AreaNode)} area{S(moved.Count(id => p.Find(id) is AreaNode))} moved");
        if (resized > 0) parts.Add($"{resized} area{S(resized)} resized to fit");
        if (routes > 0) parts.Add($"{routes} hand-made route{S(routes)} reset (the editor routes them again)");
        var summary = $"Arranged {what}: {string.Join(", ", parts)}.";
        if (locked > 0) summary += $" {locked} locked card{S(locked)} stayed.";
        var (before, after) = (Extent(p, bounds, p), Extent(w.P, bounds, p));
        if (before is { } b0 && after is { } b1)
            summary += string.Create(CultureInfo.InvariantCulture, $" The diagram was {Math.Round(b0.W)} × {Math.Round(b0.H)} px, now {Math.Round(b1.W)} × {Math.Round(b1.H)} px.");
        return area is null ? w.Done(summary, N("Assistant: arrange the diagram")) : w.Done(summary, N("Assistant: arrange {0}"), area.DisplayName);
    }

    private static string S(int n) => n == 1 ? "" : "s";

    /// <summary>What the placed top-level nodes of <paramref name="q"/> cover: the cards at their new places with the sizes they
    /// are drawn with in <paramref name="was"/> (an arrangement moves cards and resizes only frames).</summary>
    private static Rect? Extent(Project q, IReadOnlyDictionary<string, Rect> bounds, Project was)
    {
        Rect? all = null;
        foreach (var n in q.TopLevel)
        {
            if (n.X is not { } x || n.Y is not { } y) continue;
            Rect r;
            if (n is AreaNode an) r = Areas.Frame(an);
            else if (bounds.TryGetValue(n.Id, out var b) && was.Find(n.Id) is { X: { } x0, Y: { } y0 }) r = b with { X = b.X + x - x0, Y = b.Y + y - y0 };
            else continue;
            all = all is { } u ? Union(u, r) : r;
        }
        return all;
    }

    private static Rect Union(Rect a, Rect b)
    {
        var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        return new Rect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    // ------------------------------------------------------------------ route_link

    private static ToolOutcome RouteLink(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var id = Text(a, "id") ?? throw new ArgumentException("id is required");
        var link = p.FindLink(id) ?? throw new Refused(p.Find(id) is { } node
            ? $"{Named(node)} is a node: route_link takes a link's id (get_node lists a card's links)."
            : $"There is no link with id '{id}'. get_node on a card lists its links.");
        if (!p.Shows(link.Kind)) throw new Refused($"{id} is a {KindWord(link.Kind)} link, and that layer is hidden: it isn't drawn.");
        if (Bonds.For(p, id) is { } bond && bond.Members[0].Id != id)
            throw new Refused($"{id} is a cable of the bond {bond.Text}: its cables are drawn as one bundle along the route of the first one, {bond.Members[0].Id}. Route that one.");
        var reset = Bool(a, "reset") == true;
        var points = PointsArg(a);
        var (wantA, wantB) = (SideArg(a, "side_a"), SideArg(a, "side_b"));
        if (reset && (points.Count > 0 || wantA is not null || wantB is not null))
            throw new ArgumentException("reset takes no points or sides: it gives the link back to the editor's routing");
        if (!reset && points.Count == 0 && wantA is null && wantB is null)
            throw new ArgumentException("give points (the corners to run through), side_a or side_b, or reset: true");
        if (p.TopLevel.Any(n => n.X is null || n.Y is null))
            throw new Refused("Some cards have no place yet: the editor places them when it draws the diagram. Route the link after this call's answer.");

        var w = new Work(p);
        if (reset)
        {
            if (!link.Manual && link.LabelAt is null) return ToolOutcome.Read($"{id} is routed by the editor already: nothing changed.\n{RouteReport.Describe(RouteReport.Drawn(p), p, id)}");
            w.Do(new SetLinkRoute { Id = id });
            if (link.LabelAt is not null) w.Do(new MoveLinkLabel { Id = id });
            return w.Done($"The editor routes {id} again.\n{RouteReport.Describe(RouteReport.Drawn(w.P), w.P, id)}", N("Assistant: reset the route of {0}"), LinkName(p, link));
        }

        var layout = RouteReport.Drawn(p);
        if (layout.Links.FirstOrDefault(l => l.Link.Id == id) is not { } drawn)
            throw new Refused($"{id} isn't drawn: one of its ends isn't in the diagram (see get_problems).");
        var nodes = layout.Nodes;

        // each end: its edge (the one asked for, else the one it touches now) and its spot along it, lined up with the
        // corner next to it where the edge allows
        var cable = link.PortToPort;
        PortRef End(PortRef r, LinkEnd now, PortSide? want, Pt? toward, string which)
        {
            var onPort = r.Port is not null && nodes.TryGetValue(r.Node, out var nl) && nl.Ports.ContainsKey(r.Port);
            if (onPort && !cable)
            {
                if (want is not null && want != now.Side)
                    throw new Refused($"End {which} is the port {r.Port} of {r.Node}: the line leaves it at its top or bottom, whichever faces the other end. Leave side_{which} out.");
                return r with { Side = null, At = null };
            }
            var side = want ?? now.Side;
            if (onPort)
            {
                if (side is PortSide.Left or PortSide.Right)
                    throw new Refused($"End {which} is the port {r.Port} of {r.Node}: a cable leaves a port at its top or bottom. side_{which} takes top or bottom.");
                var node = nodes[r.Node];
                var range = side == PortSide.Top ? node.Ports[r.Port!].SlideTop : node.Ports[r.Port!].SlideBottom;
                double? at = range is { } rg && toward is { } t ? Math.Round(Math.Clamp(t.X - node.X, rg.Min, rg.Max), 1) : null;
                return r with { Side = side, At = at };
            }
            var box = now.Box ?? RouteReport.BoundsOf(layout, p, r.Node) ?? throw new Refused($"End {which} ({r.Node}) isn't drawn.");
            double? along = toward is { } q ? side is PortSide.Left or PortSide.Right ? q.Y - box.Y : q.X - box.X : null;
            return r with { Side = side, At = along is { } v ? Math.Round(Math.Clamp(v, 0, side is PortSide.Left or PortSide.Right ? box.H : box.W), 1) : null };
        }
        var placed = link with
        {
            A = End(link.A, drawn.A, wantA, points.Count > 0 ? points[0] : null, "a"),
            B = End(link.B, drawn.B, wantB, points.Count > 0 ? points[^1] : null, "b"),
        };
        var (pa, sideA, pb, sideB) = cable
            ? CableRouter.HandEnds(nodes, placed) is var (ea, eb) ? (ea.Point, ea.Side, eb.Point, eb.Side) : throw new Refused($"{id} isn't drawn.")
            : LinkRouter.HandEnds(p, nodes, placed) ?? throw new Refused($"{id} isn't drawn.");

        // the corners: out of a side edge straight first, then through each point (up or down to its height, then across to
        // it), then into a side edge straight
        const double Stub = RouteEdit.Stub;
        var corners = new List<Pt>();
        if (sideA is PortSide.Left or PortSide.Right && (points.Count == 0 || Math.Abs(points[0].Y - pa.Y) > 0.5))
            corners.Add(new Pt(pa.X + (sideA == PortSide.Left ? -Stub : Stub), pa.Y));
        corners.AddRange(points);
        if (sideB is PortSide.Left or PortSide.Right && (points.Count == 0 || Math.Abs(points[^1].Y - pb.Y) > 0.5))
            corners.Add(new Pt(pb.X + (sideB == PortSide.Left ? -Stub : Stub), pb.Y));
        var line = CableRouter.Clean(CableRouter.ThroughWaypoints(pa, pb, corners));
        var wps = CableRouter.WaypointsOf(line).Select(q => new Pt(Math.Round(q.X, 1), Math.Round(q.Y, 1))).ToList();
        w.Do(new SetLinkRoute { Id = id, Waypoints = [.. wps], SideA = placed.A.Side, AtA = placed.A.At, SideB = placed.B.Side, AtB = placed.B.At });
        // a bond's other cables follow the first one: corners of their own (an old file may have some) go
        if (Bonds.For(p, id) is { } bundle)
            foreach (var m in bundle.Members.Skip(1).Where(m => !m.Waypoints.IsEmpty))
                w.Do(new SetLinkRoute { Id = m.Id, SideA = m.A.Side, AtA = m.A.At, SideB = m.B.Side, AtB = m.B.At });
        var report = RouteReport.Describe(RouteReport.Drawn(w.P), w.P, id) ?? "";
        return w.Done($"Routed {id} by hand.\n{report}", N("Assistant: route {0}"), LinkName(p, link));
    }

    /// <summary>"nas → switch": a link's ends by name, for its undo label.</summary>
    private static string LinkName(Project p, Link l) =>
        $"{p.Find(l.A.Node)?.DisplayName ?? l.A.Node} → {p.Find(l.B.Node)?.DisplayName ?? l.B.Node}";

    /// <summary>The points argument: [[x, y], …] or [{"x": …, "y": …}, …], in diagram px.</summary>
    private static List<Pt> PointsArg(JsonObject a)
    {
        if (a["points"] is null) return [];
        if (a["points"] is not JsonArray list) throw new ArgumentException("points must be a list of [x, y] pairs");
        if (list.Count > 40) throw new ArgumentException("points takes at most 40 corners");
        static double Num(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.GetValue<double>() is var d && double.IsFinite(d) && Math.Abs(d) < 1e6
            ? d : throw new ArgumentException("each point is [x, y] with two numbers (diagram px)");
        return [.. list.Select(item => item switch
        {
            JsonArray { Count: 2 } xy => new Pt(Num(xy[0]), Num(xy[1])),
            JsonObject o when o.Count == 2 && o.ContainsKey("x") && o.ContainsKey("y") => new Pt(Num(o["x"]), Num(o["y"])),
            _ => throw new ArgumentException("each point is [x, y] with two numbers (diagram px)"),
        })];
    }

    private static PortSide? SideArg(JsonObject a, string key) => Text(a, key)?.ToLowerInvariant() switch
    {
        null => null,
        "top" => PortSide.Top,
        "bottom" => PortSide.Bottom,
        "left" => PortSide.Left,
        "right" => PortSide.Right,
        var s => throw new ArgumentException($"{key} is top, bottom, left or right, not {s}"),
    };
}
