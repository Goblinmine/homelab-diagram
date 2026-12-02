using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>Overlay networks (Tailscale, ZeroTier): devices and items are members, drawn as dots.</summary>
public class OverlayTests
{
    private static readonly Vlan Tailscale = new() { Id = "ts", Tag = "tailnet", Name = "Tailscale", Subnet = "100.64.0.0/10", Color = "#39c5cf", Overlay = true };

    /// <summary>The small lab with a Tailscale overlay: the server and one container are members.</summary>
    private static Project Lab() => TestData.Small().Run(
        new AddVlan { Vlan = Tailscale },
        new SetNodeProps { Id = "srv", Props = new JsonObject { ["overlays"] = new JsonArray("ts") } },
        new SetNodeProps { Id = "ct1", Props = new JsonObject { ["overlays"] = new JsonArray("ts") } },
        new AddNode { Node = new VlanTableNode { Id = "nets", X = 1400, Y = 0 } },
        new AddNode { Node = new LegendNode { Id = "lg", X = 1400, Y = 600 } });

    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions { Editor = true });

    [Fact]
    public void Membership_and_the_overlay_flag_round_trip_and_stay_out_of_the_file_when_unset()
    {
        var p = Lab();
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"overlay\": true", json);
        Assert.Contains("\"overlays\": [\n        \"ts\"\n      ]", json);
        Assert.Equal(1, CountOf(json, "\"overlay\":"));   // only the Tailscale network has the flag
        Assert.Equal(json, ProjectJson.Serialize(ProjectJson.Deserialize(json)));
        Assert.DoesNotContain("overlays", ProjectJson.Serialize(TestData.Small()));
        Assert.Empty(ProjectValidator.Check(p));
    }

    [Fact]
    public void A_member_must_name_a_network_that_exists()
    {
        var p = Lab();
        Assert.Contains("no VLAN 'zt'", p.Fails(new SetNodeProps { Id = "pc", Props = new JsonObject { ["overlays"] = new JsonArray("zt") } }));
        var bad = p with { Nodes = p.Nodes.Replace(p.Find("pc")!, p.Find<DeviceNode>("pc")! with { Overlays = ["10"] }) };
        Assert.Contains("PC is a member of LAN, which is not an overlay network", ProjectValidator.Check(bad));
    }

    [Fact]
    public void Members_show_a_dot_and_a_device_tab_grows_for_it()
    {
        var p = Lab();
        var ctx = new RenderContext(p);
        var srv = p.Find<DeviceNode>("srv")!;
        Assert.Equal(NodeRenderer.TabWidth(new RenderContext(TestData.Small()), srv) + Draw.DotsWidth(1), NodeRenderer.TabWidth(ctx, srv), 3);
        var markup = NodeRenderer.Render(ctx, srv).Element.ToMarkup();
        Assert.Equal(2, CountOf(markup, "fill=\"#39c5cf\""));           // the server's tab and the container's chip
        Assert.Contains("<title>Tailscale</title>", markup);
        Assert.Equal(0, CountOf(NodeRenderer.Render(ctx, p.Find("pc")!).Element.ToMarkup(), "#39c5cf"));
    }

    [Fact]
    public void The_network_table_marks_the_overlay_and_counts_its_members()
    {
        var svg = SvgExporter.Export(Lab());
        Assert.Contains("overlay · 2 members", svg);
        Assert.Contains(LegendInfo.DefaultText("overlay"), svg);
        Assert.Contains("overlay", LegendInfo.Of(Lab()).Used);
        Assert.DoesNotContain("overlay", LegendInfo.Of(TestData.Small()).Used);
        var one = Lab().Run(new SetNodeProps { Id = "ct1", Props = new JsonObject { ["overlays"] = null } });
        Assert.Contains("overlay · 1 member<", SvgExporter.Export(one));
    }

    [Fact]
    public void Search_finds_members_by_the_overlays_name()
    {
        var p = Lab();
        Assert.Equal(["srv", "ct1"], Search.Find(p, "tailscale"));
        Assert.Equal(["srv", "ct1"], Search.Find(p, "tailnet"));
    }

    [Fact]
    public void Deleting_the_network_or_making_it_a_plain_one_ends_every_membership()
    {
        var gone = Lab().Run(new RemoveVlan { Id = "ts" });
        Assert.All(gone.Nodes, n => Assert.Empty(n.OverlayIds));
        Assert.Empty(ProjectValidator.Check(gone));

        var plain = Lab().Run(new SetVlan { Id = "ts", Props = new JsonObject { ["overlay"] = false } });
        Assert.All(plain.Nodes, n => Assert.Empty(n.OverlayIds));
        Assert.Null(plain.Find<DeviceNode>("srv")!.Overlays);   // nothing left in the file
        Assert.Empty(ProjectValidator.Check(plain));
    }

    [Fact]
    public void A_growing_tab_is_a_layout_change_the_cache_sees()
    {
        var cache = new LayoutCache();
        var before = cache.Build(TestData.Small(), new RenderOptions()).Nodes["srv"].TabW;
        var after = cache.Build(Lab(), new RenderOptions()).Nodes["srv"].TabW;
        Assert.True(after > before);
        // the table's member count follows the nodes
        var two = cache.Build(Lab(), new RenderOptions()).Nodes["nets"].Element.ToMarkup();
        var one = cache.Build(Lab().Run(new SetNodeProps { Id = "srv", Props = new JsonObject { ["overlays"] = null } }), new RenderOptions()).Nodes["nets"].Element.ToMarkup();
        Assert.NotEqual(two, one);
    }

    private static int CountOf(string s, string part) => (s.Length - s.Replace(part, "").Length) / part.Length;
}
