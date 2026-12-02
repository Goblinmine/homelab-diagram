using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Tests;

public class RouteEditTests
{
    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions());

    private static RoutedLink Routed(Project p, string id) => Layout(p).Links.Single(c => c.Link.Id == id);

    private static (Project P, RoutedLink C) Apply(Project p, string id, Func<RouteEdit, RouteEdit> edit)
    {
        var rc = Routed(p, id);
        var cmd = edit(RouteEdit.From(rc)).ToCommand(rc.Link, Layout(p).Nodes);
        var p2 = p.Run(cmd);
        return (p2, Routed(p2, id));
    }

    private static void AssertOrthogonal(RoutedLink c)
    {
        for (var i = 0; i < c.Points.Count - 1; i++)
            Assert.True(Math.Abs(c.Points[i].X - c.Points[i + 1].X) < 0.01 || Math.Abs(c.Points[i].Y - c.Points[i + 1].Y) < 0.01);
        Assert.Equal(c.A.Point, c.Points[0]);
        Assert.Equal(c.B.Point, c.Points[^1]);
    }

    [Fact]
    public void Editing_nothing_keeps_the_drawn_route()
    {
        var p = TestData.Small();
        var before = Routed(p, "c2");
        var (_, after) = Apply(p, "c2", e => e);
        Assert.Equal(before.Points, after.Points);
    }

    [Fact]
    public void Every_stretch_can_be_moved_and_the_ports_stay()
    {
        var p = TestData.Small();
        var start = Routed(p, "c2");
        var n = RouteEdit.From(start).Segments().Count;
        for (var i = 0; i < n; i++)
        {
            var edit = RouteEdit.From(start);
            var seg = edit.Segments()[i];
            if (seg.Length < 0.5) continue;
            var target = seg.Vertical ? seg.P.X + 40 : seg.P.Y + 40;
            var (_, c) = Apply(p, "c2", e => e.MoveSegment(i, target));
            AssertOrthogonal(c);
            Assert.Equal(start.A.Point, c.A.Point);
            Assert.Equal(start.B.Point, c.B.Point);
            Assert.Contains(c.Points.Zip(c.Points.Skip(1)), s => seg.Vertical
                ? Math.Abs(s.First.X - target) < 0.01 && Math.Abs(s.Second.X - target) < 0.01
                : Math.Abs(s.First.Y - target) < 0.01 && Math.Abs(s.Second.Y - target) < 0.01);
        }
    }

    [Fact]
    public void Corners_move_freely()
    {
        var p = TestData.Small();
        var edit = RouteEdit.From(Routed(p, "c2"));
        var (k, pt) = edit.Corners()[0];
        var to = new Pt(pt.X + 64, pt.Y + 16);
        var (_, c) = Apply(p, "c2", e => e.MoveCorner(k, to));
        AssertOrthogonal(c);
        Assert.Contains(to, c.Points);
    }

    [Fact]
    public void A_bend_adds_corners()
    {
        var p = TestData.Small();
        var before = Routed(p, "c2");
        var seg = RouteEdit.From(before).Segments().First(s => s.Length > 60);
        var mid = new Pt((seg.P.X + seg.Q.X) / 2, (seg.P.Y + seg.Q.Y) / 2);
        var (_, c) = Apply(p, "c2", e => e.AddBend(mid));
        AssertOrthogonal(c);
        Assert.Equal(before.Points.Count + 4, c.Points.Count);
    }

    [Fact]
    public void A_corner_can_be_removed_and_its_neighbours_join_up_straight()
    {
        var p = TestData.Small();
        var seg = RouteEdit.From(Routed(p, "c2")).Segments().First(s => s.Length > 60);
        var (bent, c) = Apply(p, "c2", e => e.AddBend(new Pt((seg.P.X + seg.Q.X) / 2, (seg.P.Y + seg.Q.Y) / 2)));
        var corners = RouteEdit.From(c).Corners();
        var removable = 0;
        foreach (var (k, pt) in corners)
        {
            if (RouteEdit.From(c).WithoutCorner(k) is null) continue;
            removable++;
            var (_, after) = Apply(bent, "c2", e => e.WithoutCorner(k)!);
            AssertOrthogonal(after);
            // an orthogonal line loses its corners in pairs (a bend's corner takes the whole little detour along)
            Assert.True(after.Points.Count <= c.Points.Count - 2 && (c.Points.Count - after.Points.Count) % 2 == 0);
            Assert.DoesNotContain(pt, after.Points);
            Assert.Equal(c.A.Point, after.A.Point);
            Assert.Equal(c.B.Point, after.B.Point);
        }
        // the bend's four corners can go (and the route's own two, through the bend's stretches)
        Assert.True(removable >= 4, $"{removable} of {corners.Count}");

        // one undo step
        var h = new History(bent);
        var k0 = corners.First(x => RouteEdit.From(c).WithoutCorner(x.Index) is not null).Index;
        Assert.True(h.Dispatch(RouteEdit.From(c).WithoutCorner(k0)!.ToCommand(bent.FindLink("c2")!, Layout(bent).Nodes)).Ok);
        h.Undo();
        Assert.Equal(bent.FindLink("c2")!.Waypoints, h.Current.FindLink("c2")!.Waypoints);
    }

    [Fact]
    public void A_route_with_two_corners_keeps_them()
    {
        var c = Routed(TestData.Small(), "c2");
        var edit = RouteEdit.From(c);
        Assert.Equal(2, edit.Corners().Count);
        Assert.All(edit.Corners(), x => Assert.Null(edit.WithoutCorner(x.Index)));
    }

    [Fact]
    public void A_dragged_stretch_lines_up_exactly_with_a_port_off_the_grid()
    {
        // the server one pixel off the grid: the cable's end is too
        var p = TestData.Small().Run(new MoveNode { Id = "srv", X = 501, Y = 300 });
        var layout = Layout(p);
        var rc = layout.Links.Single(c => c.Link.Id == "c2");
        var port = rc.B.Point;
        Assert.NotEqual(0, port.X % RouteSnap.Grid);
        var across = RouteEdit.From(rc).Segments().First(s => !s.Vertical && s.Length > 60);
        var bent = RouteEdit.From(rc).AddBend(new Pt((across.P.X + across.Q.X) / 2, across.P.Y));
        // the bend's last upright stretch, dragged to a few pixels beside the port
        var i = bent.Segments().FindLastIndex(s => s.Vertical && s.Length >= 0.5 && s.Target >= 0 && s.Target < bent.Waypoints.Count);
        var targets = RouteSnap.Targets(bent, layout, new Pt(port.X, bent.Segments()[i].P.Y), 400);
        var x = RouteSnap.X(port.X - 5, targets, 6);
        Assert.Equal(port.X, x.Value);
        Assert.Equal(port.X, x.With?.X);
        var lined = bent.MoveSegment(i, x.Value).Points();
        Assert.Contains(lined.Zip(lined.Skip(1)), s => s.First.X == port.X && s.Second.X == port.X && s.First.Y < port.Y - RouteEdit.Stub - 20);
        // further away than the tolerance (and from any other point): the grid
        var free = RouteSnap.X(port.X + 31, [port], 6);
        Assert.Null(free.With);
        Assert.Equal(0, free.Value % RouteSnap.Grid);
        // a corner lines up with the port of another card near it
        var pc = layout.Links.Single(c => c.Link.Id == "c1").B.Point;
        var y = RouteSnap.Y(pc.Y + 4, RouteSnap.Targets(bent, layout, pc, 400), 6);
        Assert.Equal(pc.Y, y.Value);
    }

    [Fact]
    public void An_end_can_move_to_the_other_edge_and_along_it()
    {
        var p = TestData.Small();
        var layout = Layout(p);
        var pc = layout.Nodes["pc"];
        var anchor = pc.Ports["eth0"];
        var (p2, c) = Apply(p, "c1", e => e.MoveEnd(false, new Pt(pc.X + 30, pc.Y + pc.Height), pc, anchor));
        Assert.False(c.B.FromAbove);
        Assert.Equal(PortSide.Bottom, p2.FindLink("c1")!.B.Side);
        AssertOrthogonal(c);
        if (anchor.SlideBottom is { } range)
            Assert.Equal(pc.X + Math.Clamp(30, range.Min, range.Max), c.B.Point.X, 1);
        // reset brings the automatic route back
        var p3 = p2.Run(new SetLinkRoute { Id = "c1" });
        Assert.False(p3.FindLink("c1")!.Manual);
    }

    [Fact]
    public void Placed_ends_survive_save_and_load()
    {
        var (p, _) = Apply(TestData.Small(), "c2", e => e.MoveSegment(1, 200));
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        Assert.Equal(p.FindLink("c2"), back.FindLink("c2"), new CableComparer());
    }

    private sealed class CableComparer : IEqualityComparer<Link?>
    {
        public bool Equals(Link? x, Link? y) => x is not null && y is not null && x.A == y.A && x.B == y.B && x.Waypoints.SequenceEqual(y.Waypoints);
        public int GetHashCode(Link? c) => 0;
    }
}

