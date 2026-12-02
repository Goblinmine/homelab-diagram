using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Tests;

/// <summary>Link aggregation (LACP): cables with the same bond between the same two cards.</summary>
public class BondTests
{
    /// <summary>A firewall above a switch, one 2.5G trunk cable between them, room for more.</summary>
    private static Project Pair()
    {
        var p = new Project
        {
            Meta = new Meta { Title = "Bond", Domain = "example.com" },
            Vlans = [new Vlan { Id = "10", Tag = "VLAN 10", Name = "LAN", Color = "#58a6ff" }, new Vlan { Id = "20", Tag = "VLAN 20", Name = "IoT", Color = "#3fb950" }],
        };
        static Port P(string id, string label) => new() { Id = id, Label = label };
        return p.Run(
            new AddNode { Node = new DeviceNode { Id = "fw", Role = "firewall", Name = "fw", ShowPortRow = true, X = 0, Y = 0, Ports = [P("wan", "WAN"), P("lan1", "1") with { Tagged = ["10", "20"] }, P("lan2", "2"), P("lan3", "3")] } },
            new AddNode { Node = new DeviceNode { Id = "sw", Role = "switch", Name = "sw", ShowPortRow = true, X = 0, Y = 400, Ports = [P("p1", "1") with { Tagged = ["10", "20"] }, P("p2", "2"), P("p3", "3"), P("p4", "4")] } },
            new Connect { Link = new Link { Id = "c1", A = new("fw", "lan1"), B = new("sw", "p1"), Speed = "2.5G" } });
    }

    private static Project Bonded() => Pair().Run(Connections.BondWith(Pair(), Pair().FindLink("c1")!));

