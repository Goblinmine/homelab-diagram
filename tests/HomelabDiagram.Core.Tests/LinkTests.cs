using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>File format 3: cables became links. Old files open unchanged and look the same.</summary>
public class FormatThreeTests
{
    private static string V2 => File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v2.homelab.json"));

    [Fact]
    public void The_example_saved_in_format_2_opens_with_every_cable_as_a_link()
    {
        var raw = JsonNode.Parse(V2)!.AsObject();
        Assert.Equal(2, (int)raw["schemaVersion"]!);
        var p = ProjectJson.Deserialize(V2);
        Assert.Equal(3, p.SchemaVersion);
        Assert.Equal(raw["cables"]!.AsArray().Count, p.Links.Count);
        Assert.Equal(LinkKind.Tunnel, p.FindLink("internet-ont")!.Kind);   // was "logical"
        Assert.Equal(LinkKind.Console, p.FindLink("kvm-console")!.Kind);
        Assert.Equal(LinkKind.Cable, p.FindLink("switch-nas")!.Kind);       // was "physical" or no style
        Assert.Equal("10G", p.FindLink("switch-nas")!.Speed);
        Assert.Empty(ProjectValidator.Check(p));

        var saved = ProjectJson.Serialize(p);
        Assert.Contains("\"schemaVersion\": 3", saved);
        Assert.Contains("\"links\": [", saved);
        Assert.Contains("\"kind\": \"tunnel\"", saved);
        Assert.DoesNotContain("\"cables\"", saved);
        Assert.DoesNotContain("\"style\"", saved);
    }

    /// <summary>The snapshot was exported from the format 2 example before the change. If a deliberate rendering change breaks
    /// this, regenerate it with HOMELAB_EXPORT_DIR (ExportTests) and say so in the commit.</summary>
    [Fact]
    public void The_example_saved_in_format_2_renders_as_before()
    {
        var before = File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v2.svg"));
        var p = AutoPlace.Apply(ProjectJson.Deserialize(V2));
        Assert.Equal(before, SvgExporter.Export(p, new ExportOptions { Redacted = false }));
    }

    [Fact]
    public void The_format_2_example_upgrades_to_the_format_3_example()
    {
        // the example as it was when format 3 came (examples/ has grown since)
        var text = File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v3.homelab.json"));
        Assert.Contains("\"schemaVersion\": 3", text);
        Assert.Equal(ProjectJson.Serialize(ProjectJson.Deserialize(V2)), ProjectJson.Serialize(ProjectJson.Deserialize(text)));
    }

    [Fact]
    public void Each_style_becomes_a_kind_and_unknown_styles_are_refused()
    {
        var p = ProjectJson.Deserialize("""
            {"schemaVersion": 2, "nodes": [
              {"kind": "device", "id": "a", "ports": [{"id": "1"}, {"id": "2"}, {"id": "3"}, {"id": "4"}]},
              {"kind": "device", "id": "b", "ports": [{"id": "1"}, {"id": "2"}, {"id": "3"}, {"id": "4"}]}],
             "cables": [
              {"id": "c1", "a": {"node": "a", "port": "1"}, "b": {"node": "b", "port": "1"}},
              {"id": "c2", "a": {"node": "a", "port": "2"}, "b": {"node": "b", "port": "2"}, "style": "physical", "speed": "10G"},
              {"id": "c3", "a": {"node": "a", "port": "3"}, "b": {"node": "b", "port": "3"}, "style": "logical", "label": "WireGuard"},
              {"id": "c4", "a": {"node": "a", "port": "4"}, "b": {"node": "b", "port": "4"}, "style": "console"}]}
            """);
        Assert.Equal([LinkKind.Cable, LinkKind.Cable, LinkKind.Tunnel, LinkKind.Console], p.Links.Select(l => l.Kind));
        Assert.Equal(["1G", "10G"], p.Links.Take(2).Select(l => l.Speed));   // no speed on a cable is still 1G
        Assert.Equal("WireGuard", p.FindLink("c3")!.Label);
        var e = Assert.ThrowsAny<Exception>(() => ProjectJson.Deserialize("""{"schemaVersion": 2, "cables": [{"id": "x", "style": "laser"}]}"""));
        Assert.Contains("laser", e.Message);
    }

