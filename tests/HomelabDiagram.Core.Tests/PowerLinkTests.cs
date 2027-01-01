using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using static HomelabDiagram.Core.Tests.LinkRoutingTests;

namespace HomelabDiagram.Core.Tests;

/// <summary>Phase 3 review: a UPS feeds boxes, not containers, pools or the internet.</summary>
public class PowerLinkTests
{
    [Fact]
    public void Adding_groups_reuses_ungrouped_outlets_and_grows_only_by_the_shortfall()
    {
        var ups = Lab().Find<DeviceNode>("ups")! with { ShowPowerRow = true, OutletCount = 8 };
        var backup = OutletCount.AddGroup(ups, "Battery backup", 4);
        Assert.Equal(8, backup.Outlets);
        Assert.Equal(new OutletCount(null, 4), OutletCount.Rows(backup).Last());
        var both = OutletCount.AddGroup(backup, "Surge only", 6);
        Assert.Equal(10, both.Outlets);
        Assert.Equal(new OutletGroup("Surge only", 5, 10), both.OutletGroups!.Last());
        var third = OutletCount.AddGroup(both, "Switched", 1);
        Assert.Equal(new OutletGroup("Switched", 11, 11), third.OutletGroups!.Last());
    }

    [Fact]
    public void Resizing_a_group_updates_the_total_and_later_ranges_without_moving_a_link()
    {
        var p = Lab();
        var original = p.Find<DeviceNode>("ups")!;
        var ups = original with { ShowPowerRow = true, OutletCount = 8, OutletGroups = [new("Battery", 1, 4), new("Surge", 5, 8)] };
        p = p.Run(Edits.Node(original, ups)!, Link(LinkKind.Power, "ups", "nas", "feed"));
        p = p.Run(Connections.Replug(p, p.FindLink("feed")!, "a", "ups", outlet: 7));
        var rows = OutletCount.Rows(ups);
        var resized = OutletCount.ApplyTo(ups, rows.SetItem(0, new("Battery", 3)));
        p = p.Run(Edits.Node(ups, resized)!);
        var current = p.Find<DeviceNode>("ups")!;
        Assert.Equal(7, current.Outlets);
        Assert.Equal(new OutletGroup("Surge", 4, 7), current.OutletGroups!.Last());
        Assert.Equal("feed", p.PowerAt("ups", 7)?.Id);
        var tooSmall = OutletCount.ApplyTo(current, rows.SetItem(0, new("Battery", 2)));
        Assert.False(Edits.Node(current, tooSmall)!.Apply(p).Ok);
    }

