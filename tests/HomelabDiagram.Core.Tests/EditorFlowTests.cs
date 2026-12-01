using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>Core behaviour behind the editor's quick actions: click-to-add placement, cable onto a card, one network everywhere.</summary>
public class EditorFlowTests
{
    private static Project NewDiagram() => new()
    {
        Nodes = [new TitleNode { Id = "title", X = 40, Y = 40 }, new VlanTableNode { Id = "networks", X = 40, Y = 168 }],
    };

    /// <summary>What a palette click does: find the spot, then add the node there.</summary>
    private static (Project P, string Id) ClickAdd(Project p, Node n, Pt center)
    {
        var at = AutoPlace.SpotFor(p, n, center);
        var r = new AddNode { Node = n with { X = at.X, Y = at.Y } }.Apply(p);
        Assert.True(r.Ok, r.Error);
        return (r.Project!, r.Created[0]);
    }

    private static Rect Bounds(Project p, string id) =>
        NodeRenderer.Render(new RenderContext(p, new RenderOptions { Editor = true }), p.Find(id)!).Bounds;

    private static void AssertNoOverlaps(Project p)
    {
        var rects = p.TopLevel.Select(n => (n.Id, R: Bounds(p, n.Id))).ToList();
        foreach (var a in rects)
            foreach (var b in rects.Where(b => string.CompareOrdinal(a.Id, b.Id) < 0))
                Assert.False(a.R.Intersects(b.R), $"{a.Id} overlaps {b.Id}");
    }

    [Fact]
    public void Click_adding_the_edge_chain_stacks_it_top_down_without_overlaps()
    {
        var p = NewDiagram();
        var center = new Pt(600, 400);
        var ids = new List<string>();
        foreach (var n in new Node[]
                 {
                     new InternetNode { Id = "", Ports = [new Port { Id = "wan" }] },
                     new DeviceNode { Id = "", Role = "isp", Name = "ISP router", ShowPortRow = true, Ports = [new Port { Id = "wan" }, new Port { Id = "lan1" }] },
                     new DeviceNode { Id = "", Role = "firewall", Name = "Firewall", ShowPortRow = true, Ports = [new Port { Id = "wan" }, new Port { Id = "lan" }] },
                     new DeviceNode { Id = "", Role = "switch", Name = "Switch", ShowPortRow = true, Ports = [new Port { Id = "p1" }, new Port { Id = "p2" }] },
                     new DeviceNode { Id = "", Role = "server", Name = "Server", Ports = [new Port { Id = "nic" }] },
                 })
        {
            (p, var id) = ClickAdd(p, n, center);
            ids.Add(id);
        }
        AssertNoOverlaps(p);
        var ys = ids.Select(id => p.Find(id)!.Y!.Value).ToList();
        Assert.Equal(ys.Order(), ys);   // internet above ISP above firewall above switch above server
        Assert.Equal(ys.Count, ys.Distinct().Count());
    }

    [Fact]
    public void Click_adding_the_same_kind_twice_puts_them_side_by_side()
    {
        var p = NewDiagram();
        (p, var a) = ClickAdd(p, new DeviceNode { Id = "", Role = "workstation", Name = "PC" }, new Pt(600, 400));
        (p, var b) = ClickAdd(p, new DeviceNode { Id = "", Role = "workstation", Name = "PC" }, new Pt(600, 400));
        AssertNoOverlaps(p);
        Assert.Equal(p.Find(a)!.Y, p.Find(b)!.Y);
        Assert.True(p.Find(b)!.X > p.Find(a)!.X);
    }

    [Fact]
    public void Click_adding_a_device_after_the_server_puts_it_beside_the_server()
    {
        var p = NewDiagram();
        (p, _) = ClickAdd(p, new DeviceNode { Id = "", Role = "switch", Name = "Switch", ShowPortRow = true, Ports = [new Port { Id = "p1" }] }, new Pt(600, 400));
        (p, var srv) = ClickAdd(p, new DeviceNode { Id = "", Role = "server", Name = "Server" }, new Pt(600, 400));
        (p, var pc) = ClickAdd(p, new DeviceNode { Id = "", Role = "workstation", Name = "PC" }, new Pt(600, 400));
        AssertNoOverlaps(p);
        Assert.Equal(p.Find(srv)!.Y, p.Find(pc)!.Y);
    }

