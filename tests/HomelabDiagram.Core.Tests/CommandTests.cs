using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class CommandTests
{
    [Fact]
    public void AddNode_generates_unique_ids_from_name()
    {
        var p = TestData.Small().Run(new AddNode { Node = new DeviceNode { Id = "", Name = "Switch" } });
        Assert.NotNull(p.Find("switch"));
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "", Name = "Switch" } });
        Assert.NotNull(p.Find("switch-2"));
    }

    [Fact]
    public void AddNode_rejects_bad_input()
    {
        var p = TestData.Small();
        Assert.Contains("already used", p.Fails(new AddNode { Node = new DeviceNode { Id = "sw" } }));
        Assert.Contains("can't be top-level", p.Fails(new AddNode { Node = new ItemNode { Id = "x" } }));
        Assert.Contains("can't hold", p.Fails(new AddNode { Node = new DeviceNode { Id = "x", Parent = "g1" } }));
        Assert.Contains("no VLAN", p.Fails(new AddNode { Node = new DeviceNode { Id = "x", Vlan = "77" } }));
        Assert.Contains("no node", p.Fails(new AddNode { Node = new ItemNode { Id = "x", Parent = "nope" } }));
    }

    [Fact]
    public void AddNode_inserts_at_index_among_siblings()
    {
        var p = TestData.Small().Run(new AddNode { Node = new ItemNode { Id = "ct0", Parent = "g1", Name = "First" }, Index = 0 });
        Assert.Equal(["ct0", "ct1", "ct2"], p.Children("g1").Select(n => n.Id));
    }

    [Fact]
    public void RemoveNode_cascades_children_and_cables()
    {
        var p = TestData.Small().Run(new RemoveNode { Id = "srv" });
        Assert.Null(p.Find("dmz"));
        Assert.Null(p.Find("ct1"));
        Assert.Null(p.FindLink("c2"));
        Assert.NotNull(p.FindLink("c1"));
    }

    [Fact]
    public void MoveNode_only_for_top_level()
    {
        var p = TestData.Small().Run(new MoveNode { Id = "pc", X = 12, Y = 24 });
        Assert.Equal(12, p.Find("pc")!.X);
        Assert.Contains("only top-level", p.Fails(new MoveNode { Id = "ct1", X = 1, Y = 1 }));
    }

    [Fact]
    public void SetNodeProps_patches_and_removes()
    {
        var p = TestData.Small().Run(new SetNodeProps { Id = "pc", Props = new JsonObject { ["model"] = "Gaming PC", ["vlan"] = null } });
        var pc = p.Find<DeviceNode>("pc")!;
        Assert.Equal("Gaming PC", pc.Model);
        Assert.Null(pc.Vlan);
        Assert.Contains("can't be set", p.Fails(new SetNodeProps { Id = "pc", Props = new JsonObject { ["kind"] = "zone" } }));
        Assert.Contains("no VLAN", p.Fails(new SetNodeProps { Id = "pc", Props = new JsonObject { ["vlan"] = "99" } }));
    }

    [Fact]
    public void SetNodeProps_removing_a_port_removes_its_cable()
    {
        var p = TestData.Small().Run(new SetNodeProps { Id = "pc", Props = new JsonObject { ["ports"] = new JsonArray() } });
        Assert.Null(p.FindLink("c1"));
    }

    [Fact]
    public void Reparent_and_reorder()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new GroupNode { Id = "g2", Parent = "dmz", Name = "Other", Column = 1 } },
            new ReparentNode { Id = "ct2", Parent = "g2" },
            new ReorderNode { Id = "g2", Index = 0 });
        Assert.Equal("g2", p.Find("ct2")!.Parent);
        Assert.Equal(["g2", "g1"], p.Children("dmz").Select(n => n.Id));
        Assert.Contains("itself", p.Fails(new ReparentNode { Id = "dmz", Parent = "g1" }) + p.Fails(new ReparentNode { Id = "g1", Parent = "g1" }));
        Assert.Contains("can't hold", p.Fails(new ReparentNode { Id = "g1", Parent = "g2" }));
    }

    [Fact]
    public void Reparent_to_top_level_needs_kind_that_may_be_top_level()
    {
        var p = TestData.Small();
        Assert.Contains("top-level", p.Fails(new ReparentNode { Id = "ct1", Parent = null }));
    }

    [Fact]
    public void Connect_validates_ports()
    {
        var p = TestData.Small().Run(new AddPort { Node = "pc", Port = new Port { Id = "", Label = "wifi" } });
        Assert.Contains("is taken by the cable to", p.Fails(new Connect { Link = new Link { Id = "", A = new("sw", "p2"), B = new("pc", "wifi") } }));
        Assert.Contains("no port", p.Fails(new Connect { Link = new Link { Id = "", A = new("sw", "nope"), B = new("pc", "wifi") } }));
        Assert.Contains("different", p.Fails(new Connect { Link = new Link { Id = "", A = new("pc", "wifi"), B = new("pc", "wifi") } }));
        Assert.Contains("has no ports", p.Fails(new Connect { Link = new Link { Id = "", A = new("g1", "x"), B = new("pc", "wifi") } }));
        var r = new Connect { Link = new Link { Id = "", A = new("sw", "p1"), B = new("pc", "wifi") } }.Apply(p.Run(new Disconnect { Id = "c2" }));
        Assert.True(r.Ok, r.Error);
        Assert.Equal("sw-pc", r.Created[0]);
    }

    [Fact]
    public void Ports_set_and_remove()
    {
        var p = TestData.Small().Run(new SetPort { Node = "sw", Port = "p2", Props = new JsonObject { ["untagged"] = "20", ["label"] = "two" } });
        Assert.Equal("20", p.Find<DeviceNode>("sw")!.Ports[1].Untagged);
        Assert.Contains("no VLAN", p.Fails(new SetPort { Node = "sw", Port = "p2", Props = new JsonObject { ["tagged"] = new JsonArray("5") } }));
        p = p.Run(new RemovePort { Node = "sw", Port = "p2" });
        Assert.Null(p.FindLink("c1"));
    }

    [Fact]
    public void RemoveVlan_strips_references()
    {
        var p = TestData.Small().Run(new RemoveVlan { Id = "10" });
        Assert.Null(p.Find<DeviceNode>("pc")!.Vlan);
        Assert.Equal(["20"], p.Find<DeviceNode>("sw")!.Ports[0].Tagged);
        Assert.Null(p.Find<DeviceNode>("sw")!.Ports[1].Untagged);
    }

    [Fact]
    public void Batch_is_all_or_nothing()
    {
        var p = TestData.Small();
        var err = p.Fails(new Batch { Commands = [new MoveNode { Id = "pc", X = 5, Y = 5 }, new RemoveNode { Id = "nope" }] });
        Assert.Contains("step 2", err);
    }

    [Fact]
    public void Cable_props_and_waypoints()
    {
        var p = TestData.Small().Run(
            new SetLink { Id = "c1", Props = new JsonObject { ["speed"] = "2.5G", ["kind"] = "console" } },
            new SetLinkRoute { Id = "c1", Waypoints = [new Pt(1, 2)] });
        var c = p.FindLink("c1")!;
        Assert.Equal("2.5G", c.Speed);
        Assert.Equal(LinkKind.Console, c.Kind);
        Assert.Single(c.Waypoints);
        Assert.Contains("can't be changed", p.Fails(new SetLink { Id = "c1", Props = new JsonObject { ["a"] = "x" } }));
    }

    [Fact]
    public void Meta_redaction_icons()
    {
        var p = TestData.Small().Run(
            new SetMeta { Props = new JsonObject { ["title"] = "Lab" } },
            new SetRedaction { Props = new JsonObject { ["domain"] = false } },
            new AddIcon { Name = "jellyfin", Svg = "<svg/>" });
        Assert.Equal("Lab", p.Meta.Title);
        Assert.Equal("example.com", p.Meta.Domain);
        Assert.False(p.Redaction.Domain);
        Assert.True(p.Icons.ContainsKey("jellyfin"));
        Assert.Contains("not an SVG", p.Fails(new AddIcon { Name = "x", Svg = "hello" }));
        Assert.Contains("built-in", p.Fails(new AddIcon { Name = "glyph-cpu", Svg = "<svg/>" }));
    }

    [Fact]
    public void Removing_an_icon_removes_every_use_of_it()
    {
        var p = TestData.Small().Run(
            new AddIcon { Name = "custom-logo", Svg = "<svg/>" },
            new AddIcon { Name = "jellyfin", Svg = "<svg/>" },
            new SetNodeProps
            {
                Id = "srv",
                Props = new JsonObject
                {
                    ["icons"] = new JsonArray("custom-logo", "jellyfin"),
                    ["hardware"] = new JsonArray(new JsonObject { ["icon"] = "custom-logo", ["label"] = "CPU", ["value"] = "x" }),
                    ["services"] = new JsonArray(new JsonObject { ["icon"] = "custom-logo", ["name"] = "DNS" })
                }
            },
            new SetNodeProps
            {
                Id = "ct1",
                Props = new JsonObject
                {
                    ["icons"] = new JsonArray("custom-logo"),
                    ["rows"] = new JsonArray(new JsonObject { ["icon"] = "custom-logo", ["name"] = "app" })
                }
            });
        var ct2 = p.Find("ct2");

        p = p.Run(new RemoveIcon { Name = "custom-logo" });
        Assert.False(p.Icons.ContainsKey("custom-logo"));
        Assert.True(p.Icons.ContainsKey("jellyfin"));
        var srv = p.Find<DeviceNode>("srv")!;
        Assert.Equal(["jellyfin"], srv.Icons);
        Assert.Null(srv.Hardware[0].Icon);
        Assert.Equal("CPU", srv.Hardware[0].Label);
        Assert.Null(srv.Services[0].Icon);
        var ct1 = p.Find<ItemNode>("ct1")!;
        Assert.Empty(ct1.Icons);
        Assert.Null(ct1.Rows[0].Icon);
        Assert.Equal("app", ct1.Rows[0].Name);
        Assert.Same(ct2, p.Find("ct2"));   // untouched nodes stay the same object
        Assert.Contains("no icon", p.Fails(new RemoveIcon { Name = "custom-logo" }));
    }
}