    [Fact]
    public void Outlet_groups_label_ranges_without_moving_connections_or_claiming_new_outlets()
    {
        var p = Lab().Run(
            new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = true, ["outletCount"] = 3 } },
            Link(LinkKind.Power, "ups", "nas", "first"),
            Link(LinkKind.Power, "ups", "switch", "second"),
            Link(LinkKind.Power, "ups", "printer", "third"));
        var ups = p.Find<DeviceNode>("ups")!;
        var grouped = ups with { OutletGroups = [new("Surge only", 3, 3), new("Battery backup", 1, 2)] };
        p = p.Run(Edits.Node(ups, grouped)!, Link(LinkKind.Power, "ups", "laptop", "fourth"));
        p = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        var device = p.Find<DeviceNode>("ups")!;
        Assert.DoesNotContain(device.OutletGroups!, g => g.Last >= 4);
        Assert.Equal("fourth", p.PowerAt("ups", 4)?.Id);
        var layout = new LayoutCache().Build(p, new RenderOptions());
        var card = layout.Nodes["ups"];
        var feed = layout.Links.Single(l => l.Link.Id == "third");
        Assert.Equal(card.X + card.Outlets[3].Jack!.Value.Cx, feed.A.Point.X);
        var svg = SvgExporter.Export(p);
        Assert.Contains("Battery backup", svg);
        Assert.Contains("Surge only", svg);
        p = p.Run(Edits.Node(device, device with { OutletGroups = null })!);
        Assert.DoesNotContain("Surge only", SvgExporter.Export(p));
        Assert.Equal("third", p.PowerAt("ups", 3)?.Id);
    }

    [Fact]
    public void Outlet_ranges_must_be_named_disjoint_and_within_the_row()
    {
        var p = Lab();
        var ups = p.Find<DeviceNode>("ups")!;
        foreach (var bad in new OutletGroup[] { new(" ", 1, 2), new("Overlap", 1, 3), new("Reversed", 2, 1), new("Outside", 5, 9) })
        {
            var edited = ups with { ShowPowerRow = true, OutletGroups = [new("Backup", 3, 4), bad] };
            Assert.False(Edits.Node(ups, edited)!.Apply(p).Ok);
        }
    }

    [Theory]
    [InlineData("ups")]
    [InlineData("pdu")]
    public void Row_separates_existing_feeds_and_leaves_network_jacks_and_incoming_power_alone(string role)
    {
        var p = Lab().Run(
            new SetNodeProps { Id = "ups", Props = new() { ["role"] = role, ["showPortRow"] = true } },
            new AddPort { Node = "ups", Port = new Port { Id = "1" } },
            Link(LinkKind.Power, "ups", "nas", "first"),
            Link(LinkKind.Power, "ups", "switch", "second"),
            Link(LinkKind.Power, "fritz", "ups", "input"));
        var cache = new LayoutCache();
        Assert.Empty(cache.Build(p, new RenderOptions()).Nodes["ups"].Outlets);
        p = p.Run(new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = true, ["outletCount"] = 3 } });
        var layout = cache.Build(p, new RenderOptions());
        var card = layout.Nodes["ups"];
        Assert.Equal(3, card.Outlets.Count);
        Assert.True(card.Ports["1"].Jack!.Value.Right < card.Outlets[1].Jack!.Value.X);
        Assert.Null(p.LinkAt("ups", "1"));
        Assert.Null(p.FindLink("input")!.B.Outlet);
        Assert.Null(p.PowerAt("ups", 3));
        var feeds = layout.Links.Where(l => l.Link.A.Node == "ups").ToList();
        Assert.Equal(2, feeds.Select(l => l.A.Point.X).Distinct().Count());
        Assert.All(feeds, l => Assert.Equal(card.X + card.Outlets[l.Link.A.Outlet!.Value].Jack!.Value.Cx, l.A.Point.X));
        Assert.Empty(ProjectValidator.Check(p));
    }

    [Fact]
    public void Replug_reserves_one_outlet_and_grows_only_when_full()
    {
        var p = Lab().Run(
            new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = true, ["outletCount"] = 2 } },
            Link(LinkKind.Power, "ups", "nas", "first"));
        p = p.Run(Connections.Replug(p, p.FindLink("first")!, "a", "ups", outlet: 2),
            Link(LinkKind.Power, "ups", "switch", "second"));
        Assert.Equal("second", p.PowerAt("ups", 1)?.Id);
        Assert.Contains("taken", p.Fails(Connections.Replug(p, p.FindLink("second")!, "a", "ups", outlet: 2)));
        Assert.False(new SetNodeProps { Id = "ups", Props = new() { ["outletCount"] = 1 } }.Apply(p).Ok);
        p = p.Run(Link(LinkKind.Power, "ups", "printer", "third"), new Disconnect { Id = "second" },
            new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = false } });
        p = ProjectJson.Deserialize(ProjectJson.Serialize(p)).Run(
            new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = true } });
        Assert.Equal(3, p.Find<DeviceNode>("ups")!.Outlets);
        Assert.Null(p.PowerAt("ups", 1));
        Assert.Equal("first", p.PowerAt("ups", 2)?.Id);
        Assert.Equal("third", p.PowerAt("ups", 3)?.Id);
        p = p.Run(new ReverseLink { Id = "first" }, Connections.ToCable(p, p.FindLink("third")!));
        Assert.Null(p.FindLink("first")!.B.Outlet);
        Assert.Null(p.FindLink("third")!.A.Outlet);
        Assert.Empty(ProjectValidator.Check(p));
    }

    [Fact]
    public void Power_rows_cannot_grow_past_48_outlets()
    {
        var p = Lab().Run(new SetNodeProps { Id = "ups", Props = new() { ["showPowerRow"] = true, ["outletCount"] = 48 } });
        Assert.Contains("1–48", p.Fails(new SetNodeProps { Id = "ups", Props = new() { ["outletCount"] = 49 } }));

        for (var i = 1; i <= 49; i++)
        {
            var device = $"device-{i}";
            p = p.Run(new AddNode { Node = new DeviceNode { Id = device, Name = device } });
            var feed = Link(LinkKind.Power, "ups", device, $"feed-{i}");
            if (i <= 48) p = p.Run(feed);
            else Assert.Contains("has no free outlets", p.Fails(feed));
        }
        Assert.Equal("feed-48", p.PowerAt("ups", 48)?.Id);
    }

    [Fact]
    public void Power_runs_between_devices_only()
    {
        var p = Lab();
        Assert.Contains("immich is not a device", p.Fails(Link(LinkKind.Power, "ups", "immich", "x")));
        Assert.Contains("is not a device", p.Fails(Link(LinkKind.Power, "ups", "docker", "x")));
        p = p.Run(new AddNode { Node = new InternetNode { Id = "internet", X = 0, Y = 0 } });
        Assert.Contains("is not a device", p.Fails(Link(LinkKind.Power, "ups", "internet", "x")));
        p = p.Run(Link(LinkKind.Flow, "ups", "immich", "f"));
        Assert.Contains("power runs between devices", p.Fails(new SetLink { Id = "f", Props = new System.Text.Json.Nodes.JsonObject { ["kind"] = "power" } }));
        // the kind a UPS link to a chip starts as: the next that fits, not power
        Assert.Equal(LinkKind.Flow, Templates.Template.DefaultLink(p, p.Find("ups")!, p.Find("immich")));
        Assert.Equal(LinkKind.Power, Templates.Template.DefaultLink(p, p.Find("ups")!, p.Find("nas")));
        Assert.False(Command.CanEnd(LinkKind.Power, p.Find("internet")!));
        Assert.True(Command.CanEnd(LinkKind.Flow, p.Find("immich")!));
        var broken = p with { Links = [new Link { Id = "bad", Kind = LinkKind.Power, A = new("ups"), B = new("immich") }] };
        Assert.Contains("Power from ups goes to immich; power runs between devices", ProjectValidator.Check(broken));
    }
}