    [Fact]
    public void Click_add_finds_a_free_spot_when_the_middle_is_taken()
    {
        var p = NewDiagram();
        for (var i = 0; i < 4; i++) (p, _) = ClickAdd(p, new NoteNode { Id = "" }, new Pt(300, 200));
        AssertNoOverlaps(p);
    }

    [Fact]
    public void Cable_onto_a_card_uses_its_first_free_port()
    {
        var p = TestData.Small().Run(
            new AddPort { Node = "sw", Port = new Port { Id = "p3", Label = "3" } },
            new AddPort { Node = "srv", Port = new Port { Id = "eth1" } });
        var q = p.Run(Connections.ConnectToNode(p, new PortRef("sw", "p3"), "srv"));
        Assert.Equal(p.Find<DeviceNode>("srv")!.Ports.Count, q.Find<DeviceNode>("srv")!.Ports.Count);
        Assert.NotNull(q.CableAt("srv", "eth1"));
        Assert.Equal(q.CableAt("sw", "p3"), q.CableAt("srv", "eth1"));
    }

    [Fact]
    public void Cable_onto_a_full_card_adds_a_port_in_one_undo_step()
    {
        var p = TestData.Small().Run(new AddPort { Node = "sw", Port = new Port { Id = "p3", Label = "3", Type = PortType.Sfp } });
        var h = new History(p);
        var r = h.Dispatch(Connections.ConnectToNode(p, new PortRef("sw", "p3"), "srv"));
        Assert.True(r.Ok, r.Error);
        var srv = h.Current.Find<DeviceNode>("srv")!;
        Assert.Equal(2, srv.Ports.Count);
        var added = srv.Ports[^1];
        Assert.Equal(PortType.Sfp, added.Type);   // an SFP source makes a 10G cable and an SFP port
        var cable = h.Current.CableAt("srv", added.Id)!;
        Assert.Equal("10G", cable.Speed);
        Assert.Equal(new PortRef("sw", "p3"), cable.Other("srv", added.Id));
        h.Undo();
        Assert.Same(p, h.Current);
    }