    [Fact]
    public void Bond_with_another_cable_adds_one_beside_it_in_one_step()
    {
        var p = Bonded();
        var bond = Assert.Single(Bonds.Of(p));
        Assert.Equal("LACP", bond.Name);
        Assert.Equal(2, bond.Members.Count);
        var added = bond.Members[1];
        // the free ports next to the cable's own, with its networks and speed (not the WAN port)
        Assert.Equal(("lan2", "p2"), (added.A.Port, added.B.Port));
        Assert.Equal(["10", "20"], p.Find<DeviceNode>("fw")!.Ports.Single(x => x.Id == "lan2").Tagged);
        Assert.Equal(["10", "20"], p.Find<DeviceNode>("sw")!.Ports.Single(x => x.Id == "p2").Tagged);
        Assert.Equal("2.5G", added.Speed);
        Assert.Equal("LACP · 2 × 2.5G", bond.Text);
        Assert.Empty(Problems.Check(p));

        // a third one: the next free ports; without any, new ports like the cable's own
        p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));
        p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));
        var four = Assert.Single(Bonds.Of(p));
        Assert.Equal(4, four.Members.Count);
        var fwPorts = p.Find<DeviceNode>("fw")!.Ports;
        Assert.Equal(5, fwPorts.Count);   // wan, lan1–3 and a new one (the WAN port is never taken)
        Assert.Equal(["10", "20"], fwPorts[^1].Tagged);
        Assert.Equal("LACP · 4 × 2.5G", four.Text);

        // one undo step
        var h = new History(Pair());
        Assert.True(h.Dispatch(Connections.BondWith(h.Current, h.Current.FindLink("c1")!)).Ok);
        h.Undo();
        Assert.Single(h.Current.Links);
        Assert.Null(h.Current.Links[0].Bond);
    }

    [Fact]
    public void A_bond_takes_ports_of_the_same_kind()
    {
        // an SFP cable: the free RJ45 ports next to it are not taken, a new SFP port is added
        var p = Pair().Run(
            new AddPort { Node = "fw", Port = new Port { Id = "sfp1", Type = PortType.Sfp } },
            new AddPort { Node = "sw", Port = new Port { Id = "sfp1", Type = PortType.Sfp, Untagged = "10" } },
            new Connect { Link = new Link { Id = "c2", A = new("fw", "sfp1"), B = new("sw", "sfp1"), Speed = "10G" } });
        p = p.Run(Connections.BondWith(p, p.FindLink("c2")!));
        var added = Assert.Single(Bonds.Of(p)).Members[1];
        var fwPort = p.Find<DeviceNode>("fw")!.Ports.Single(x => x.Id == added.A.Port);
        var swPort = p.Find<DeviceNode>("sw")!.Ports.Single(x => x.Id == added.B.Port);
        Assert.Equal((PortType.Sfp, PortType.Sfp), (fwPort.Type, swPort.Type));
        Assert.Equal("10", swPort.Untagged);
        Assert.Equal(6, p.Find<DeviceNode>("sw")!.Ports.Count);
        Assert.Equal("LACP · 2 × 10G", Bonds.Of(p)[0].Text);
    }

    [Fact]
    public void A_bond_draws_one_ring_and_one_label_and_no_speed_tags_of_its_own()
    {
        var svg = SvgExporter.Export(Bonded(), new ExportOptions());
        Assert.Single(Regex.Matches(svg, "class=\"bond\""));
        Assert.Single(Regex.Matches(svg, Regex.Escape("LACP · 2 × 2.5G")));
        Assert.DoesNotContain(">2.5G<", svg);
        // the legend explains it
        Assert.Contains("bond", LegendInfo.Of(Bonded()).Used);
    }

    [Fact]
    public void The_cables_of_a_bond_run_side_by_side()
    {
        var layout = new LayoutCache().Build(Bonded(), new RenderOptions());
        var routes = layout.Links.Where(l => l.Link.Kind == LinkKind.Cable).ToList();
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var other = Assert.Single(routes, r => r.Bond is null);
        Assert.True(other.InBond);
        // their longest stretches run parallel at a small fixed distance, along most of the way
        var (p, q) = Longest(lead.Points);
        var (u, v) = Longest(other.Points);
        var horizontal = Math.Abs(p.Y - q.Y) < 0.5;
        Assert.Equal(horizontal, Math.Abs(u.Y - v.Y) < 0.5);
        var gap = horizontal ? Math.Abs(u.Y - p.Y) : Math.Abs(u.X - p.X);
        Assert.InRange(gap, 8, 16);
        var shared = horizontal
            ? Math.Min(Math.Max(p.X, q.X), Math.Max(u.X, v.X)) - Math.Max(Math.Min(p.X, q.X), Math.Min(u.X, v.X))
            : Math.Min(Math.Max(p.Y, q.Y), Math.Max(u.Y, v.Y)) - Math.Max(Math.Min(p.Y, q.Y), Math.Min(u.Y, v.Y));
        Assert.True(shared > 150, $"lead {string.Join(" ", lead.Points)} / other {string.Join(" ", other.Points)}");
        // and don't cross
        Assert.DoesNotContain(Segments(lead.Points), s => Segments(other.Points).Any(t => Cross(s, t)));
        // the ring sits across both
        Assert.Equal(horizontal, lead.Bond!.Horizontal);
        Assert.True(lead.Bond.Across >= gap / 2);
    }

    [Fact]
    public void Cards_side_by_side_get_their_bond_parallel_too()
    {
        var p = Pair().Run(new MoveNode { Id = "sw", X = 900, Y = 0 });
        p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));
        var routes = new LayoutCache().Build(p, new RenderOptions()).Links.Where(l => l.Link.Kind == LinkKind.Cable).ToList();
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var other = Assert.Single(routes, r => r.Bond is null);
        var (a, b) = Longest(lead.Points);
        var (u, v) = Longest(other.Points);
        var horizontal = Math.Abs(a.Y - b.Y) < 0.5;
        Assert.Equal(horizontal, Math.Abs(u.Y - v.Y) < 0.5);
        Assert.InRange(horizontal ? Math.Abs(u.Y - a.Y) : Math.Abs(u.X - a.X), 8, 16);
        // both rows of ports on top, in the same order: over the top, one cable is inside the other at one end and outside it at
        // the other, so they cross once whichever side the second one takes (the fewest the router can do)
        Assert.Equal(1, Segments(lead.Points).Sum(s => Segments(other.Points).Count(t => Cross(s, t))));
    }

    [Fact]
    public void Removing_a_cable_from_a_two_cable_bond_leaves_two_normal_cables()
    {
        var p = Bonded();
        var second = Bonds.Of(p)[0].Members[1];
        p = p.Run(Connections.Unbond(p, second));
        Assert.Empty(Bonds.Of(p));
        Assert.All(p.Links, l => Assert.Null(l.Bond));
        Assert.Empty(Problems.Check(p));
        var svg = SvgExporter.Export(p, new ExportOptions());
        Assert.DoesNotContain("class=\"bond\"", svg);

        // from three, the others stay bonded
        var three = Bonded();
        three = three.Run(Connections.BondWith(three, three.FindLink("c1")!));
        three = three.Run(Connections.Unbond(three, three.FindLink("c1")!));
        Assert.Equal(2, Assert.Single(Bonds.Of(three)).Members.Count);
        Assert.Null(three.FindLink("c1")!.Bond);
    }

    [Fact]
    public void Renaming_a_bond_renames_all_its_cables_and_a_cable_left_alone_is_a_problem()
    {
        var p = Bonded();
        p = p.Run(Connections.RenameBond(p, p.FindLink("c1")!, "lag1"));
        Assert.All(p.Links, l => Assert.Equal("lag1", l.Bond));
        Assert.Equal("lag1 · 2 × 2.5G", Bonds.Of(p)[0].Text);

        // one of them plugged into another device: the bond has one cable on each pair of devices
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "nas", Name = "nas", X = 600, Y = 400, Ports = [new Port { Id = "eth0" }] } });
        var second = p.Links.Single(l => l.Id != "c1");
        p = p.Run(new MoveLinkEnd { Id = second.Id, End = second.A.Node == "sw" ? "a" : "b", To = new PortRef("nas", "eth0") });
        Assert.Empty(Bonds.Of(p));
        var problems = Problems.Check(p);
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, x => x.Message == "The cable between fw and sw is in the bond “lag1”, but no other cable between them is");
    }

    [Fact]
    public void Different_speeds_add_up()
    {
        var p = Bonded();
        var second = Bonds.Of(p)[0].Members[1];
        p = p.Run(new SetLink { Id = second.Id, Props = new() { ["speed"] = "10G" } });
        Assert.Equal("LACP · 12.5G", Bonds.Of(p)[0].Text);
    }

    private static IEnumerable<(Pt P, Pt Q)> Segments(IReadOnlyList<Pt> pts) => Enumerable.Range(0, pts.Count - 1).Select(i => (pts[i], pts[i + 1]));

    private static bool Cross((Pt P, Pt Q) s, (Pt P, Pt Q) t)
    {
        var (h, w) = Math.Abs(s.P.Y - s.Q.Y) < 0.01 ? (s, t) : (t, s);
        if (Math.Abs(h.P.Y - h.Q.Y) > 0.01 || Math.Abs(w.P.X - w.Q.X) > 0.01) return false;
        return w.P.X > Math.Min(h.P.X, h.Q.X) && w.P.X < Math.Max(h.P.X, h.Q.X) && h.P.Y > Math.Min(w.P.Y, w.Q.Y) && h.P.Y < Math.Max(w.P.Y, w.Q.Y);
    }

    private static (Pt P, Pt Q) Longest(IReadOnlyList<Pt> pts) =>
        Segments(pts).MaxBy(s => Math.Abs(s.P.X - s.Q.X) + Math.Abs(s.P.Y - s.Q.Y));
}
