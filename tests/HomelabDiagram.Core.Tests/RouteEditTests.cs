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

    private static RoutedCable Routed(Project p, string id) => Layout(p).Cables.Single(c => c.Cable.Id == id);

    private static (Project P, RoutedCable C) Apply(Project p, string id, Func<RouteEdit, RouteEdit> edit)
    {
        var rc = Routed(p, id);
        var cmd = edit(RouteEdit.From(rc)).ToCommand(rc.Cable, Layout(p).Nodes);
        var p2 = p.Run(cmd);
        return (p2, Routed(p2, id));
    }

    private static void AssertOrthogonal(RoutedCable c)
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
    public void An_end_can_move_to_the_other_edge_and_along_it()
    {
        var p = TestData.Small();
        var layout = Layout(p);
        var pc = layout.Nodes["pc"];
        var anchor = pc.Ports["eth0"];
        var (p2, c) = Apply(p, "c1", e => e.MoveEnd(false, new Pt(pc.X + 30, pc.Y + pc.Height), pc, anchor));
        Assert.False(c.B.FromAbove);
        Assert.Equal(PortSide.Bottom, p2.FindCable("c1")!.B.Side);
        AssertOrthogonal(c);
        if (anchor.SlideBottom is { } range)
            Assert.Equal(pc.X + Math.Clamp(30, range.Min, range.Max), c.B.Point.X, 1);
        // reset brings the automatic route back
        var p3 = p2.Run(new SetCableWaypoints { Id = "c1" });
        Assert.False(p3.FindCable("c1")!.Manual);
    }

    [Fact]
    public void Placed_ends_survive_save_and_load()
    {
        var (p, _) = Apply(TestData.Small(), "c2", e => e.MoveSegment(1, 200));
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        Assert.Equal(p.FindCable("c2"), back.FindCable("c2"), new CableComparer());
    }

    private sealed class CableComparer : IEqualityComparer<Cable?>
    {
        public bool Equals(Cable? x, Cable? y) => x is not null && y is not null && x.A == y.A && x.B == y.B && x.Waypoints.SequenceEqual(y.Waypoints);
        public int GetHashCode(Cable? c) => 0;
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
            new Connect { Cable = new Cable { Id = "c3", A = new("sw", "p3"), B = new("nas", "eth0") }, ShareNetworks = true });
        Assert.Equal("20", PortOf(p, "nas", "eth0").Untagged);
    }
}