public class ZoneTests
{
    [Fact]
    public void Items_can_sit_directly_in_a_zone_column()
    {
        var p = TestData.Small().Run(new AddNode { Node = new ItemNode { Id = "loose", Parent = "dmz", Name = "Loose", Column = 1 } });
        Assert.Equal("dmz", p.Find("loose")!.Parent);
        var layout = HomelabDiagram.Core.Rendering.NodeRenderer.Render(new HomelabDiagram.Core.Rendering.RenderContext(p), p.Find("srv")!);
        var chip = layout.Regions.Single(r => r.Id == "loose");
        var col1 = layout.Regions.Single(r => r.Id == "dmz:col1");
        Assert.True(col1.Rect.Contains(new Pt(chip.Rect.Cx, chip.Rect.Cy)));
        Assert.True(col1.Takes("item") && col1.Takes("group"));
    }
}

public class ThemeTests
{
    [Fact]
    public void Theme_colours_override_and_reset()
    {
        var p = TestData.Small().Run(new SetThemeColors { Colors = new System.Text.Json.Nodes.JsonObject { ["background"] = "#112233", ["link"] = "#ABCDEF" } });
        var ctx = new HomelabDiagram.Core.Rendering.RenderContext(p);
        Assert.Equal("#112233", ctx.Theme.Background);
        Assert.Equal("#abcdef", ctx.Theme.Link);
        Assert.Contains("#112233", HomelabDiagram.Core.Export.SvgExporter.Export(p));
        p = p.Run(new SetThemeColors { Colors = new System.Text.Json.Nodes.JsonObject { ["background"] = null } });
        Assert.Equal(HomelabDiagram.Core.Themes.Theme.Dark.Background, new HomelabDiagram.Core.Rendering.RenderContext(p).Theme.Background);
        Assert.Contains("not a colour", p.Fails(new SetThemeColors { Colors = new System.Text.Json.Nodes.JsonObject { ["text"] = "red" } }));
        Assert.Contains("unknown", p.Fails(new SetThemeColors { Colors = new System.Text.Json.Nodes.JsonObject { ["nope"] = "#fff" } }));
        p = p.Run(new SetThemeColors { Colors = [], ResetAll = true });
        Assert.Empty(p.ThemeColors);
    }
}

