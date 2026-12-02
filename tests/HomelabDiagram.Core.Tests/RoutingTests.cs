using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Tests;

public class RoutingTests
{
    private static DiagramLayout ExampleLayout() =>
        new LayoutCache().Build(AutoPlace.Apply(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")))),
            new RenderOptions());

    [Fact]
    public void Example_cables_do_not_run_through_other_cards()
    {
        var layout = ExampleLayout();
        var project = ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));
        IEnumerable<string> Ancestry(string id)
        {
            for (var n = project.Find(id); n is not null; n = n.Parent is { } up ? project.Find(up) : null) yield return n.Id;
        }
        var hits = new List<string>();
        foreach (var c in layout.Links)
        {
            // a link into an item or a zone is drawn over the card it is in
            var ends = new[] { c.Link.A.Node, c.Link.B.Node }.SelectMany(Ancestry).ToHashSet();
            foreach (var n in layout.Nodes.Values.Where(n => !ends.Contains(n.Node.Id) && n.Node is not AreaNode))
            {
                var r = n.Bounds;
                for (var i = 0; i < c.Points.Count - 1; i++)
                {
                    var (p, q) = (c.Points[i], c.Points[i + 1]);
                    var hit = Math.Abs(p.Y - q.Y) < 0.01
                        ? p.Y > r.Y && p.Y < r.Bottom && Math.Max(p.X, q.X) > r.X && Math.Min(p.X, q.X) < r.Right
                        : p.X > r.X && p.X < r.Right && Math.Max(p.Y, q.Y) > r.Y && Math.Min(p.Y, q.Y) < r.Bottom;
                    if (hit) hits.Add($"{c.Link.Id} through {n.Node.Id}");
                }
            }
        }
        Assert.True(hits.Count == 0, string.Join("\n", hits.Distinct()));
    }

    [Fact]
    public void Routes_are_orthogonal_and_end_at_their_ports()
    {
        foreach (var c in ExampleLayout().Links)
        {
            for (var i = 0; i < c.Points.Count - 1; i++)
                Assert.True(Math.Abs(c.Points[i].X - c.Points[i + 1].X) < 0.01 || Math.Abs(c.Points[i].Y - c.Points[i + 1].Y) < 0.01, c.Link.Id);
            Assert.Equal(c.A.Point, c.Points[0]);
            Assert.Equal(c.B.Point, c.Points[^1]);
        }
    }

    [Fact]
    public void Manual_waypoints_are_kept()
    {
        var p = TestData.Small().Run(new HomelabDiagram.Core.Commands.SetLinkRoute { Id = "c1", Waypoints = [new Pt(0, 240)] });
        var layout = new LayoutCache().Build(p, new RenderOptions());
        Assert.Contains(layout.Links.Single(c => c.Link.Id == "c1").Points, q => Math.Abs(q.Y - 240) < 0.01);
    }

    /// <summary>The knock-out boxes of a cable's speed tags at the ends on <paramref name="node"/> (x, width).</summary>
    private static List<(double X, double W)> TagBoxes(DiagramLayout layout, RoutedLink rc, string node)
    {
        var boxes = new List<(double, double)>();
        foreach (var label in LinkRenderer.Labels(layout.Ctx, rc)?.Children ?? [])
        {
            if (label.Children is not [var rect, var text] || text.Text != rc.Link.Speed) continue;
            double Attr(string k) => double.Parse(rect.Attrs.First(a => a.Key == k).Value, System.Globalization.CultureInfo.InvariantCulture);
            var end = rc.A.NodeId == node ? rc.A : rc.B;
            if (rc.A.NodeId != node && rc.B.NodeId != node) continue;
            // a cable has a tag at both ends; keep the one next to this node's end
            if (Math.Abs(Attr("x") - end.Point.X) < 40) boxes.Add((Attr("x"), Attr("width")));
        }
        return boxes;
    }

    [Fact]
    public void Speed_tags_never_reach_past_a_cards_side()
    {
        var layout = ExampleLayout();
        foreach (var rc in layout.Links.Where(c => c.Link.Kind == LinkKind.Cable))
            foreach (var end in new[] { rc.A, rc.B }.Where(e => !e.OnRow && layout.Nodes[e.NodeId].Node is DeviceNode))
            {
                var card = layout.Nodes[end.NodeId].Bounds;
                foreach (var (x, w) in TagBoxes(layout, rc, end.NodeId))
                    Assert.True(x >= card.X && x + w <= card.Right, $"{rc.Link.Id}: tag {x:0.#}–{x + w:0.#} outside {end.NodeId} {card.X:0.#}–{card.Right:0.#}");
            }
    }

    [Fact]
    public void Cables_from_the_right_leave_room_for_their_speed_tags_before_the_corner()
    {
        // a NAS bonded to a switch far to its right: both cables slide to the NAS's right end (round-3 R3-5)
        var p = new Project { Vlans = [new Vlan { Id = "30", Name = "SERVERS", Color = "#f0883e" }] }.Run(
            new AddNode { Node = new DeviceNode { Id = "sw", Role = "switch", Name = "Switch", X = 1200, Y = 0, Ports = [new Port { Id = "p1", Untagged = "30" }, new Port { Id = "p2", Untagged = "30" }] } },
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "vault", Type = "NAS", Vlan = "30", X = 0, Y = 300, Ports = [new Port { Id = "eth0", Untagged = "30" }, new Port { Id = "eth1", Untagged = "30" }] } },
            new Connect { Link = new Link { Id = "c1", A = new("sw", "p1"), B = new("nas", "eth0"), Speed = "10G" } },
            new Connect { Link = new Link { Id = "c2", A = new("sw", "p2"), B = new("nas", "eth1"), Speed = "2.5G" } });
        var layout = new LayoutCache().Build(p, new RenderOptions());
        var card = layout.Nodes["nas"].Bounds;
        var tags = layout.Links.SelectMany(rc => TagBoxes(layout, rc, "nas")).OrderBy(t => t.X).ToList();
        Assert.Equal(2, tags.Count);
        Assert.All(tags, t => Assert.True(t.X + t.W <= card.Right - 12, $"tag ends at {t.X + t.W:0.#}, the corner starts at {card.Right - 12:0.#}"));
        Assert.True(tags[0].X + tags[0].W <= tags[1].X, "the two tags overlap");
        // the cables still enter near the right end, towards their peer
        Assert.All(layout.Links, rc => Assert.True(rc.B.Point.X > card.Right - 120, $"{rc.Link.Id} enters at {rc.B.Point.X:0.#}"));
    }
}