public class PortSyncTests
{
    private static Port PortOf(Project p, string node, string port) => ((DeviceNode)p.Find(node)!).Ports.Single(x => x.Id == port);

    [Fact]
    public void Changing_a_ports_networks_updates_the_other_end()
    {
        var p = TestData.Small().Run(new SetPort
        {
            Node = "sw",
            Port = "p2",
            SyncPeer = true,
            Props = new JsonObject { ["untagged"] = "20", ["tagged"] = new JsonArray("10") },
        });
        var pc = PortOf(p, "pc", "eth0");
        Assert.Equal("20", pc.Untagged);
        Assert.Equal(["10"], pc.Tagged);
    }

    [Fact]
    public void Other_port_changes_and_sync_off_leave_the_other_end_alone()
    {
        var p = TestData.Small().Run(new SetPort { Node = "sw", Port = "p2", SyncPeer = true, Props = new JsonObject { ["label"] = "uplink" } });
        Assert.Equal("10", PortOf(p, "pc", "eth0").Untagged);
        p = p.Run(new SetPort { Node = "sw", Port = "p2", Props = new JsonObject { ["untagged"] = "20" } });
        Assert.Equal("10", PortOf(p, "pc", "eth0").Untagged);
    }

    [Fact]
    public void Connect_can_share_networks_with_an_empty_end()
    {
        var p = TestData.Small().Run(
            new AddPort { Node = "sw", Port = new Port { Id = "p3", Untagged = "20" } },
            new AddNode { Node = new DeviceNode { Id = "nas", Name = "NAS", Ports = [new Port { Id = "eth0" }] } },
            new Connect { Link = new Link { Id = "c3", A = new("sw", "p3"), B = new("nas", "eth0") }, ShareNetworks = true });
        Assert.Equal("20", PortOf(p, "nas", "eth0").Untagged);
    }
}
