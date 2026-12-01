using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>A card that grows pushes the cards it now covers out of the way, in the same undo step.</summary>
public class MakeRoomTests
{
    private static Rect Box(Project p, string id) => NodeRenderer.Render(new RenderContext(p, new RenderOptions { Editor = true }), p.Find(id)!).Bounds;

    private static Project Apply(Project p, Command c) => p.Run(MakeRoom.With(p, c));

    /// <summary>A plain device "a" with six ports, "b" just right of it, "c" just below it, "d" just right of "b".</summary>
    private static Project Row()
    {
        var p = new Project().Run(new AddNode
        {
            Node = new DeviceNode
            {
                Id = "a",
                Name = "desktop",
                X = 0,
                Y = 0,
                Ports = [.. Enumerable.Range(1, 6).Select(i => new Port { Id = $"p{i}", Label = i.ToString() })],
            },
        });
        var a = Box(p, "a");
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "b", Name = "laptop", X = a.Right + 16, Y = 0 } });
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "c", Name = "printer", X = 0, Y = a.Bottom + 16 } });
        var b = Box(p, "b");
        return p.Run(new AddNode { Node = new DeviceNode { Id = "d", Name = "phone", X = b.Right + 16, Y = 0 } });
    }

    private static void NoOverlaps(Project p, params string[] ids)
    {
        foreach (var x in ids)
            foreach (var y in ids.Where(y => string.CompareOrdinal(x, y) < 0))
                Assert.False(Box(p, x).Intersects(Box(p, y)), $"{x} covers {y}");
    }

    [Fact]
    public void A_card_that_grows_pushes_its_new_neighbours_right_and_down_in_one_step()
    {
        var p = Row();
        NoOverlaps(p, "a", "b", "c", "d");
        var cmd = MakeRoom.With(p, new ApplyTemplate { Id = "a", Template = "switch" });   // a port row: wider and taller
        var batch = Assert.IsType<Batch>(cmd);
        Assert.Equal("Change type", batch.Label);
        var after = p.Run(cmd);
        Assert.True(Box(after, "a").W > Box(p, "a").W && Box(after, "a").H > Box(p, "a").H);
        NoOverlaps(after, "a", "b", "c", "d");
        Assert.Equal(0, after.Find("b")!.Y);                                    // sideways for the card beside it
        Assert.InRange(after.Find("b")!.X!.Value, Box(after, "a").Right + MakeRoom.Gap, Box(after, "a").Right + MakeRoom.Gap + 8);   // the gap, on the grid
        Assert.Equal(0, after.Find("c")!.X);                                    // down for the card below it
        Assert.True(after.Find("c")!.Y > p.Find("c")!.Y);
        Assert.True(after.Find("d")!.X > p.Find("d")!.X);                       // and on to what the pushed card hit
        Assert.Equal(p.Find("a")!.X, after.Find("a")!.X);                       // the card itself stays where it is
    }

    [Fact]
    public void Items_dropped_into_a_card_push_the_card_below()
    {
        var p = Row();
        p = Apply(p, new AddNode { Node = new ItemNode { Id = "i1", Parent = "a", Name = "Pi-hole", Type = "APP" } });
        p = Apply(p, new AddNode { Node = new ItemNode { Id = "i2", Parent = "a", Name = "Home Assistant", Type = "DOCKER" } });
        NoOverlaps(p, "a", "b", "c", "d");
    }

    [Fact]
    public void Overlaps_that_were_there_before_and_areas_stay_put()
    {
        var p = Row();
        var a = Box(p, "a");
        p = p.Run(new MoveNode { Id = "c", X = 20, Y = a.Bottom - 20 },                         // already under "a"
            new AddNode { Node = new AreaNode { Id = "rack", Name = "Rack", X = 0, Y = 0, W = a.W + 4, H = a.H + 4 } });
        var after = Apply(p, new ApplyTemplate { Id = "a", Template = "switch" });
        Assert.Equal(p.Find("c")!.Y, after.Find("c")!.Y);
        Assert.Equal((0.0, 0.0), (after.Find("rack")!.X!.Value, after.Find("rack")!.Y!.Value));
        Assert.True(after.Find("b")!.X > p.Find("b")!.X);
    }

    [Fact]
    public void Nothing_moves_when_nothing_grows_into_a_neighbour()
    {
        var p = Row();
        var rename = new SetNodeProps { Id = "c", Props = new System.Text.Json.Nodes.JsonObject { ["model"] = "x" } };
        Assert.Same(rename, MakeRoom.With(p, rename));                          // c has room below it
        var fail = new ApplyTemplate { Id = "a", Template = "nope" };
        Assert.Same(fail, MakeRoom.With(p, fail));                              // a failing command stays as it is
        Assert.Empty(MakeRoom.Moves(p, p.Run(new MoveNode { Id = "d", X = 5000, Y = 0 })));
    }

    [Fact]
    public void A_network_table_that_gets_a_row_pushes_the_legend_below_it()
    {
        var p = new Project().Run(new AddNode { Node = new VlanTableNode { Id = "nets", X = 0, Y = 0 } });
        p = p.Run(new AddNode { Node = new LegendNode { Id = "lg", X = 0, Y = Box(p, "nets").Bottom + 16 } });
        p = Apply(p, new AddVlan { Vlan = new Vlan { Id = "lan", Name = "LAN" } });
        p = Apply(p, new AddVlan { Vlan = new Vlan { Id = "ts", Name = "Tailscale", Overlay = true } });
        NoOverlaps(p, "nets", "lg");
        Assert.InRange(Box(p, "lg").Y, Box(p, "nets").Bottom + MakeRoom.Gap, Box(p, "nets").Bottom + MakeRoom.Gap + 8);   // the gap, on the grid
    }
}