    [Fact]
    public void A_clip_from_an_older_tab_pastes_its_cables_as_links()
    {
        var clip = ClipboardOps.FromJson("""
            {"kind": "homelab-diagram/clip", "nodes": [], "roots": [],
             "cables": [{"id": "c", "a": {"node": "a", "port": "1"}, "b": {"node": "b", "port": "1"}, "style": "logical"}]}
            """);
        Assert.Equal(LinkKind.Tunnel, Assert.Single(clip!.Links).Kind);
    }
}

public class LinkTests
{
    /// <summary>The small test lab plus a UPS (no ports) and a cloud host.</summary>
    private static Project Lab() => TestData.Small().Run(
        new AddNode { Node = new DeviceNode { Id = "ups", Role = "ups", Name = "UPS", Type = "UPS", X = 0, Y = 700 } },
        new AddNode { Node = new DeviceNode { Id = "vps", Role = "cloud", Name = "VPS", Type = "cloud", X = 900, Y = 0 } });

    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions { Editor = true });

    private static Connect Link(LinkKind kind, PortRef a, PortRef b, string id = "") =>
        new() { Link = new Link { Id = id, Kind = kind, A = a, B = b } };

    [Fact]
    public void A_cable_needs_a_free_port_at_both_ends()
    {
        var p = Lab().Run(new AddPort { Node = "sw", Port = new Port { Id = "p3" } });
        Assert.Contains("has no ports", p.Fails(Link(LinkKind.Cable, new("sw", "p3"), new("ct1"))));
        Assert.Contains("a port at both ends", p.Fails(Link(LinkKind.Cable, new("ups"), new("pc", "eth0"))) + p.Fails(Link(LinkKind.Cable, new("sw"), new("pc"))));
        Assert.Contains("is taken by the cable to", p.Fails(Link(LinkKind.Cable, new("sw", "p2"), new("srv", "eth0"))));
    }

    [Fact]
    public void Other_kinds_end_on_any_box_with_or_without_a_port()
    {
        var p = Lab().Run(
            Link(LinkKind.Power, new("ups"), new("srv"), "p-srv"),
            Link(LinkKind.Power, new("ups"), new("pc"), "p-pc"),
            Link(LinkKind.Flow, new("ct1"), new("ct2"), "f1"),
            Link(LinkKind.Flow, new("vps"), new("dmz"), "f2"),
            Link(LinkKind.Wireless, new("srv"), new("pc"), "w1"),
            Link(LinkKind.Tunnel, new("pc"), new("vps"), "t1"));
        Assert.Equal(6, p.Links.Count(l => l.Kind != LinkKind.Cable));
        Assert.Empty(ProjectValidator.Check(p));
        Assert.Contains("can't end on Web, only on", p.Fails(Link(LinkKind.Flow, new("ct1"), new("g1"))));
        Assert.Contains("has no port nope", p.Fails(Link(LinkKind.Power, new("ups"), new("pc", "nope"))));
        Assert.Contains("has no ports", p.Fails(Link(LinkKind.Flow, new("pc"), new("ct1", "x"))));
        Assert.Contains("is taken by the cable", p.Fails(Link(LinkKind.Power, new("ups"), new("pc", "eth0"))));   // the cable's port
        Assert.Contains("two different ends", p.Fails(Link(LinkKind.Flow, new("ct1"), new("ct1"))));
        Assert.Contains("no VLAN", p.Fails(new Connect { Link = new Link { Id = "", Kind = LinkKind.Wireless, A = new("srv"), B = new("vps"), Vlan = "nope" } }));
        // a node can have any number of links without ports
        Assert.Equal(2, p.Links.Count(l => l.A.Node == "ups"));
    }

    [Fact]
    public void A_link_without_ports_writes_no_speed_and_no_port()
    {
        var p = Lab().Run(Link(LinkKind.Power, new("ups"), new("srv"), "p1"));
        var json = ProjectJson.ToJsonObject(p.FindLink("p1")!).ToJsonString();
        Assert.DoesNotContain("speed", json);
        Assert.DoesNotContain("port", json);
        Assert.Contains("\"kind\":\"power\"", json);
        Assert.Equal("", p.FindLink("p1")!.Speed);
    }

    [Fact]
    public void Changing_the_kind_follows_the_rules_of_the_new_kind()
    {
        var p = Lab().Run(Link(LinkKind.Flow, new("ct1"), new("pc"), "f"));
        Assert.Contains("has no ports", p.Fails(new SetLink { Id = "f", Props = new JsonObject { ["kind"] = "cable" } }));
        p = p.Run(new SetLink { Id = "c1", Props = new JsonObject { ["kind"] = "tunnel", ["label"] = "WireGuard" } });
        Assert.Equal((LinkKind.Tunnel, "WireGuard"), (p.FindLink("c1")!.Kind, p.FindLink("c1")!.Label));
        Assert.Contains("moveLinkEnd", p.Fails(new SetLink { Id = "c1", Props = new JsonObject { ["a"] = new JsonObject { ["node"] = "pc" } } }));
    }

    [Fact]
    public void Moving_a_cable_end_to_a_used_port_fails_with_a_readable_error()
    {
        var p = Lab();
        var e = p.Fails(new MoveLinkEnd { Id = "c1", End = "a", To = new("sw", "p1") });
        Assert.StartsWith("port 1 on Switch is taken by the cable to ", e);   // names the cards, not their keys
        Assert.DoesNotContain("'", e);
        Assert.Contains("end must be a or b", p.Fails(new MoveLinkEnd { Id = "c1", End = "c", To = new("sw", "p3") }));
    }

    [Fact]
    public void Re_plugging_keeps_speed_label_kind_and_networks_and_resets_the_route()
    {
        var p = Lab().Run(
            new AddPort { Node = "sw", Port = new Port { Id = "p5", Label = "5" } },
            new SetLink { Id = "c1", Props = new JsonObject { ["speed"] = "2.5G", ["label"] = "desk" } },
            new SetLinkRoute { Id = "c1", Waypoints = [new Pt(10, 200)], SideA = PortSide.Bottom });
        p = p.Run(new MoveLinkEnd { Id = "c1", End = "a", To = new("sw", "p5") });
        var c = p.FindLink("c1")!;
        Assert.Equal((new PortRef("sw", "p5"), "2.5G", "desk", LinkKind.Cable), (c.A, c.Speed, c.Label, c.Kind));
        Assert.False(c.Manual);
        // the new port had no network: it takes the old port's, so the cable keeps its colour
        Assert.Equal("10", p.Find<DeviceNode>("sw")!.Ports.Single(x => x.Id == "p5").Untagged);
        Assert.Null(p.LinkAt("sw", "p2"));
    }

    [Fact]
    public void Re_plugging_a_cable_onto_a_card_takes_a_free_port_or_adds_one()
    {
        var p = Lab().Run(new AddPort { Node = "srv", Port = new Port { Id = "eth1" } });
        var q = p.Run(Connections.Replug(p, p.FindLink("c1")!, "b", "srv"));
        Assert.Equal(new PortRef("srv", "eth1"), q.FindLink("c1")!.B);
        q = q.Run(Connections.Replug(q, q.FindLink("c1")!, "b", "pc"));   // pc's eth0 is free again
        Assert.Equal(new PortRef("pc", "eth0"), q.FindLink("c1")!.B);
        var full = Connections.Replug(p, p.FindLink("c2")!, "b", "pc");   // pc's only port is taken by c1
        Assert.IsType<AddPort>(full.Commands[0]);
        var r = p.Run(full);
        Assert.Equal(2, r.Find<DeviceNode>("pc")!.Ports.Count);
        // a flow re-plugs onto the card itself (or a chip)
        var f = p.Run(Link(LinkKind.Flow, new("ct1"), new("pc"), "f"));
        f = f.Run(Connections.Replug(f, f.FindLink("f")!, "b", "ct2"));
        Assert.Equal(new PortRef("ct2"), f.FindLink("f")!.B);
    }

    [Fact]
    public void Reverse_swaps_the_ends_and_power_runs_from_the_ups()
    {
        var p = Lab().Run(Connections.NewLink(Lab(), LinkKind.Power, "srv", "ups"));   // drawn from the server to the UPS
        var l = Assert.Single(p.Links, x => x.Kind == LinkKind.Power);
        Assert.Equal(("ups", "srv"), (l.A.Node, l.B.Node));
        p = p.Run(new ReverseLink { Id = l.Id });
        Assert.Equal(("srv", "ups"), (p.FindLink(l.Id)!.A.Node, p.FindLink(l.Id)!.B.Node));
    }

    [Fact]
    public void The_default_kind_between_two_boxes_is_power_tunnel_wi_fi_or_a_cable()
    {
        var p = Lab().Run(
            new AddNode { Node = TemplateSet.BuiltIn.Find("ap")!.Create() with { Id = "ap", X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "isp", Role = "isp", Name = "ISP router", Type = "router", Os = "ISP-managed · DHCP + Wi-Fi", X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "laptop", Role = "workstation", Name = "laptop", Type = "laptop", X = 0, Y = 0 } },
            new AddPort { Node = "srv", Port = new Port { Id = "eth1" } });
        LinkKind Of(string a, string b) => Template.DefaultLink(p, p.Find(a)!, p.Find(b));
        Assert.Equal(LinkKind.Power, Of("ups", "srv"));
        Assert.Equal(LinkKind.Power, Of("srv", "ups"));
        Assert.Equal(LinkKind.Tunnel, Of("vps", "pc"));
        Assert.Equal(LinkKind.Tunnel, Of("pc", "vps"));
        Assert.Equal(LinkKind.Wireless, Of("ap", "pc"));
        // a router: Wi-Fi to a device without a free port (a laptop without ports), a cable to one with a free port
        Assert.Equal(LinkKind.Wireless, Of("isp", "laptop"));
        Assert.Equal(LinkKind.Wireless, Of("laptop", "isp"));
        Assert.Equal(LinkKind.Cable, Of("isp", "srv"));       // the server's eth1 is free
        Assert.Equal(LinkKind.Wireless, Of("isp", "pc"));     // the PC's one port is taken
        Assert.Equal(LinkKind.Cable, Of("pc", "srv"));        // was a flow: between two boxes people mean a cable
        Assert.Equal(LinkKind.Cable, Of("laptop", "pc"));     // the laptop gets a port with the cable
        // a zone or an item: a flow, whatever the other end is
        Assert.Equal(LinkKind.Flow, Of("ct1", "ct2"));
        Assert.Equal(LinkKind.Flow, Of("ct1", "vps"));
        Assert.Equal(LinkKind.Flow, Of("vps", "ct1"));
        Assert.Equal(LinkKind.Flow, Of("ups", "dmz"));
    }

    [Fact]
    public void A_cable_between_two_cards_takes_free_ports_or_adds_them_in_one_step()
    {
        var p = Lab().Run(new AddNode { Node = new DeviceNode { Id = "laptop", Role = "workstation", Name = "laptop", Type = "laptop", X = 0, Y = 0 } });
        var h = new History(p);
        // the UPS and the laptop have no ports: each gets eth0
        Assert.True(h.Dispatch(Connections.NewCable(h.Current, "ups", "laptop")).Ok);
        var cable = Assert.Single(h.Current.Links, l => l.A.Node == "ups");
        Assert.Equal((LinkKind.Cable, "eth0", "eth0", "1G"), (cable.Kind, cable.A.Port, cable.B.Port, cable.Speed));
        Assert.Equal(["eth0"], h.Current.Find<DeviceNode>("ups")!.Ports.Select(x => x.Id));
        h.Undo();
        Assert.Equal(p, h.Current);                                       // one undo step
        // a free port is used; a card whose ports are all taken gets the next one
        var q = p.Run(new AddPort { Node = "sw", Port = new Port { Id = "p3" } }, Connections.NewCable(p.Run(new AddPort { Node = "sw", Port = new Port { Id = "p3" } }), "sw", "laptop"));
        Assert.Single(q.Links, l => l.A.Matches("sw", "p3") && l.B.Matches("laptop", "eth0"));
        q = q.Run(Connections.NewCable(q, "laptop", "srv"));
        Assert.Equal(["eth0", "port2"], q.Find<DeviceNode>("laptop")!.Ports.Select(x => x.Id));
        // the internet gets its wan port
        q = q.Run(new AddNode { Node = new InternetNode { Id = "internet", X = 0, Y = 0 } });
        q = q.Run(Connections.NewCable(q, "internet", "ups"));
        Assert.Single(q.Links, l => l.A.Matches("internet", "wan"));
    }

    [Fact]
    public void Switching_a_link_to_a_cable_plugs_its_ends_into_ports()
    {
        var p = Lab().Run(
            new AddNode { Node = new DeviceNode { Id = "laptop", Role = "workstation", Name = "laptop", Type = "laptop", X = 0, Y = 0 } },
            Link(LinkKind.Wireless, new("srv"), new("laptop"), "w"),
            Link(LinkKind.Flow, new("ct1"), new("laptop"), "f"));
        var h = new History(p);
        Assert.True(h.Dispatch(Connections.ToCable(h.Current, h.Current.FindLink("w")!)).Ok);
        var w = h.Current.FindLink("w")!;
        Assert.Equal((LinkKind.Cable, "laptop", "eth0"), (w.Kind, w.B.Node, w.B.Port));
        Assert.NotNull(w.A.Port);                                          // a free port of the server
        h.Undo();
        Assert.Equal(p, h.Current);
        // an item has no ports: refused, with the item's name
        var e = p.Fails(Connections.ToCable(p, p.FindLink("f")!));
        Assert.Contains("has no ports", e);
        Assert.Contains(p.Find("ct1")!.DisplayName, e);
    }

    [Fact]
    public void A_new_wi_fi_link_takes_the_network_of_the_router_or_access_point()
    {
        var p = Lab().Run(
            new AddVlan { Vlan = new Vlan { Id = "iot", Name = "IoT", Color = "#f0883e" } },
            new AddNode { Node = new DeviceNode { Id = "ap", Role = "ap", Name = "AP", Type = "ap", Vlan = "iot", Ssids = [new Ssid { Name = "Home", Vlan = "10" }], X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "isp", Role = "isp", Name = "ISP router", Type = "router", Vlan = "10", X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "mesh", Role = "ap", Name = "mesh", Type = "ap", Vlan = "iot", Ssids = [new Ssid { Name = "Home", Vlan = "10" }, new Ssid { Name = "Things", Vlan = "iot" }], X = 0, Y = 0 } });
        Assert.Equal("10", Connections.NewLink(p, LinkKind.Wireless, "pc", "ap").Link.Vlan);      // its one SSID's network
        Assert.Equal("10", Connections.NewLink(p, LinkKind.Wireless, "isp", "pc").Link.Vlan);     // no SSIDs: the router's own
        Assert.Equal("iot", Connections.NewLink(p, LinkKind.Wireless, "mesh", "pc").Link.Vlan);   // SSIDs on two: the device's own
        Assert.Null(Connections.NewLink(p, LinkKind.Wireless, "pc", "srv").Link.Vlan);
        Assert.Null(Connections.NewLink(p, LinkKind.Flow, "isp", "pc").Link.Vlan);
    }

    [Fact]
    public void A_flow_to_a_nested_item_ends_on_the_chip_and_moves_with_the_card()
    {
        var p = Lab().Run(Link(LinkKind.Flow, new("vps"), new("ct2"), "f"));
        var layout = Layout(p);
        var chip = layout.Nodes["srv"].Abs(layout.Nodes["srv"].Regions.Single(r => r.Id == "ct2").Rect);
        var rl = Assert.Single(layout.Links, l => l.Link.Id == "f");
        Assert.True(rl.Over);
        Assert.True(OnEdge(chip, rl.B.Point), $"{rl.B.Point} not on {chip}");
        Assert.Equal("srv", rl.B.CardId);

        var moved = Layout(p.Run(new MoveNode { Id = "srv", X = 600, Y = 340 }));
        var rl2 = moved.Links.Single(l => l.Link.Id == "f");
        var chip2 = moved.Nodes["srv"].Abs(moved.Nodes["srv"].Regions.Single(r => r.Id == "ct2").Rect);
        Assert.Equal(chip.Offset(100, 40), chip2);
        Assert.True(OnEdge(chip2, rl2.B.Point));
        AssertOrthogonal(rl2.Points);
    }

    [Fact]
    public void Links_between_cards_are_straight_when_the_cards_line_up_and_spread_when_they_share_an_edge()
    {
        var p = Lab().Run(
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "NAS", X = 0, Y = 1100 } },
            // each on its own outlet (unlabelled, they would be one bundle with a shared trunk)
            new Connect { Link = new Link { Id = "p1", Kind = LinkKind.Power, A = new("ups"), B = new("nas"), Label = "outlet 1" } },
            new Connect { Link = new Link { Id = "p2", Kind = LinkKind.Power, A = new("ups"), B = new("srv"), Label = "outlet 2" } },
            new Connect { Link = new Link { Id = "p3", Kind = LinkKind.Power, A = new("ups"), B = new("pc"), Label = "outlet 3" } });
        var l = Layout(p);
        var p1 = l.Links.Single(x => x.Link.Id == "p1");
        Assert.Equal(2, p1.Points.Count);                                   // ups above nas: straight down
        Assert.Equal(p1.Points[0].X, p1.Points[1].X);
        foreach (var rl in l.Links.Where(x => x.Link.Kind == LinkKind.Power)) AssertOrthogonal(rl.Points);
        // p2 and p3 both leave the top of the UPS: not at the same spot
        var tops = l.Links.Where(x => x.Link.Id is "p2" or "p3").Select(x => x.A.Point).ToList();
        Assert.NotEqual(tops[0], tops[1]);
    }

    [Fact]
    public void A_hand_made_route_of_a_link_without_ports_is_kept()
    {
        var p = Lab().Run(Link(LinkKind.Flow, new("ct1"), new("vps"), "f"));
        var rl = Layout(p).Links.Single(x => x.Link.Id == "f");
        var edit = RouteEdit.From(rl);
        var seg = edit.SegmentAt(new Pt((rl.Points[0].X + rl.Points[1].X) / 2, (rl.Points[0].Y + rl.Points[1].Y) / 2));
        var moved = edit.MoveSegment(seg, edit.Segments()[seg].Vertical ? rl.Points[0].X + 40 : rl.Points[0].Y - 40);
        var cmd = moved.ToCommand(p.FindLink("f")!, Layout(p).Nodes);
        var q = p.Run(cmd);
        Assert.True(q.FindLink("f")!.Manual);
        var after = Layout(q).Links.Single(x => x.Link.Id == "f");
        Assert.Equal(moved.Points(), after.Points);
        Assert.Equal(rl.A.Side, after.A.Side);
        Assert.Equal(rl.B.Side, after.B.Side);
    }

    [Fact]
    public void A_hidden_layer_is_not_drawn_and_has_no_legend_row()
    {
        var p = Lab().Run(
            Link(LinkKind.Flow, new("vps"), new("ct1"), "f"),
            new AddNode { Node = new LegendNode { Id = "lg", X = 1400, Y = 0 } });
        Assert.Contains("flow", LegendInfo.Of(p).Used);
        Assert.Contains("link-flow", SvgExporter.Export(p));
        p = p.Run(new SetLayers { Hidden = [LinkKind.Flow] });
        Assert.Equal([LinkKind.Flow], p.HiddenLayers);
        Assert.DoesNotContain("flow", LegendInfo.Of(p).Used);
        var svg = SvgExporter.Export(p);
        Assert.DoesNotContain("link-flow", svg);
        Assert.DoesNotContain(LegendInfo.DefaultText("flow"), svg);
        Assert.Contains("\"hiddenLayers\": [\n    \"flow\"\n  ]", ProjectJson.Serialize(p));
        Assert.Null(p.Run(new SetLayers { Hidden = [] }).HiddenLayers);
    }

    [Fact]
    public void Links_into_cards_are_drawn_over_the_cards()
    {
        var p = Lab().Run(Link(LinkKind.Flow, new("vps"), new("ct1"), "f"), Link(LinkKind.Power, new("ups"), new("srv"), "pw"));
        var svg = SvgExporter.Export(p);
        var card = svg.IndexOf("Traefik", StringComparison.Ordinal);
        Assert.True(svg.IndexOf("data-cable=\"pw\"", StringComparison.Ordinal) < card);   // under the cards, like cables
        Assert.True(svg.IndexOf("data-cable=\"f\"", StringComparison.Ordinal) > card);    // over them
    }

    [Fact]
    public void Deleting_a_zone_removes_links_to_items_in_it()
    {
        var p = Lab().Run(Link(LinkKind.Flow, new("vps"), new("ct1"), "f"), Link(LinkKind.Flow, new("ct2"), new("pc"), "g"));
        p = p.Run(new RemoveNode { Id = "dmz" });
        Assert.Null(p.FindLink("f"));
        Assert.Null(p.FindLink("g"));
        Assert.NotNull(p.FindLink("c2"));   // the server's cable stays
    }

    [Fact]
    public void A_removed_port_takes_its_cable_but_other_links_stay_on_the_card()
    {
        var p = Lab().Run(
            new AddPort { Node = "pc", Port = new Port { Id = "psu" } },
            Link(LinkKind.Power, new("ups"), new("pc", "psu"), "pw"));
        p = p.Run(new RemovePort { Node = "pc", Port = "psu" }, new RemovePort { Node = "pc", Port = "eth0" });
        Assert.Null(p.FindLink("c1"));
        Assert.Equal(new PortRef("pc"), p.FindLink("pw")!.B);
    }

    [Fact]
    public void Deleting_a_network_clears_it_from_links()
    {
        var p = Lab().Run(new Connect { Link = new Link { Id = "w", Kind = LinkKind.Wireless, A = new("srv"), B = new("pc"), Vlan = "20" } });
        p = p.Run(new RemoveVlan { Id = "20" });
        Assert.Null(p.FindLink("w")!.Vlan);
    }

    [Fact]
    public void The_validator_checks_link_ends()
    {
        var p = Lab() with
        {
            Links =
            [
                new Link { Id = "x1", A = new("sw", "p1"), B = new("pc") },
                new Link { Id = "x2", Kind = LinkKind.Flow, A = new("ghost"), B = new("pc") },
                new Link { Id = "x3", Kind = LinkKind.Flow, A = new("g1"), B = new("pc") },
                new Link { Id = "x4", Kind = LinkKind.Power, A = new("ups"), B = new("sw", "p1") },
            ],
        };
        var problems = ProjectValidator.Check(p);
        // named as the canvas shows them, not by their keys
        Assert.Contains("The cable from Switch has no port on PC", problems);
        Assert.Contains("A link from PC goes to “ghost”, which isn't in the diagram", problems);
        Assert.Contains("A link from PC ends on Web, which can't take a link", problems);
        Assert.Contains("Port 1 on Switch has more than one link", problems);
    }

    private static bool OnEdge(Rect r, Pt p) =>
        (Math.Abs(p.X - r.X) < 0.6 || Math.Abs(p.X - r.Right) < 0.6) && p.Y >= r.Y - 0.6 && p.Y <= r.Bottom + 0.6
        || (Math.Abs(p.Y - r.Y) < 0.6 || Math.Abs(p.Y - r.Bottom) < 0.6) && p.X >= r.X - 0.6 && p.X <= r.Right + 0.6;

    private static void AssertOrthogonal(IReadOnlyList<Pt> pts)
    {
        for (var i = 0; i < pts.Count - 1; i++)
            Assert.True(Math.Abs(pts[i].X - pts[i + 1].X) < 0.01 || Math.Abs(pts[i].Y - pts[i + 1].Y) < 0.01, $"diagonal stretch {pts[i]} → {pts[i + 1]}");
    }
}