public class GenericTests
{
    [Fact]
    public void Custom_speeds_get_widths_in_order()
    {
        var t = HomelabDiagram.Core.Themes.Theme.Dark;
        Assert.Equal(t.SpeedWidth("10G"), t.SpeedWidth("10G"));
        Assert.True(t.SpeedWidth("5G") > t.SpeedWidth("2.5G"));
        Assert.True(t.SpeedWidth("25G") > t.SpeedWidth("10G"));
        Assert.True(t.SpeedWidth("40 Gbit/s") > t.SpeedWidth("25G"));
        Assert.True(t.SpeedWidth("500M") > t.SpeedWidth("100M") && t.SpeedWidth("500M") < t.SpeedWidth("1G"));
        Assert.Equal(t.SpeedWidth("1G"), t.SpeedWidth("Wi-Fi"));   // no number: the 1G default
    }

    [Fact]
    public void Items_take_any_short_type()
    {
        var p = TestData.Small().Run(new AddNode { Node = new ItemNode { Id = "j", Parent = "g1", Name = "Jail", Type = "Jail", Ref = "3" } });
        Assert.Contains("Jail 3", HomelabDiagram.Core.Export.SvgExporter.Export(p));
        Assert.Contains("at most 16", p.Fails(new SetNodeProps { Id = "j", Props = new System.Text.Json.Nodes.JsonObject { ["type"] = "A very long type text" } }));
        // no type at all is fine (an imported "Apps" card had none), and a ref needn't be a number
        p = p.Run(new SetNodeProps { Id = "j", Props = new System.Text.Json.Nodes.JsonObject { ["type"] = "", ["ref"] = "web-0" } });
        Assert.Contains(">web-0<", HomelabDiagram.Core.Export.SvgExporter.Export(p));
    }

