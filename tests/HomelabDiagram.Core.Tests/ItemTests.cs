using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>File format 2: guests became items. Old files open unchanged and look the same.</summary>
public class FormatTwoTests
{
    private static string V1 => File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v1.homelab.json"));

    [Fact]
    public void The_example_saved_in_format_1_opens_with_every_node()
    {
        var raw = JsonNode.Parse(V1)!.AsObject();
        Assert.Equal(1, (int)raw["schemaVersion"]!);
        var p = ProjectJson.Deserialize(V1);
        Assert.Equal(Project.CurrentSchemaVersion, p.SchemaVersion);
        Assert.Equal(raw["nodes"]!.AsArray().Count, p.Nodes.Count);
        Assert.Equal(16, p.Nodes.OfType<ItemNode>().Count());
        Assert.Empty(ProjectValidator.Check(p));

        var saved = ProjectJson.Serialize(p);
        Assert.Contains($"\"schemaVersion\": {Project.CurrentSchemaVersion}", saved);
        Assert.Contains("\"kind\": \"item\"", saved);
        Assert.DoesNotContain("\"kind\": \"guest\"", saved);
        Assert.DoesNotContain("guestKind", saved);
        Assert.DoesNotContain("\"vmid\"", saved);
        Assert.DoesNotContain("\"apps\": [", saved);
        var ha = p.Find<ItemNode>("vm-100")!;
        Assert.Equal(("VM", "100"), (ha.Type, ha.Ref));
    }

    /// <summary>The snapshot was exported from the format 1 example before the rename (only the card's class name changed since).
    /// If a deliberate rendering change breaks this, regenerate it with HOMELAB_EXPORT_DIR (ExportTests) and say so in the commit.</summary>
    [Fact]
    public void The_example_saved_in_format_1_renders_as_before_the_rename()
    {
        var before = File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v1.svg"))
            .Replace("class=\"guest-card\"", "class=\"item-card\"");
        var p = AutoPlace.Apply(ProjectJson.Deserialize(V1));
        Assert.Equal(before, SvgExporter.Export(p, new ExportOptions { Redacted = false }));
    }

    [Fact]
    public void The_format_1_example_upgrades_to_the_format_3_example()
    {
        // the example as it was when format 3 came (examples/ has grown since)
        var text = File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "example.v3.homelab.json"));
        Assert.Contains($"\"schemaVersion\": {Project.CurrentSchemaVersion}", text);
        Assert.Equal(ProjectJson.Serialize(ProjectJson.Deserialize(V1)), ProjectJson.Serialize(ProjectJson.Deserialize(text)));
    }

    [Fact]
    public void A_guest_becomes_an_item_with_type_ref_and_rows()
    {
        var p = ProjectJson.Deserialize("""
            {"schemaVersion": 1, "nodes": [
              {"kind": "device", "id": "srv", "name": "srv"},
              {"kind": "guest", "id": "a", "parent": "srv", "name": "Apps", "guestKind": "VM", "vmid": 7, "apps": [{"name": "n8n", "host": "flows"}], "docker": true},
              {"kind": "guest", "id": "b", "parent": "srv", "vmid": 149},
              {"kind": "guest", "id": "c", "parent": "srv", "name": "Imported", "guestKind": ""}
            ]}
            """);
        var a = p.Find<ItemNode>("a")!;
        Assert.Equal(("Apps", "VM", "7", true), (a.Name, a.Type, a.Ref, a.Docker));
        Assert.Equal(("n8n", "flows"), (a.Rows.Single().Name, a.Rows.Single().Host));
        var b = p.Find<ItemNode>("b")!;
        Assert.Equal(("Guest", "CT", "149"), (b.Name, b.Type, b.Ref));   // the old defaults
        Assert.Equal("", p.Find<ItemNode>("c")!.Type);
        // an imported card without a type can be edited now
        p.Run(new SetNodeProps { Id = "c", Props = new JsonObject { ["name"] = "Apps" } });
    }

    [Fact]
    public void Files_in_format_2_open_as_they_are_and_unknown_vmids_are_refused()
    {
        var p = ProjectJson.Deserialize("""{"schemaVersion": 2, "nodes": [{"kind": "device", "id": "d"}, {"kind": "item", "id": "i", "parent": "d", "type": "POD", "ref": "web-0"}]}""");
        Assert.Equal("POD web-0", p.Find<ItemNode>("i")!.TypeAndRef);
        var e = Assert.ThrowsAny<Exception>(() => ProjectJson.Deserialize("""{"nodes": [{"kind": "guest", "id": "g", "vmid": {"x": 1}}]}"""));
        Assert.Contains("vmid", e.Message);
    }

    [Fact]
    public void A_clip_from_an_older_tab_pastes_its_guests_as_items()
    {
        var clip = ClipboardOps.FromJson("""
            {"kind": "homelab-diagram/clip", "nodes": [{"kind": "guest", "id": "x", "parent": "g1", "name": "Old", "guestKind": "VM", "vmid": 9}], "roots": ["x"]}
            """);
        var item = Assert.IsType<ItemNode>(Assert.Single(clip!.Nodes));
        Assert.Equal(("VM", "9"), (item.Type, item.Ref));
    }
}

