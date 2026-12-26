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

    [Fact]
    public void Bonding_or_deleting_selected_cables_leaves_the_others_alone()
    {
        static Connect Cable(string id, string fw, string sw) => new() { Link = new Link { Id = id, A = new("fw", fw), B = new("sw", sw), Speed = "2.5G" } };
        var p = Bonded().Run(new AddPort { Node = "fw", Port = new Port { Id = "x1" } }, new AddPort { Node = "sw", Port = new Port { Id = "x1" } },
            Cable("c8", "lan3", "p3"), Cable("c9", "x1", "x1"));
        // the bond that is there already is called LACP: the new one is another bond
        var q = p.Run(Connections.BondTogether(p, ["c8", "c9"]));
        Assert.Equal(["c8", "c9"], Bonds.For(q, "c8")!.Members.Select(m => m.Id));
        Assert.Equal(2, Bonds.For(q, "c1")!.Members.Count);
        // with a cable of that bond selected, it takes the other one in
        Assert.Equal(3, Bonds.For(p.Run(Connections.BondTogether(p, ["c8", "c1"])), "c1")!.Members.Count);
        // a bond goes with all its cables, the rest stays
        Assert.Equal(["c9"], p.Run(Connections.DeleteLinks(p, ["c1", "c8"])).Links.Select(l => l.Id));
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

    // ---------------------------------------------------------------- a bond's route by hand: one route for all its cables

    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions());

    private static List<RoutedLink> Cables(Project p) => [.. Layout(p).Links.Where(l => l.Link.Kind == LinkKind.Cable)];

    /// <summary>A hand edit of the bond's route as the canvas makes it: on its first cable (where the bond's route is kept).</summary>
    private static Project Route(Project p, Func<RouteEdit, RouteEdit> edit)
    {
        var lead = Bonds.Of(p)[0].Members[0];
        var rc = Layout(p).Links.Single(l => l.Link.Id == lead.Id);
        return p.Run(edit(RouteEdit.From(rc)).ToCommand(p, lead, Layout(p).Nodes));
    }

    /// <summary>
    /// <paramref name="other"/> runs beside <paramref name="lead"/>, parallel at the bond's spacing, along the lead's route between
    /// its port stubs (all but where it fans out to its own port), its longest stretch nearly all the way; and they don't cross.
    /// </summary>
    private static void AssertAlongside(RoutedLink lead, RoutedLink other, double maxGap = 16)
    {
        static double Len((Pt P, Pt Q) s) => Math.Abs(s.P.X - s.Q.X) + Math.Abs(s.P.Y - s.Q.Y);
        double Beside((Pt P, Pt Q) l) => Segments(other.Points)
            .Where(s => (Math.Abs(s.P.Y - s.Q.Y) < 0.5) == (Math.Abs(l.P.Y - l.Q.Y) < 0.5)
                        && (Math.Abs(l.P.Y - l.Q.Y) < 0.5 ? Math.Abs(s.P.Y - l.P.Y) : Math.Abs(s.P.X - l.P.X)) is var g && g >= 8 && g <= maxGap)
            .Select(s => Shared(l, s)).DefaultIfEmpty(0).Max();
        var inner = Segments(lead.Points).Skip(1).SkipLast(1).ToList();
        // the longest stretch of the route (the bundle), all but where the cables fan out near a port
        var longest = Segments(lead.Points).MaxBy(Len);
        Assert.True(Beside(longest) >= Len(longest) - 2 * maxGap - 24, $"longest: lead {Show(lead)} / other {Show(other)}");
        Assert.True(inner.Sum(Beside) >= inner.Sum(Len) - 2 * 64, $"along: lead {Show(lead)} / other {Show(other)}");
        Assert.False(Segments(lead.Points).Any(s => Segments(other.Points).Any(t => Cross(s, t))), $"crossing: lead {Show(lead)} / other {Show(other)}");
    }

    private static string Show(RoutedLink r) => string.Join(" ", r.Points.Select(q => $"({q.X:0.#},{q.Y:0.#})"));

    private static double Shared((Pt P, Pt Q) a, (Pt P, Pt Q) b) => Math.Abs(a.P.Y - a.Q.Y) < 0.5
        ? Math.Min(Math.Max(a.P.X, a.Q.X), Math.Max(b.P.X, b.Q.X)) - Math.Max(Math.Min(a.P.X, a.Q.X), Math.Min(b.P.X, b.Q.X))
        : Math.Min(Math.Max(a.P.Y, a.Q.Y), Math.Max(b.P.Y, b.Q.Y)) - Math.Max(Math.Min(a.P.Y, a.Q.Y), Math.Min(b.P.Y, b.Q.Y));

    [Fact]
    public void Dragging_a_corner_of_a_bond_moves_all_its_cables_and_keeps_them_parallel()
    {
        var p = Bonded();
        var lead = Assert.Single(Cables(p), r => r.Bond is not null);
        // the corner where the long upright stretch turns: further right and up
        var (k, pt) = RouteEdit.From(lead).Corners().First(c => Segments(lead.Points).Any(s => s.Q == c.Point && Math.Abs(s.P.Y - s.Q.Y) > 100));
        var to = new Pt(pt.X + 80, pt.Y - 60);
        p = Route(p, e => e.MoveCorner(k, to));
        Assert.True(p.FindLink("c1")!.Manual);
        var routes = Cables(p);
        var moved = Assert.Single(routes, r => r.Bond is not null);
        Assert.Contains(to, moved.Points);
        AssertAlongside(moved, Assert.Single(routes, r => r.Bond is null));
    }

    [Fact]
    public void Dragging_a_stretch_of_the_other_cable_moves_the_bond_by_as_much()
    {
        var p = Bonded();
        var routes = Cables(p);
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var other = Assert.Single(routes, r => r.Bond is null);
        // the canvas grabs the other cable's long upright stretch: the bond's stretch beside it moves by the pointer's way
        var (u, v) = Longest(other.Points);
        var grab = new Pt(u.X, (u.Y + v.Y) / 2);
        var i = RouteEdit.From(lead).SegmentAt(grab, vertical: true);
        var seg = RouteEdit.From(lead).Segments()[i];
        p = Route(p, e => e.MoveSegment(i, seg.P.X + 120));
        routes = Cables(p);
        var (lead2, other2) = (Assert.Single(routes, r => r.Bond is not null), Assert.Single(routes, r => r.Bond is null));
        Assert.Equal(seg.P.X + 120, Longest(lead2.Points).P.X, 1);
        Assert.Equal(Math.Abs(u.X - seg.P.X), Math.Abs(Longest(other2.Points).P.X - Longest(lead2.Points).P.X), 1);
        AssertAlongside(lead2, other2);
    }

    [Fact]
    public void The_ring_and_the_label_stay_on_the_bundle_after_a_hand_route()
    {
        var p = Route(Bonded(), e => e.MoveSegment(e.Segments().FindIndex(s => s.Vertical && s.Length > 100), 260));
        var routes = Cables(p);
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var other = Assert.Single(routes, r => r.Bond is null);
        var ring = lead.Bond!;
        // across both cables, on a stretch they share
        var (a, b) = Longest(lead.Points);
        var (c, d) = Segments(other.Points).Where(s => (Math.Abs(s.P.Y - s.Q.Y) < 0.5) == ring.Horizontal).MaxBy(s => Shared((a, b), s));
        if (ring.Horizontal)
        {
            Assert.InRange(ring.Center.Y, Math.Min(a.Y, c.Y), Math.Max(a.Y, c.Y));
            Assert.InRange(ring.Center.X, Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)), Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)));
        }
        else
        {
            Assert.InRange(ring.Center.X, Math.Min(a.X, c.X), Math.Max(a.X, c.X));
            Assert.InRange(ring.Center.Y, Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)), Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
        }
        Assert.True(ring.Across >= Math.Abs(ring.Horizontal ? a.Y - c.Y : a.X - c.X) / 2);
        // one ring and one label for the bond, the other cable has none
        var svg = SvgExporter.Export(p, new ExportOptions());
        Assert.Single(Regex.Matches(svg, "class=\"bond\""));
        Assert.Single(Regex.Matches(svg, "LACP · 2 × 2.5G"));
    }

    [Fact]
    public void A_bonds_hand_route_and_removing_its_corner_are_one_undo_step_each()
    {
        // the other cable has a route of its own (as in an older file): the edit drops it in the same step
        var p = Bonded();
        var other = Bonds.Of(p)[0].Members[1];
        p = p.Run(new SetLinkRoute { Id = other.Id, Waypoints = [new Pt(300, 150), new Pt(320, 300)] });
        var h = new History(p);
        var lead = Assert.Single(Cables(p), r => r.Bond is not null);
        var edit = RouteEdit.From(lead).AddBend(Midpoint(Longest(lead.Points)));
        Assert.True(h.Dispatch(edit.ToCommand(p, lead.Link, Layout(p).Nodes)).Ok);
        Assert.Empty(h.Current.FindLink(other.Id)!.Waypoints);
        Assert.NotEmpty(h.Current.FindLink("c1")!.Waypoints);
        h.Undo();
        Assert.Equal(p.FindLink(other.Id)!.Waypoints, h.Current.FindLink(other.Id)!.Waypoints);
        Assert.Equal(p.FindLink("c1")!.Waypoints, h.Current.FindLink("c1")!.Waypoints);

        // a corner of the bend goes for both cables, in one step
        h.Redo();
        var bent = Assert.Single(Cables(h.Current), r => r.Bond is not null);
        var corners = RouteEdit.From(bent).Corners();
        var k = corners.First(x => RouteEdit.From(bent).WithoutCorner(x.Index) is not null).Index;
        var before = h.Current;
        Assert.True(h.Dispatch(RouteEdit.From(bent).WithoutCorner(k)!.ToCommand(h.Current, bent.Link, Layout(h.Current).Nodes)).Ok);
        var routes = Cables(h.Current);
        Assert.True(Assert.Single(routes, r => r.Bond is not null).Points.Count < bent.Points.Count);
        AssertAlongside(Assert.Single(routes, r => r.Bond is not null), Assert.Single(routes, r => r.Bond is null));
        h.Undo();
        Assert.Equal(before.FindLink("c1")!.Waypoints, h.Current.FindLink("c1")!.Waypoints);
    }

    [Fact]
    public void An_old_file_with_its_own_route_for_each_cable_of_a_bond_opens_with_one_shared_route()
    {
        var p = Bonded();
        var other = Bonds.Of(p)[0].Members[1];
        // two routes that have nothing to do with each other, saved and opened again
        p = p.Run(
            new SetLinkRoute { Id = "c1", Waypoints = [new Pt(60, 200), new Pt(166.8, 380)] },
            new SetLinkRoute { Id = other.Id, Waypoints = [new Pt(700, 250), new Pt(120, 300)] });
        p = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        var routes = Cables(p);
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var follower = Assert.Single(routes, r => r.Bond is null);
        Assert.Contains(new Pt(60, 200), lead.Points);
        Assert.DoesNotContain(follower.Points, q => Math.Abs(q.X - 700) < 1);   // its own route is not drawn
        AssertAlongside(lead, follower);
    }

    [Fact]
    public void A_bond_of_three_keeps_the_order_of_its_ports()
    {
        var p = Bonded();
        p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));
        p = Route(p, e => e.MoveSegment(e.Segments().FindIndex(s => s.Vertical && s.Length > 100), 100));
        var routes = Cables(p);
        var lead = Assert.Single(routes, r => r.Bond is not null);
        var others = routes.Where(r => r.Bond is null).ToList();
        Assert.Equal(2, others.Count);
        foreach (var o in others) AssertAlongside(lead, o, 2 * 16);   // the third one two lanes out
        // no two of them cross
        var all = others.Prepend(lead).ToList();
        for (var i = 0; i < all.Count; i++)
            for (var j = i + 1; j < all.Count; j++)
                Assert.DoesNotContain(Segments(all[i].Points), s => Segments(all[j].Points).Any(t => Cross(s, t)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Each_cable_of_a_bond_branches_into_its_own_port_without_turning_back_wherever_the_bundle_ends(int count)
    {
        var p = Bonded();
        if (count == 3) p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));
        var b = Assert.Single(Cables(p), r => r.Bond is not null).Points[^1];
        // the bundle comes from the right or the left above the switch, turns down at x and jogs to the first cable's port
        // (as dragging its last corner does): x sweeps across and past all the ports on both sides
        foreach (var from in new[] { 600.0, -200.0 })
            for (var x = 40.0; x <= 420; x += 6)
            {
                var routed = p.Run(new SetLinkRoute { Id = "c1", Waypoints = [new Pt(from, 250), new Pt(x, 330), new Pt(b.X, b.Y - RouteEdit.Stub)] });
                var routes = Cables(routed);
                Assert.Equal(count, routes.Count);
                var where = $"from {from}, x {x}: " + string.Join(" / ", routes.Select(Show));
                foreach (var r in routes)
                {
                    var segs = Segments(r.Points).ToList();
                    // no hairpin: never back the way it came after one short stretch
                    for (var i = 0; i + 2 < segs.Count; i++)
                    {
                        var (u, w) = (segs[i], segs[i + 2]);
                        var opposite = (u.Q.X - u.P.X) * (w.Q.X - w.P.X) + (u.Q.Y - u.P.Y) * (w.Q.Y - w.P.Y) < 0;
                        var middle = Math.Abs(segs[i + 1].P.X - segs[i + 1].Q.X) + Math.Abs(segs[i + 1].P.Y - segs[i + 1].Q.Y);
                        Assert.False(opposite && middle < 30, $"U-turn in {Show(r)}; {where}");
                    }
                }
                // none runs along another, and none crosses another
                for (var i = 0; i < routes.Count; i++)
                    for (var j = i + 1; j < routes.Count; j++)
                        foreach (var s in Segments(routes[i].Points))
                            foreach (var t in Segments(routes[j].Points))
                            {
                                Assert.False(Cross(s, t), $"crossing; {where}");
                                var collinear = (Math.Abs(s.P.Y - s.Q.Y) < 0.01 && Math.Abs(t.P.Y - t.Q.Y) < 0.01 && Math.Abs(s.P.Y - t.P.Y) < 0.5)
                                    || (Math.Abs(s.P.X - s.Q.X) < 0.01 && Math.Abs(t.P.X - t.Q.X) < 0.01 && Math.Abs(s.P.X - t.P.X) < 0.5);
                                Assert.False(collinear && Shared(s, t) > 1, $"on top of each other; {where}");
                            }
            }
    }

    [Fact]
    public void On_a_card_without_its_port_row_the_cables_of_a_bond_enter_side_by_side()
    {
        var p = Bonded();
        p = p.Run(new SetNodeProps { Id = "sw", Props = new System.Text.Json.Nodes.JsonObject { ["showPortRow"] = false } });
        foreach (var routed in new[] { p, Route(p, e => e.MoveSegment(e.Segments().FindIndex(s => s.Vertical && s.Length > 100), 100)) })
        {
            var routes = Cables(routed);
            var lead = Assert.Single(routes, r => r.Bond is not null);
            var other = Assert.Single(routes, r => r.Bond is null);
            var (l, o) = (lead.Points[^1], other.Points[^1]);
            // beside each other on the switch's edge, one gap apart, both straight into it
            Assert.Equal(l.Y, o.Y, 1);
            Assert.InRange(Math.Abs(l.X - o.X), 8, 16);
            Assert.Equal(o.X, other.Points[^2].X, 1);
            Assert.Equal(o, other.B.Point);
            AssertAlongside(lead, other);
        }
    }

    [Fact]
    public void A_bond_is_edited_as_one_link_each_change_one_undo_step()
    {
        var p = Bonded();
        p = p.Run(Connections.BondWith(p, p.FindLink("c1")!));   // three cables
        p = p.Run(new SetLinkRoute { Id = "c1", Waypoints = [new Pt(60, 200), new Pt(166.8, 380)] },
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "nas", X = 600, Y = 400, Ports = [new Port { Id = "eth0" }] } });
        var bond = Assert.Single(Bonds.Of(p));
        var (second, third) = (bond.Members[1], bond.Members[2]);

        void OneStep(Command cmd, Action<Project> check)
        {
            var h = new History(p);
            Assert.True(h.Dispatch(cmd).Ok);
            check(h.Current);
            h.Undo();
            Assert.Equal(ProjectJson.Serialize(p), ProjectJson.Serialize(h.Current));
        }

        // speed for all
        OneStep(Connections.SetBondSpeed(p, second, "10G"), q => Assert.All(Bonds.For(q, "c1")!.Members, m => Assert.Equal("10G", m.Speed)));
        // another port of the same card: still in the bond
        OneStep(Connections.Replug(p, second, "b", "sw", "p4"), q => Assert.Equal(3, Bonds.For(q, second.Id)!.Members.Count));
        // another card: out of the bond, the others stay bonded
        OneStep(Connections.Replug(p, third, "b", "nas", "eth0"), q =>
        {
            Assert.Null(q.FindLink(third.Id)!.Bond);
            Assert.Equal(2, Bonds.For(q, "c1")!.Members.Count);
        });
        // the first cable leaves: the next one takes the bond's route over
        OneStep(Connections.Unbond(p, p.FindLink("c1")!), q =>
        {
            Assert.Null(q.FindLink("c1")!.Bond);
            Assert.Equal([new Pt(60, 200), new Pt(166.8, 380)], q.FindLink(second.Id)!.Waypoints);
        });
        OneStep(Connections.DeleteFromBond(p, p.FindLink("c1")!), q =>
        {
            Assert.Null(q.FindLink("c1"));
            Assert.Equal(2, Bonds.For(q, second.Id)!.Members.Count);
            Assert.NotEmpty(q.FindLink(second.Id)!.Waypoints);
        });
        OneStep(Connections.SplitBond(p, third), q => Assert.Empty(Bonds.Of(q)));
        OneStep(Connections.DeleteBond(p, third), q => Assert.Empty(q.Links));
    }

    private static Pt Midpoint((Pt P, Pt Q) s) => new((s.P.X + s.Q.X) / 2, (s.P.Y + s.Q.Y) / 2);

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