    [Fact]
    public void Notes_and_areas_are_top_level_and_areas_draw_first()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new NoteNode { Id = "n1", X = 0, Y = 0, Text = "Hello\nWorld" } },
            new AddNode { Node = new AreaNode { Id = "a1", X = -20, Y = -20, Name = "Rack 1", W = 900, H = 700 } });
        var layout = new HomelabDiagram.Core.Layout.LayoutCache().Build(p, new HomelabDiagram.Core.Rendering.RenderOptions());
        Assert.Equal("a1", layout.Nodes.Keys.First());
        var svg = HomelabDiagram.Core.Export.SvgExporter.Export(p);
        Assert.True(svg.IndexOf("Rack 1") < svg.IndexOf(">Switch<"));
        Assert.Contains(">World<", svg);
        Assert.Contains("can't hold", p.Fails(new AddNode { Node = new NoteNode { Id = "n2", Parent = "srv" } }));
    }

    [Fact]
    public void Deleting_ports_takes_only_their_cables_and_leaves_the_bond_whole_or_plain()
    {
        // data safety: Delete on selected ports must not take other ports or cables, and must not leave half a bond
        var p = ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));
        var sw = (DeviceNode)p.Find("switch")!;
        var cablesBefore = p.Links.Count;
        var r = Connections.DeletePorts(p, "switch", ["p1", "p3"]).Apply(p);
        Assert.True(r.Ok, r.Error);
        var q = r.Project!;
        var after = (DeviceNode)q.Find("switch")!;
        Assert.Equal(sw.Ports.Where(x => x.Id is not "p1" and not "p3").ToList(), after.Ports);   // the rest keep labels and order
        var gone = p.Links.Where(l => l.Kind == LinkKind.Cable && new[] { "p1", "p3" }.Any(x => l.A.Matches("switch", x) || l.B.Matches("switch", x))).Select(l => l.Id).ToList();
        Assert.Equal(2, gone.Count);
        Assert.Equal(cablesBefore - 2, q.Links.Count);
        Assert.All(gone, id => Assert.Null(q.FindLink(id)));
        // the other cable of the pfSense bond is a plain cable now
        Assert.Null(q.FindLink("pfsense-switch-2")!.Bond);
        Assert.Empty(Bonds.Alone(q));
        Assert.Equal("Delete {0} ports", Connections.DeletePorts(p, "switch", ["p1", "p3"]).Label);
    }
}
