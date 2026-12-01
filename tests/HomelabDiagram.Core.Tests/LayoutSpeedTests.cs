using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;
using static HomelabDiagram.Core.Tests.LinkRoutingTests;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// Round 4: every edit lays the diagram out again, and in the browser (.NET in WebAssembly, interpreted) routing the links was
/// the slow part: 1.2 s per arrow key in lab A. What made it slow there was garbage (a list for every candidate route), which
/// a fast desktop run hides, so the budget is on what the router allocates.
/// </summary>
public class LayoutSpeedTests
{
    private static readonly RenderOptions Editor = new() { Editor = true };

    /// <summary>Lab A's mix: Wi-Fi to three clients, power from a UPS, flows between chips, a tunnel, cables.</summary>
    private static Project Busy()
    {
        var p = Lab(placed: false).Run(
            new AddNode { Node = new DeviceNode { Id = "pi", Role = "server", Name = "pi", Type = "Pi", Os = "Raspberry Pi OS" } },
            new AddNode { Node = new ItemNode { Id = "adguard", Parent = "pi", Name = "AdGuard", Type = "DOCKER" } },
            new SetNodeProps { Id = "nas", Props = new() { ["ports"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["id"] = "eth0" }) } },
            new Connect { Link = new Link { Id = "sw-nas", A = new("switch", "p1"), B = new("nas", "eth0") } },
            Link(LinkKind.Power, "ups", "nas", "ups-nas"),
            Link(LinkKind.Power, "ups", "fritz", "ups-fritz"),
            Link(LinkKind.Power, "ups", "switch", "ups-switch"),
            Link(LinkKind.Tunnel, "vps", "fritz", "wg", "WireGuard"),
            Link(LinkKind.Flow, "caddy", "jellyfin", "media", "media"),
            Link(LinkKind.Flow, "jellyfin", "adguard", "dns"),
            Link(LinkKind.Flow, "immich", "nas", "backup", "backup"));
        return AutoPlace.Apply(p);
    }

    [Fact]
    public void Routing_lab_a_allocates_little()
    {
        var p = Busy();
        var layout = new LayoutCache().Build(p, Editor);
        var cables = CableRouter.Route(p, layout.Nodes);
        Assert.True(layout.Links.Count(l => !l.Link.PortToPort) >= 12);
        LinkRouter.Route(layout.Ctx, layout.Nodes, cables);   // warm up
        var before = GC.GetAllocatedBytesForCurrentThread();
        LinkRouter.Route(layout.Ctx, layout.Nodes, cables);
        var kb = (GC.GetAllocatedBytesForCurrentThread() - before) / 1024;
        // before the fix this lab took about 11 MB, now under 1 MB
        Assert.True(kb < 3_000, $"routing allocated {kb} KB");
    }

    [Fact]
    public void Moving_everything_moves_the_routes_along_as_a_fresh_layout_would()
    {
        var p = Busy();
        var cache = new LayoutCache();
        var first = cache.Build(p, Editor);
        foreach (var (dx, dy) in new[] { (8.0, 0.0), (0.0, -32.0), (16.0, 32.0) })
        {
            p = p.Run(new Batch { Commands = [.. p.TopLevel.Select(n => (Command)new MoveNode { Id = n.Id, X = n.X!.Value + dx, Y = n.Y!.Value + dy })] });
            var moved = cache.Build(p, Editor);
            var fresh = new LayoutCache().Build(p, Editor);
            Assert.Equal(fresh.Links.Count, moved.Links.Count);
            for (var i = 0; i < fresh.Links.Count; i++)
            {
                Assert.Equal(fresh.Links[i].Link.Id, moved.Links[i].Link.Id);
                Assert.Equal(fresh.Links[i].Points, moved.Links[i].Points);
                Assert.Equal(fresh.Links[i].A, moved.Links[i].A);
                Assert.Equal(fresh.Links[i].B, moved.Links[i].B);
                Assert.Equal(fresh.Links[i].Label, moved.Links[i].Label);
            }
        }
        // all in all 24 px to the right
        var last = cache.Build(p, Editor);
        Assert.Equal(first.Links.Select(l => l.Points.Select(q => q with { X = q.X + 24 })), last.Links.Select(l => l.Points));
    }

    [Fact]
    public void Moving_one_card_routes_again()
    {
        var p = Busy();
        var cache = new LayoutCache();
        cache.Build(p, Editor);
        var ups = p.Find("ups")!;
        p = p.Run(new MoveNode { Id = "ups", X = ups.X!.Value + 400, Y = ups.Y!.Value });
        var moved = cache.Build(p, Editor);
        var fresh = new LayoutCache().Build(p, Editor);
        Assert.Equal(fresh.Links.Select(l => l.Points), moved.Links.Select(l => l.Points));
    }
}