public class ItemTests
{
    [Fact]
    public void Any_device_holds_items_and_zones()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new ItemNode { Id = "dns", Parent = "pc", Name = "Pi-hole", Type = "APP" } },
            new AddNode { Node = new ZoneNode { Id = "docker", Parent = "sw", Name = "Docker" } },
            new AddNode { Node = new ItemNode { Id = "c1x", Parent = "docker", Name = "immich", Type = "DOCKER" } });
        var pc = NodeRenderer.Render(new RenderContext(p), p.Find("pc")!);
        Assert.Contains(pc.Regions, r => r is { Id: "dns", Kind: "item" });
        Assert.Contains(pc.Regions, r => r.Kind == "itemList" && r.Takes("item"));
        Assert.Contains("Pi-hole", pc.Element.ToMarkup());
        // an item holds items one level deep
        p = p.Run(new AddNode { Node = new ItemNode { Id = "nested", Parent = "dns" } });
        Assert.Contains("one level deep", p.Fails(new AddNode { Node = new ItemNode { Id = "deeper", Parent = "nested" } }));
        Assert.Contains("can't hold", p.Fails(new AddNode { Node = new ZoneNode { Id = "z", Parent = "dns" } }));
    }

    [Fact]
    public void An_item_moved_to_another_device_keeps_its_properties()
    {
        var p = TestData.Small();
        var before = p.Find<ItemNode>("ct1")!;
        p = p.Run(new ReparentNode { Id = "ct1", Parent = "pc" });
        Assert.Equal(before with { Parent = "pc" }, p.Find<ItemNode>("ct1"));
        Assert.Contains(NodeRenderer.Render(new RenderContext(p), p.Find("pc")!).Regions, r => r.Id == "ct1");
        // a zone moves with everything in it
        p = p.Run(new ReparentNode { Id = "dmz", Parent = "pc" });
        Assert.Equal("pc", p.Find("dmz")!.Parent);
        Assert.Equal(["g1", "ct2"], p.Descendants("dmz").Select(n => n.Id));
    }

    [Fact]
    public void Change_type_keeps_name_addresses_ports_cables_and_children()
    {
        var p = TestData.Small().Run(new SetNodeProps { Id = "pc", Props = new JsonObject { ["ip"] = "10.0.10.5", ["notes"] = "under the desk" } });
        p = p.Run(new ApplyTemplate { Id = "pc", Template = "sbc" });
        var pc = p.Find<DeviceNode>("pc")!;
        Assert.Equal(("PC", "server", "single-board PC", "10.0.10.5", "under the desk"), (pc.Name, pc.Role, pc.Type, pc.Ip, pc.Notes));
        Assert.Equal(["glyph-sbc"], pc.Icons);                    // it had no icon of its own
        Assert.Equal("eth0", Assert.Single(pc.Ports).Id);
        Assert.NotNull(p.FindLink("c1"));                        // the cable stays plugged in

        p = p.Run(new ApplyTemplate { Id = "srv", Template = "switch" });
        var srv = p.Find<DeviceNode>("srv")!;
        Assert.True(srv.ShowPortRow);
        Assert.Equal(4, p.Descendants("srv").Count());            // zone, group, two chips
        Assert.NotNull(p.FindLink("c2"));

        // an icon the user picked stays; a template glyph is replaced
        p = p.Run(new SetNodeProps { Id = "pc", Props = new JsonObject { ["icons"] = new JsonArray("raspberry-pi") } },
            new ApplyTemplate { Id = "pc", Template = "workstation" });
        Assert.Equal(["raspberry-pi"], p.Find<DeviceNode>("pc")!.Icons);
    }

    [Fact]
    public void Change_type_of_an_item_and_what_it_refuses()
    {
        var p = TestData.Small().Run(new ApplyTemplate { Id = "ct1", Template = "vm" });
        var vm = p.Find<ItemNode>("ct1")!;
        Assert.Equal(("VM", "149", "traefik", "Traefik"), (vm.Type, vm.Ref, vm.Host, vm.Name));
        p = p.Run(new ApplyTemplate { Id = "ct2", Template = "pool" });
        Assert.Equal(("POOL", "Grafana"), (p.Find<ItemNode>("ct2")!.Type, p.Find<ItemNode>("ct2")!.Name));
        Assert.Equal(["glyph-pool"], p.Find<ItemNode>("ct2")!.Icons);
        Assert.Contains("makes another kind of node (device)", p.Fails(new ApplyTemplate { Id = "ct1", Template = "nas" }));
        Assert.Contains("makes another kind of node (item)", p.Fails(new ApplyTemplate { Id = "pc", Template = "docker" }));
        Assert.Contains("no type to change", p.Fails(new ApplyTemplate { Id = "dmz", Template = "zone" }));
        Assert.Contains("no template", p.Fails(new ApplyTemplate { Id = "pc", Template = "toaster" }));
        Assert.Equal("Change type", new ApplyTemplate { Id = "pc", Template = "nas" }.Label);
    }

    [Fact]
    public void Change_type_round_trips_as_a_command()
    {
        var json = ProjectJson.Serialize(new ApplyTemplate { Id = "pc", Template = "sbc" });
        Assert.Contains("\"op\": \"applyTemplate\"", json);
        Assert.IsType<ApplyTemplate>(ProjectJson.DeserializeCommand(json));
    }

    [Fact]
    public void Every_template_makes_a_valid_node_with_a_built_in_icon()
    {
        Assert.Equal(TemplateSet.BuiltIn.All.Count, TemplateSet.BuiltIn.All.Select(t => t.Id).Distinct().Count());
        var p = TestData.Small();
        foreach (var t in TemplateSet.BuiltIn.All)
        {
            Assert.Contains(t.Icon, IconStore.BundledNames);
            var n = t.Create();
            if (n is DeviceNode d) Assert.All(d.Icons, i => Assert.Contains(i, IconStore.BundledNames));
            if (n is ItemNode i0) Assert.All(i0.Icons, i => Assert.Contains(i, IconStore.BundledNames));
            var parent = t.Kind switch { "item" or "zone" => "srv", "group" => "dmz", _ => null };
            var node = parent is null ? n with { X = 0, Y = 0 } : n with { Parent = parent };
            var r = new AddNode { Node = node }.Apply(p);
            Assert.True(r.Ok, $"{t.Id}: {r.Error}");
        }
        Assert.Equal(["ct", "vm", "docker", "app", "pod", "pool"], TemplateSet.BuiltIn.For(TestData.Small().Find("ct1")!).Select(t => t.Id));
        Assert.Empty(TemplateSet.BuiltIn.For(TestData.Small().Find("dmz")!));
        Assert.Equal("ct", TemplateSet.BuiltIn.Current(TestData.Small().Find("ct1")!)!.Id);
        Assert.Equal("server", TemplateSet.BuiltIn.Current(TestData.Small().Find("srv")!)!.Id);
    }

    [Fact]
    public void New_roles_are_placed_cloud_right_of_the_internet_power_below_the_servers()
    {
        var p = new Project().Run(
            new AddNode { Node = new InternetNode { Id = "inet" } },
            new AddNode { Node = new DeviceNode { Id = "vps", Role = "cloud", Name = "vps" } },
            new AddNode { Node = new DeviceNode { Id = "srv", Role = "server", Name = "srv" } },
            new AddNode { Node = new DeviceNode { Id = "ups", Role = "ups", Name = "ups" } });
        p = AutoPlace.Apply(p);
        var (inet, vps, srv, ups) = (p.Find("inet")!, p.Find("vps")!, p.Find("srv")!, p.Find("ups")!);
        Assert.Equal(inet.Y, vps.Y);
        Assert.True(vps.X > inet.X);
        Assert.True(ups.Y > srv.Y);

        // a cloud host added later goes next to the internet node that is already placed
        p = AutoPlace.Apply(p.Run(new AddNode { Node = new DeviceNode { Id = "b2", Role = "cloud", Name = "b2" } }));
        Assert.Equal(inet.Y, p.Find("b2")!.Y);
        Assert.True(p.Find("b2")!.X > vps.X);
    }

    [Fact]
    public void A_cloud_host_has_a_cloud_in_its_tab()
    {
        var p = new Project().Run(
            new AddNode { Node = new DeviceNode { Id = "a", Role = "cloud", Name = "Hetzner", Type = "VPS", X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "b", Role = "other", Name = "Hetzner", Type = "VPS", X = 0, Y = 300 } });
        var ctx = new RenderContext(p);
        Assert.Equal(NodeRenderer.TabWidth(ctx, p.Find<DeviceNode>("b")!) + 24, NodeRenderer.TabWidth(ctx, p.Find<DeviceNode>("a")!), 3);
        var cloud = IconStore.DataUri(p, "glyph-cloud")!;
        Assert.Contains(cloud, NodeRenderer.Render(ctx, p.Find("a")!).Element.ToMarkup());
        Assert.DoesNotContain(cloud, NodeRenderer.Render(ctx, p.Find("b")!).Element.ToMarkup());
    }

    [Fact]
    public void An_item_without_id_or_icon_shows_its_type_and_the_type_glyph()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new ItemNode { Id = "zb", Parent = "g1", Name = "Zigbee", Type = "ZB" } },
            new AddNode { Node = new ItemNode { Id = "ha", Parent = "pc", Name = "Home Assistant", Type = "DOCKER" } });
        var srv = NodeRenderer.Render(new RenderContext(p), p.Find("srv")!).Element.ToMarkup();
        Assert.Contains(">ZB<", srv);                                                   // the type alone, without a ref
        Assert.Contains(IconStore.DataUri(p, Template.ItemGlyph("ZB"))!, srv);          // and its glyph instead of no icon
        var pc = NodeRenderer.Render(new RenderContext(p), p.Find("pc")!).Element.ToMarkup();
        Assert.Contains(">DOCKER<", pc);                                                // a wide card without a note
        Assert.Contains(IconStore.DataUri(p, "glyph-docker")!, pc);
        // a wide card with a note still says its type, unless the note starts with it (as the example's "CT 101 · …" do)
        var noted = p.Run(new SetNodeProps { Id = "ha", Props = new JsonObject { ["note"] = "home automation" } });
        Assert.Contains(">DOCKER<", NodeRenderer.Render(new RenderContext(noted), noted.Find("pc")!).Element.ToMarkup());
        var repeated = p.Run(new SetNodeProps { Id = "ha", Props = new JsonObject { ["note"] = "DOCKER · home automation" } });
        Assert.DoesNotContain(">DOCKER<", NodeRenderer.Render(new RenderContext(repeated), repeated.Find("pc")!).Element.ToMarkup());
        Assert.Equal(["glyph-antenna", "glyph-pool", "glyph-container"], new[] { "zb", "SHARE", "Jail" }.Select(Template.ItemGlyph));
    }

    [Fact]
    public void A_chip_with_rows_draws_its_icon_when_the_rows_have_none()
    {
        var pool = new ItemNode
        {
            Id = "vol1",
            Parent = "g1",
            Name = "volume1",
            Type = "POOL",
            Icons = ["glyph-pool"],
            Rows = [new ItemRow { Name = "photo", Note = "SMB" }, new ItemRow { Name = "backup", Note = "NFS" }],
        };
        var p = TestData.Small().Run(new AddNode { Node = pool });
        string Markup(Project q) => NodeRenderer.Render(new RenderContext(q), q.Find("srv")!).Element.ToMarkup();
        Assert.Contains(IconStore.DataUri(p, "glyph-pool")!, Markup(p));
        // rows with icons of their own (apps in a Docker VM): the header stays without one, as before
        var apps = p.Run(new SetNodeProps { Id = "vol1", Props = new JsonObject { ["rows"] = JsonNode.Parse("""[{ "name": "n8n", "icon": "glyph-app" }]""") } });
        Assert.DoesNotContain(IconStore.DataUri(p, "glyph-pool")!, Markup(apps));
    }

    [Fact]
    public void A_single_board_pc_is_still_one_under_its_old_tab_text()
    {
        var pi = new DeviceNode { Id = "pi", Role = "server", Name = "pi", Type = "single-board computer" };
        Assert.Equal("sbc", TemplateSet.BuiltIn.Current(pi)!.Id);
        Assert.Equal("Single-board PC", TemplateSet.BuiltIn.Find("sbc")!.Name);
    }

    [Fact]
    public void Add_container_or_app_adds_a_ct_on_a_server_and_docker_elsewhere()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = TemplateSet.BuiltIn.Find("sbc")!.Create() with { Id = "pi", X = 0, Y = 900 } },
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "nas", X = 600, Y = 900 } });
        Assert.Equal("ct", TemplateSet.BuiltIn.ContainerFor(p, "srv").Id);      // a hypervisor
        Assert.Equal("ct", TemplateSet.BuiltIn.ContainerFor(p, "g1").Id);       // a group in a zone on it
        Assert.Equal("docker", TemplateSet.BuiltIn.ContainerFor(p, "nas").Id);
        Assert.Equal("docker", TemplateSet.BuiltIn.ContainerFor(p, "pi").Id);   // a single-board PC runs Docker, not LXC
        Assert.Equal("docker", TemplateSet.BuiltIn.ContainerFor(p, "pc").Id);
    }

    [Fact]
    public void Items_are_found_by_type_ref_and_rows()
    {
        var p = TestData.Small().Run(new AddNode
        {
            Node = new ItemNode { Id = "tank", Parent = "pc", Name = "tank", Type = "POOL", Ref = "z1", Rows = [new ItemRow { Name = "media", Note = "NFS" }] },
        });
        Assert.Equal(["tank"], Search.Find(p, "POOL z1"));
        Assert.Equal(["tank"], Search.Find(p, "media"));
        Assert.Equal([], Search.Find(p, "guest"));
    }
}
