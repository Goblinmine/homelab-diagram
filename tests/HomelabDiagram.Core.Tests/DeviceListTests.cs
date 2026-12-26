using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class DeviceListTests
{
    /// <summary>The example without its positions and its area: imported rows are placed as on open.</summary>
    private static Project Example()
    {
        var p = ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));
        return p with { Nodes = [.. p.Nodes.Where(n => n is not AreaNode).Select(n => n with { X = null, Y = null })] };
    }

    private static string Fixture(string name) => File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", name));

    [Theory]
    [InlineData("devices.csv")]
    [InlineData("devices.json")]
    public void Csv_and_json_read_the_same_rows(string file)
    {
        var rows = DeviceList.Parse(Fixture(file));
        Assert.Equal(9, rows.Count);
        var vault = rows[0];
        Assert.Equal(("vault", "10.20.30.6", "SERVERS", "nas"), (vault.Name, vault.Ip, vault.Network, vault.Kind));
        Assert.Equal([("Serial", "2130QWR123")], vault.Extra);
        Assert.Equal("Printer, office", rows[3].Name);   // a quoted comma
        Assert.Equal(("hydra", "lxc"), (rows[5].Parent, rows[5].Kind));
        Assert.Equal("wifi", rows[4].Medium);
    }

    [Theory]
    [InlineData("devices.csv")]
    [InlineData("devices.json")]
    public void Rows_update_matching_cards_and_add_the_rest_in_one_undo_step(string file)
    {
        var h = new History(Example());
        var before = h.Current;
        var r = DeviceList.Plan(before, DeviceList.Parse(Fixture(file)));
        Assert.Equal((1, 5, 2), (r.Updated, r.Added, r.Unchanged));
        Assert.True(h.Dispatch(r.Command!).Ok);
        var p = h.Current;

        // by name: the NAS gets the new address, its MAC and the other column as a field
        var nas = p.Find<DeviceNode>("nas")!;
        Assert.Equal("10.20.30.6", nas.Ip);
        Assert.Equal(["MAC", "Serial"], nas.Fields!.Select(f => f.Name));
        // by IP: "desktop-old" is atlas, which stays as it is; the CT is found by name and stays on hydra
        Assert.Equal("atlas", p.Find<DeviceNode>("desktop")!.Name);
        Assert.Null(p.Nodes.FirstOrDefault(n => n.DisplayName == "desktop-old"));
        Assert.Equal("grp-mon", p.Find("ct-202")!.Parent);

        // new: a device of a kind without a template, a phone on Wi-Fi, a CT on hydra, a Pi on Tailscale
        var printer = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "Printer, office");
        Assert.Equal(("printer", "20", "10.20.20.60"), (printer.Type, printer.Vlan, printer.Ip));
        Assert.NotNull(printer.X);   // placed below the diagram
        var phone = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "phone-anna");
        Assert.Equal("client", phone.Type);
        var wifi = Assert.Single(p.Links, l => l.Kind == LinkKind.Wireless && l.B.Node == phone.Id);
        Assert.Equal(("ap", "Hearthstone", "20"), (wifi.A.Node, wifi.Label, wifi.Vlan));
        // a CT for hydra goes into hydra's zone of CTs (SERVERS), last, and takes the zone's network
        var jellyfin = p.Nodes.OfType<ItemNode>().Single(i => i.Name == "jellyfin");
        Assert.Equal(("apps", "CT", null), (jellyfin.Parent, jellyfin.Type, jellyfin.Vlan));
        Assert.Equal("jellyfin", p.Children("apps").Last().DisplayName);
        var zt = Assert.Single(p.Vlans, v => v.Name == "ZeroTier");
        Assert.True(zt.Overlay);
        Assert.Equal([zt.Id], p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "pi-hole").Overlays!);
        Assert.Equal("Hearthstone-Things", p.Links.Single(l => l.Kind == LinkKind.Wireless && p.Find(l.B.Node)!.DisplayName == "cam-garage").Label);

        Assert.Contains(r.Warnings, w => w.Text.StartsWith("Added the network {0}") && w.Args[0] == "ZeroTier");
        var skipped = Assert.Single(r.Lines, l => l.Outcome == DeviceListOutcome.Skipped);
        Assert.Equal("no name, IP or MAC", Assert.Single(skipped.Details).Text);
        // new devices are never put into the panels' column (title, network table, legend)
        var cards = new LayoutCache().Nodes(p, new RenderOptions { Editor = true }).ToDictionary(kv => kv.Key, kv => kv.Value.Bounds);
        var panels = cards.Where(kv => p.Find(kv.Key) is TitleNode or VlanTableNode or LegendNode).Max(kv => kv.Value.Right);
        Assert.All(p.Nodes.OfType<DeviceNode>().Where(d => before.Find(d.Id) is null), d => Assert.True(d.X > panels, $"{d.Name} at x {d.X}"));
        Assert.Empty(Problems.Check(p));

        h.Undo();
        Assert.Same(before, h.Current);
    }

    [Fact]
    public void A_device_added_in_the_inventory_leaves_a_card_with_its_name_and_ip_alone_and_one_undo_takes_it_back()
    {
        // the add row makes a new card even when one has the same name and address (unlike a device list, it never updates)
        var h = new History(Example());
        var before = h.Current;
        var nas = before.Find<DeviceNode>("nas")!;
        var r = DeviceList.AddDevice(before, nas.Name, "nas", nas.Ip, null, "switch");
        Assert.Equal((1, 0), (r.Added, r.Updated));
        Assert.True(h.Dispatch(r.Command!).Ok);
        var p = h.Current;
        Assert.Equal(nas, p.Find<DeviceNode>("nas")! with { X = null, Y = null });   // the fixture has no positions: placing gives it one
        var added = Assert.Single(p.Nodes, n => before.Find(n.Id) is null);
        Assert.Single(p.Links, l => l.Kind == LinkKind.Cable && l.Touches(added.Id) && l.Touches("switch"));

        h.Undo();
        Assert.Same(before, h.Current);
    }

    [Fact]
    public void A_row_finds_its_card_by_mac_when_name_and_ip_differ()
    {
        var p = Example();
        p = p.Run(DeviceList.Plan(p, DeviceList.Parse("name,mac\nvault,00:11:32:aa:bb:cc\n")).Command!);
        var r = DeviceList.Plan(p, DeviceList.Parse("name;ip;MAC address\nsynology;10.20.30.9;00-11-32-AA-BB-CC\n"));
        Assert.Equal((1, 0), (r.Updated, r.Added));
        Assert.Equal("10.20.30.9", p.Run(r.Command!).Find<DeviceNode>("nas")!.Ip);
    }

    [Fact]
    public void A_moved_container_follows_its_new_parent_and_a_short_ip_stays_short()
    {
        var p = Example();
        var r = DeviceList.Plan(p, DeviceList.Parse("name,ip,parent\nPlex,10.20.30.210,nas\nEdge,10.20.30.201,\n"));
        var after = p.Run(r.Command!);
        Assert.Equal("nas", after.Find("ct-210")!.Parent);
        Assert.Equal(".201", after.Find<ItemNode>("ct-200")!.Ip);
    }

    /// <summary>A small flat: a router with Wi-Fi, a NAS with a Docker zone, a Pi on Tailscale, the panels in their column.</summary>
    private static Project Flat() => new Project
    {
        Vlans =
        [
            new Vlan { Id = "lan", Name = "LAN", Subnet = "192.168.178.0/24" },
            new Vlan { Id = "ts", Name = "Tailscale", Subnet = "100.64.0.0/10", Overlay = true },
        ],
    }.Run(
        new AddNode { Node = new TitleNode { Id = "title", X = 40, Y = 40 } },
        new AddNode { Node = new VlanTableNode { Id = "networks", X = 40, Y = 160 } },
        new AddNode { Node = new LegendNode { Id = "legend", X = 40, Y = 400 } },
        new AddNode { Node = new DeviceNode { Id = "fritz", Role = "isp", Name = "fritz", Type = "router", Ip = "192.168.178.1", Vlan = "lan", X = 600, Y = 40, Ssids = [new Ssid { Name = "Home", Vlan = "lan" }] } },
        new AddNode { Node = new DeviceNode { Id = "desktop", Role = "workstation", Name = "desktop", Type = "workstation", Vlan = "lan", X = 600, Y = 300 } },
        new AddNode { Node = new DeviceNode { Id = "pi", Role = "server", Name = "pi", Type = "single-board PC", Ip = "192.168.178.2", Vlan = "lan", Overlays = ["ts"], X = 600, Y = 600 } },
        new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "nas", Type = "NAS", Ip = "192.168.178.3", Vlan = "lan", Overlays = ["ts"], X = 1200, Y = 600 } },
        new AddNode { Node = new ZoneNode { Id = "nas-docker", Parent = "nas", Name = "Docker", Columns = 2 } },
        new AddNode { Node = new ItemNode { Id = "jellyfin", Parent = "nas-docker", Name = "jellyfin", Type = "DOCKER", Column = 1 } },
        new AddNode { Node = new ZoneNode { Id = "nas-storage", Parent = "nas", Name = "Storage", Columns = 1 } });

    private const string FlatRows = """
        name,ip,mac,parent,medium,network,kind
        pi,192.168.178.2,dc:a6:32:00:00:01,,ethernet,lan,
        ,192.168.178.3,00:11:32:aa:bb:cc,,,,
        tv,192.168.178.40,,,wifi,lan,other
        paperless,,,nas,,,DOCKER
        work-laptop,,,,vpn,ts,workstation
        ,,,,,,switch
        """;

    [Fact]
    public void Each_row_says_how_it_matched_what_changes_and_where_new_ones_go()
    {
        var p = Flat();
        var r = DeviceList.Plan(p, DeviceList.Parse(FlatRows));
        string Show(ImportWarning w) => string.Format(System.Globalization.CultureInfo.InvariantCulture, w.Text, [.. w.Args]);
        string Line(string name) => r.Lines.Single(l => l.Name == name) is var l
            ? $"{l.Outcome} {(l.Match is { } m ? Show(m) : "")} {l.NewKind}{(l.NewType is { } t ? $" ({t})" : "")}{(l.Place is { } pl ? " in " + pl : "")}: {string.Join("; ", l.Details.Select(Show))}"
            : "";
        Assert.Equal("Updated by name : MAC dc:a6:32:00:00:01 added", Line("pi"));
        Assert.Equal("Updated by IP 192.168.178.3 : MAC 00:11:32:aa:bb:cc added", Line("nas"));   // a row without a name takes the card's
        Assert.Equal("Added  Device (other): IP 192.168.178.40; in the network LAN; Wi-Fi from fritz (LAN)", Line("tv"));
        Assert.Equal("Added  Docker container in nas › Docker: ", Line("paperless"));
        Assert.Equal("Added  Workstation: member of Tailscale", Line("work-laptop"));
        Assert.Equal("Skipped  : no name, IP or MAC", Line("7"));
        Assert.Equal((2, 3, 1), (r.Updated, r.Added, r.Skipped));
    }

    [Fact]
    public void A_new_item_goes_into_the_zone_for_its_type()
    {
        var p = Flat();
        var after = p.Run(DeviceList.Plan(p, DeviceList.Parse("name,parent,kind\npaperless,nas,docker\ntank,nas,pool\nhome assistant,pi,docker\n")).Command!);
        var paperless = after.Nodes.OfType<ItemNode>().Single(i => i.Name == "paperless");
        Assert.Equal(("nas-docker", 1), (paperless.Parent, paperless.Column));   // with the Docker containers, last
        Assert.Equal("paperless", after.Children("nas-docker").Last().DisplayName);
        Assert.Equal("nas-storage", after.Nodes.Single(n => n.DisplayName == "tank").Parent);   // a zone named for pools
        Assert.Equal("pi", after.Nodes.Single(n => n.DisplayName == "home assistant").Parent);   // no zones: a wide card
    }

    [Fact]
    public void New_devices_go_beside_their_kind_never_into_the_panel_column()
    {
        var p = Flat();
        var after = p.Run(DeviceList.Plan(p, DeviceList.Parse(FlatRows)).Command!);
        var cards = new LayoutCache().Nodes(after, new RenderOptions { Editor = true }).ToDictionary(kv => kv.Key, kv => kv.Value.Bounds);
        var panels = cards.Where(kv => after.Find(kv.Key) is TitleNode or VlanTableNode or LegendNode).Max(kv => kv.Value.Right);
        foreach (var name in new[] { "tv", "work-laptop" })
        {
            var d = after.Nodes.OfType<DeviceNode>().Single(x => x.Name == name);
            Assert.True(cards[d.Id].X > panels, $"{name} at x {d.X} is in the panels' column");
        }
        // on Tailscale only: in the row of a member (the Pi and the NAS), not under the legend
        var laptop = cards[after.Nodes.Single(n => n.DisplayName == "work-laptop").Id];
        Assert.Equal(cards["nas"].Y, laptop.Y);
        // on Wi-Fi only: right of the router
        var tv = cards[after.Nodes.Single(n => n.DisplayName == "tv").Id];
        Assert.Equal(cards["fritz"].Y, tv.Y);
        Assert.True(tv.X > cards["fritz"].Right);
        Assert.All(cards.Where(a => a.Key != "nas-docker"), a => Assert.DoesNotContain(cards, b => b.Key != a.Key && a.Value.Intersects(b.Value)));
    }

    [Fact]
    public void A_row_that_could_mean_several_cards_is_skipped_with_the_reason()
    {
        var p = Flat().Run(new AddNode { Node = new ItemNode { Id = "c2", Parent = "nas-docker", Name = "jellyfin", Type = "DOCKER" } });
        var r = DeviceList.Plan(p, DeviceList.Parse("name,ip\njellyfin,\n"));
        var line = Assert.Single(r.Lines);
        Assert.Equal(DeviceListOutcome.Skipped, line.Outcome);
        Assert.StartsWith("{0} cards are called “{1}”", Assert.Single(line.Details).Text);
        Assert.Null(r.Command);
    }

    /// <summary>A new diagram with the panels and a Tailscale network.</summary>
    private static Project Blank() => new Project
    {
        Vlans = [new Vlan { Id = "ts", Name = "Tailscale", Subnet = "100.64.0.0/10", Overlay = true }],
    }.Run(new AddNode { Node = new TitleNode { Id = "title", X = 40, Y = 40 } });

    private static string Show(ImportWarning? w) =>
        w is null ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture, w.Text, [.. w.Args]);

    /// <summary>
    /// A collector's list: <c>id</c>, <c>parent</c> = the upstream device by its id, <c>medium</c> = how it is connected,
    /// <c>address</c>, <c>role</c>, <c>vendor</c>, <c>model</c>, <c>version</c>, <c>available_version</c>. Every child comes
    /// before its parent in the file.
    /// </summary>
    [Theory]
    [InlineData("collector.json")]
    [InlineData("collector.csv")]
    public void Parent_is_the_device_a_row_is_connected_to_by_its_medium(string file)
    {
        var rows = DeviceList.Parse(Fixture(file));
        Assert.Equal(("gw", "10.9.0.1", "Router", "Acme", "2.0", "2.0"), (rows[8].Id, rows[8].Ip, rows[8].Kind, rows[8].Vendor, rows[8].Firmware, rows[8].Update));
        var h = new History(Blank());
        var r = DeviceList.Plan(h.Current, rows);
        Assert.True(h.Dispatch(r.Command!).Ok);
        var p = h.Current;
        DeviceNode Device(string name) => p.Nodes.OfType<DeviceNode>().Single(d => d.Name == name);
        string Id(string name) => p.Nodes.Single(n => n.DisplayName == name).Id;
        Link Between(LinkKind kind, string a, string b) => Assert.Single(p.Links, l => l.Kind == kind && l.A.Node == Id(a) && l.B.Node == Id(b));

        // every row is a device except the VM that runs on the hub
        var ha = Assert.Single(p.Nodes.OfType<ItemNode>());
        Assert.Equal(("Home Assistant", "VM", Id("Home Hub")), (ha.Name, ha.Type, ha.Parent));
        Assert.Equal(9, p.Nodes.OfType<DeviceNode>().Count());

        // ethernet: a cable from the parent, never from the router's WAN port; ports are free ones or added (eth0)
        Assert.Equal(("lan", "ether1"), (Between(LinkKind.Cable, "Edge Gateway", "Core Switch").A.Port, Between(LinkKind.Cable, "Edge Gateway", "Core Switch").B.Port));
        Assert.Equal("ether2", Between(LinkKind.Cable, "Core Switch", "Home Hub").A.Port);
        Assert.Equal("ether3", Between(LinkKind.Cable, "Core Switch", "Attic AP").A.Port);
        Assert.Equal(3, p.Links.Count(l => l.Kind == LinkKind.Cable));
        // wifi: from the access point, without a name (a new access point has no SSID); another radio: a wireless link named after it, without a network colour
        Assert.Null(Between(LinkKind.Wireless, "Attic AP", "Desk Laptop").Label);
        var zigbee = Between(LinkKind.Wireless, "Home Hub", "Hall Sensor");
        Assert.Equal(("Zigbee", null), (zigbee.Label, zigbee.Vlan));
        // a VPN: a tunnel to the parent, unless the row's network is an overlay network (then it is a member)
        Assert.Equal("WireGuard", Between(LinkKind.Tunnel, "Edge Gateway", "Remote Box").Label);
        Assert.Equal(["ts"], Device("Pocket Phone").Overlays!);
        Assert.DoesNotContain(p.Links, l => l.Touches(Id("Pocket Phone")));
        Assert.DoesNotContain(p.Links, l => l.Touches(Id("Spare Laptop")));

        // the collector's fields: role as the kind, vendor + model, version as Firmware and a newer one as "Update available"
        Assert.Equal(("firewall", "Acme Edge 1"), (Device("Edge Gateway").Role, Device("Edge Gateway").Model));
        Assert.Equal([("Firmware", "2.0")], Device("Edge Gateway").Fields!.Select(f => (f.Name, f.Value)));
        Assert.Equal([("Firmware", "4.0"), ("Update available", "4.1")], Device("Attic AP").Fields!.Select(f => (f.Name, f.Value)));
        Assert.Equal(("ap", "Acme AP 7"), (Device("Attic AP").Role, Device("Attic AP").Model));
        Assert.Equal(("switch", "workstation", "cloud"), (Device("Core Switch").Role, Device("Desk Laptop").Role, Device("Remote Box").Role));
        Assert.Equal("sensor", Device("Hall Sensor").Type);

        // the summary: in the file's order, which rows got a link from their parent and which run inside it
        Assert.Equal(rows.Select(x => x.Name), r.Lines.Select(l => l.Name));
        Assert.All(r.Lines, l => Assert.Equal(DeviceListOutcome.Added, l.Outcome));
        string Via(string name) => Show(r.Lines.Single(l => l.Name == name).Via);
        Assert.Equal("cable from Core Switch, port 2", Via("Home Hub"));
        Assert.Equal("cable from Edge Gateway, port LAN", Via("Core Switch"));
        Assert.Equal("Wi-Fi from Attic AP", Via("Desk Laptop"));
        Assert.Equal("Zigbee from Home Hub", Via("Hall Sensor"));
        Assert.Equal("tunnel from Edge Gateway", Via("Remote Box"));
        Assert.Equal("", Via("Pocket Phone"));
        Assert.True(r.Lines.Single(l => l.Name == "Home Assistant").Inside);
        Assert.Equal((6, 1), (r.Connected, r.Inside));
        Assert.Empty(Problems.Check(p));

        // the same list again finds every card and changes nothing
        var again = DeviceList.Plan(p, DeviceList.Parse(Fixture(file)));
        Assert.Null(again.Command);
        Assert.All(again.Lines, l => Assert.Equal(DeviceListOutcome.Unchanged, l.Outcome));
        h.Undo();
        Assert.Empty(h.Current.Links);
    }

    [Fact]
    public void A_parent_can_be_a_card_of_the_diagram_and_rows_with_one_update_their_links()
    {
        var p = Flat();
        var r = DeviceList.Plan(p, DeviceList.Parse("""
            name,parent,medium,network,kind
            pi,fritz,ethernet,,
            desktop,fritz,wifi,lan,
            jellyfin,nas,ethernet,,
            camera,fritz,wifi,,camera
            paperless,nas,,,docker
            ghost,nowhere,ethernet,,
            loop-a,loop-b,ethernet,,
            loop-b,loop-a,ethernet,,
            """));
        var after = p.Run(r.Command!);
        string Line(string name) => r.Lines.Single(l => l.Name == name) is var l ? $"{l.Outcome} {Show(l.Via)}: {string.Join("; ", l.Details.Select(Show))}" : "";

        // an existing device gets a cable from the router (which had no ports: eth0 at each end) and keeps its place
        Assert.Equal("Updated cable from fritz, port eth0: ", Line("pi"));
        Assert.Null(after.Find("pi")!.Parent);
        Assert.Equal("Updated Wi-Fi from fritz (LAN): ", Line("desktop"));
        Assert.Equal("Home", after.Links.Single(l => l.Kind == LinkKind.Wireless && l.B.Node == "desktop").Label);
        // an item has no ports
        Assert.Equal("Unchanged : a cable needs a port at both ends, and jellyfin has none: draw the link in the diagram", Line("jellyfin"));
        Assert.Equal("nas-docker", after.Find("jellyfin")!.Parent);
        // no medium: it runs there
        Assert.Equal("nas-docker", after.Nodes.Single(n => n.DisplayName == "paperless").Parent);
        Assert.True(r.Lines.Single(l => l.Name == "paperless").Inside);
        Assert.Equal("Added : there is no device called “nowhere” to link it to", Line("ghost"));
        // a loop of parents: the first row planned can't find its parent yet, the other links to it
        Assert.Equal("Added : there is no device called “loop-a” to link it to", Line("loop-b"));
        Assert.Equal("Added cable from loop-b, port eth0: ", Line("loop-a"));

        // a second run adds nothing twice
        var again = DeviceList.Plan(after, DeviceList.Parse("name,parent,medium\npi,fritz,ethernet\ndesktop,fritz,wifi\n"));
        Assert.Null(again.Command);
    }

    [Fact]
    public void A_powerline_medium_makes_a_powerline_link_from_the_parent()
    {
        var p = Flat();
        var r = DeviceList.Plan(p, DeviceList.Parse("""
            name,parent,medium
            office-plc,fritz,ethernet
            office-pc,office-plc,powerline
            paperless,office-pc,dlan
            """));
        var after = p.Run(r.Command!);
        var id = after.Nodes.Single(n => n.DisplayName == "office-pc").Id;
        var adapter = after.Nodes.Single(n => n.DisplayName == "office-plc").Id;
        var plc = after.Links.Single(l => l.Touches(id) && l.Touches(adapter));
        Assert.Equal((LinkKind.Powerline, adapter), (plc.Kind, plc.A.Node));
        Assert.DoesNotContain(after.Links, l => l.Touches(id) && l.Kind == LinkKind.Wireless);
        Assert.Contains(after.Links, l => l.Kind == LinkKind.Powerline && l.Touches(after.Nodes.Single(n => n.DisplayName == "paperless").Id));
        // a second run adds nothing twice
        Assert.Null(DeviceList.Plan(after, DeviceList.Parse("name,parent,medium\noffice-pc,office-plc,powerline\n")).Command);
    }

    [Fact]
    public void Files_that_are_not_device_lists_are_refused_with_a_reason()
    {
        Assert.Contains("name the columns", Assert.ThrowsAny<FormatException>(() => DeviceList.Parse("a,b\n1,2\n")).Message);
        Assert.Contains("not a list of devices", Assert.ThrowsAny<FormatException>(() => DeviceList.Parse("""{"title": "x"}""")).Message);
        Assert.Contains("quote is not closed", Assert.ThrowsAny<FormatException>(() => DeviceList.Parse("name,ip\n\"nas,1.2.3.4\n")).Message);
        Assert.False(DeviceList.Looks("hello"));
        Assert.True(DeviceList.Looks(Fixture("devices.csv")));
    }
}