    [Fact]
    public void Cable_onto_the_internet_cloud_uses_its_port()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new InternetNode { Id = "net", X = 0, Y = -300, Ports = [new Port { Id = "wan" }] } },
            new AddPort { Node = "sw", Port = new Port { Id = "p3" } });
        var q = p.Run(Connections.ConnectToNode(p, new PortRef("sw", "p3"), "net"));
        Assert.NotNull(q.CableAt("net", "wan"));
    }

    [Fact]
    public void Cable_onto_a_node_without_ports_fails_cleanly()
    {
        var p = TestData.Small().Run(new AddPort { Node = "sw", Port = new Port { Id = "p3" } });
        Assert.Contains("has no ports", p.Fails(Connections.ConnectToNode(p, new PortRef("sw", "p3"), "dmz")));
    }

    [Fact]
    public void One_network_everywhere_skips_the_internet_side_and_trunk_cards()
    {
        var p = new Project { Vlans = [new Vlan { Id = "lan", Name = "LAN" }] }.Run(
            new AddNode { Node = new InternetNode { Id = "net", Ports = [new Port { Id = "wan" }] } },
            new AddNode { Node = new DeviceNode { Id = "isp", Role = "isp", Ports = [new Port { Id = "wan" }, new Port { Id = "lan1" }, new Port { Id = "lan2" }] } },
            new AddNode { Node = new DeviceNode { Id = "tv", Role = "other", Ports = [new Port { Id = "eth0" }] } },
            new AddNode { Node = new DeviceNode { Id = "fw", Role = "firewall", Trunk = true, Ports = [new Port { Id = "eth0", Label = "WAN" }, new Port { Id = "lan" }] } },
            new AddNode { Node = new DeviceNode { Id = "sw", Role = "switch", Trunk = true, Ports = [new Port { Id = "p1" }, new Port { Id = "p2" }, new Port { Id = "p3", Tagged = ["lan"] }] } },
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Ports = [new Port { Id = "eth0" }] } },
            new AddNode { Node = new DeviceNode { Id = "pc", Role = "workstation", Ports = [new Port { Id = "eth0" }] } },
            new Connect { Cable = new Cable { Id = "c1", A = new("net", "wan"), B = new("isp", "wan") } },
            new Connect { Cable = new Cable { Id = "c2", A = new("isp", "lan1"), B = new("fw", "eth0") } },
            new Connect { Cable = new Cable { Id = "c3", A = new("fw", "lan"), B = new("sw", "p1") } },
            new Connect { Cable = new Cable { Id = "c4", A = new("pc", "eth0"), B = new("sw", "p2") } },
            new Connect { Cable = new Cable { Id = "c5", A = new("tv", "eth0"), B = new("isp", "lan2") } });
        var q = p.Run(NetworkUse.UseEverywhere(p, "lan"));
        Port P(string node, string port) => q.Find<DeviceNode>(node)!.Ports.Find(x => x.Id == port)!;
        Assert.Equal("lan", P("fw", "lan").Untagged);
        Assert.Equal("lan", P("sw", "p1").Untagged);
        Assert.Equal("lan", P("sw", "p2").Untagged);
        Assert.Equal("lan", P("nas", "eth0").Untagged);
        Assert.Null(P("sw", "p3").Untagged);        // already a trunk port
        Assert.Null(P("fw", "eth0").Untagged);      // labelled WAN
        Assert.Null(P("isp", "lan1").Untagged);     // the ISP box is left alone
        Assert.Null(P("isp", "wan").Untagged);
        Assert.Null(P("tv", "eth0").Untagged);      // cabled to the ISP box: internet side
        Assert.Equal("lan", P("pc", "eth0").Untagged);
        Assert.Equal("lan", q.Find<DeviceNode>("nas")!.Vlan);
        Assert.Null(q.Find<DeviceNode>("sw")!.Vlan); // on a trunk: neutral border
        Assert.Null(q.Find<DeviceNode>("isp")!.Vlan);
        Assert.Empty(NetworkUse.UnsetPorts(q));
        Assert.Empty(NetworkUse.UnsetCards(q));
    }

    [Fact]
    public void A_card_without_a_model_shows_no_model_line()
    {
        var p = new Project().Run(new AddNode { Node = new DeviceNode { Id = "srv", Role = "server", Name = "Server", X = 0, Y = 0 } });
        var markup = NodeRenderer.Render(new RenderContext(p), p.Find("srv")!).Element.ToMarkup();
        Assert.DoesNotContain("custom build", markup);
        var withModel = p.Run(new Commands.SetNodeProps { Id = "srv", Props = new System.Text.Json.Nodes.JsonObject { ["model"] = "MS-01" } });
        Assert.Contains("MS-01", NodeRenderer.Render(new RenderContext(withModel), withModel.Find("srv")!).Element.ToMarkup());
    }

    [Fact]
    public void A_clicked_zone_goes_into_the_only_server_or_nas()
    {
        var p = new Project().Run(new AddNode { Node = new DeviceNode { Id = "sw", Role = "switch", Name = "Switch", X = 0, Y = 0 } });
        Assert.Empty(AutoPlace.ContainersFor(p, "zone"));                 // only a switch: the editor asks (any device takes a dropped zone)
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "NAS", X = 0, Y = 200 } });
        Assert.Equal(["nas"], AutoPlace.ContainersFor(p, "item"));        // a NAS holds containers, apps and pools
        var only = Assert.Single(AutoPlace.ContainersFor(p, "zone"));
        Assert.Equal("nas", only);
        var r = new AddNode { Node = new ZoneNode { Id = "", Name = "Docker", Parent = only } }.Apply(p);
        Assert.True(r.Ok, r.Error);
        Assert.Equal("nas", r.Project!.Find(r.Created[0])!.Parent);

        p = p.Run(new AddNode { Node = new DeviceNode { Id = "hydra", Role = "server", Name = "hydra", X = 400, Y = 200 } });
        Assert.Equal(["nas", "hydra"], AutoPlace.ContainersFor(p, "item"));    // two hosts: ask which one
        Assert.Equal(["nas", "hydra"], AutoPlace.ContainersFor(p, "zone"));
        Assert.Equal(["docker"], AutoPlace.ContainersFor(r.Project!, "group"));
        Assert.Empty(AutoPlace.ContainersFor(p, "group"));
        Assert.Empty(AutoPlace.ContainersFor(p, "device"));
    }
}
