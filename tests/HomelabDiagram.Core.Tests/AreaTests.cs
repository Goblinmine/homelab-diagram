using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>Areas as places: what is inside a room, a rack or a site follows from where the cards are drawn.</summary>
public class AreaTests
{
    private static readonly RenderOptions Editor = new() { Editor = true };

    /// <summary>A basement with a rack in it (switch and server in the rack, a UPS beside it), a PC outside, and a VPS in a
    /// cloud provider's frame.</summary>
    private static Project Lab() => TestData.Small().Run(
        new AddNode { Node = new AreaNode { Id = "basement", Name = "Basement", X = -40, Y = -80, W = 1400, H = 1000 } },
        new AddNode { Node = new AreaNode { Id = "rack", Name = "Rack 1", X = -20, Y = -40, W = 1200, H = 760, Dashed = false } },
        new AddNode { Node = new DeviceNode { Id = "ups", Role = "ups", Name = "UPS", X = 0, Y = 760 } },
        new AddNode { Node = new AreaNode { Id = "hetzner", Name = "Hetzner", X = 2000, Y = 0, W = 600, H = 400 } },
        new AddNode { Node = new DeviceNode { Id = "vps", Role = "cloud", Name = "vps", X = 2040, Y = 80 } },
        new MoveNode { Id = "pc", X = -900, Y = 300 });

    [Fact]
    public void A_card_is_in_the_innermost_area_around_its_middle_and_areas_nest()
    {
        var p = Lab();
        var map = Areas.Of(p, Editor);
        Assert.Equal("rack", map.AreaOf("sw"));
        Assert.Equal("rack", map.AreaOf("srv"));
        Assert.Equal("basement", map.AreaOf("ups"));
        Assert.Equal("basement", map.AreaOf("rack"));
        Assert.Null(map.AreaOf("basement"));
        Assert.Null(map.AreaOf("pc"));
        Assert.Equal("hetzner", map.AreaOf("vps"));
        Assert.Equal("Basement / Rack 1", map.Location("srv"));
        Assert.Equal(["Basement", "Rack 1"], map.Chain("sw").Select(a => a.Name));
        Assert.Equal(["sw", "srv"], map.Children("rack"));
        Assert.Equal(["rack", "srv", "sw", "ups"], map.Inside("basement").Order(StringComparer.Ordinal));
        // a card whose middle is outside the frame is not in it, even if it overlaps
        var half = p.Run(new MoveNode { Id = "vps", X = 2560, Y = 80 });
        Assert.Null(Areas.Of(half, Editor).AreaOf("vps"));
        // a project without areas has an empty map
        Assert.True(Areas.Of(TestData.Small(), Editor).IsEmpty);
    }

    [Fact]
    public void Dragging_an_area_moves_what_is_inside_in_one_step_and_alt_moves_the_frame_alone()
    {
        var p = Lab();
        var map = Areas.Of(p, Editor);
        var move = Areas.Move(p, map, ["basement"], 100, 50);
        Assert.Equal(["sw", "srv", "basement", "rack", "ups"], move.Commands.Cast<MoveNode>().Select(m => m.Id));
        var h = new History(p);
        h.Dispatch(move);
        var q = h.Current;
        Assert.Equal((600.0, 350.0), (q.Find("srv")!.X!.Value, q.Find("srv")!.Y!.Value));
        Assert.Equal(p.Find("pc")!.X, q.Find("pc")!.X);
        Assert.Equal("Basement / Rack 1", Areas.Of(q, Editor).Location("srv"));
        // one undo puts everything back
        h.Undo();
        Assert.Equal(p.Find("srv")!.X, h.Current.Find("srv")!.X);
        Assert.Equal(p.Find("basement")!.X, h.Current.Find("basement")!.X);

        var alone = Areas.Move(p, map, ["rack"], 0, 2000, withContent: false);
        Assert.Equal(["rack"], alone.Commands.Cast<MoveNode>().Select(m => m.Id));
        // a card selected with its area moves once
        Assert.Equal(5, Areas.Move(p, map, ["basement", "sw"], 8, 0).Commands.Count);
    }

    [Fact]
    public void The_inventory_shows_where_each_card_is_and_items_are_where_their_host_is()
    {
        var p = Lab();
        var rows = Inventory.Rows(p, Areas.Of(p, Editor));
        string Location(string id) => Inventory.Text(rows.Single(r => r.Id == id), "location");
        Assert.Equal("Basement / Rack 1", Location("srv"));
        Assert.Equal("Basement / Rack 1", Location("ct1"));   // an item in the server
        Assert.Equal("Basement", Location("ups"));
        Assert.Equal("Hetzner", Location("vps"));
        Assert.Equal("", Location("pc"));
        Assert.Contains(Inventory.Columns(p), c => c.Key == "location");
        // no areas, no Location column
        Assert.DoesNotContain(Inventory.Columns(TestData.Small()), c => c.Key == "location");
        // sorted by location, the cards outside any area come last
        var sorted = rows.Where(r => r.Location is not null || r.Id == "pc").OrderBy(r => r, Comparer<InventoryRow>.Create((a, b) => Inventory.Compare(a, b, "location"))).ToList();
        Assert.Equal("pc", sorted[^1].Id);
    }

    [Fact]
    public void A_link_over_an_area_is_drawn_on_top_of_it_so_it_takes_the_click()
    {
        // the canvas hit-tests by drawing order: whatever is drawn last under the pointer gets the click
        var p = Lab();
        var layout = new LayoutCache().Build(p, Editor);
        Assert.Equal(["basement", "rack", "hetzner"], layout.Backdrops.Select(n => n.Node.Id));   // bigger areas first
        Assert.DoesNotContain(layout.Cards, n => n.Node is AreaNode);
        Assert.Equal(layout.Nodes.Count, layout.Backdrops.Count() + layout.Cards.Count());

        // the export draws in the same order: the areas, the cable from the switch to the server inside the rack, the cards
        var svg = Export.SvgExporter.Export(p, new Export.ExportOptions { Redacted = false });
        var lastArea = svg.LastIndexOf("class=\"node area\"", StringComparison.Ordinal);
        var cable = svg.IndexOf("data-cable=\"c2\"", StringComparison.Ordinal);
        var firstCard = svg.IndexOf("class=\"node device\"", StringComparison.Ordinal);
        Assert.True(lastArea >= 0 && lastArea < cable && cable < firstCard, "areas, then the cable over them, then the cards");
    }

    [Fact]
    public void Search_finds_cards_by_the_area_they_are_in_when_given_the_map()
    {
        var p = Lab();
        var map = Areas.Of(p, Editor);
        IEnumerable<string?> Terms(Node n) => map.Chain(DiagramLayout.TopLevelOf(p, n.Id)).Select(a => a.Name);
        var hits = Search.Find(p, "rack 1", Terms);
        Assert.Contains("srv", hits);
        Assert.Contains("ct1", hits);
        Assert.DoesNotContain("ups", hits);
        Assert.Equal("Rack 1", Search.Hits(p, "rack", Terms).Single(h => h.Id == "srv").Matched);
    }

    [Fact]
    public void Arrange_everything_keeps_each_areas_content_inside_its_frame_and_frames_apart()
    {
        // two sites: the cards are scattered, overlapping inside their frames
        var p = Lab().Run(
            new AddNode { Node = new AreaNode { Id = "parents", Name = "Parents", X = 3000, Y = 1500, W = 900, H = 700 } },
            new AddNode { Node = new DeviceNode { Id = "p-isp", Role = "isp", Name = "Parents' router", X = 3040, Y = 1560 } },
            new AddNode { Node = new DeviceNode { Id = "p-fw", Role = "firewall", Name = "Parents' firewall", X = 3060, Y = 1580 } },
            new AddNode { Node = new AreaNode { Id = "empty", Name = "Garage", X = 5000, Y = 0, W = 400, H = 300 } });
        var before = Areas.Of(p, Editor);
        var q = p.Run(AutoPlace.ArrangeAll(p));
        var after = Areas.Of(q, Editor);
        // everything stays in the same area
        foreach (var n in p.TopLevel) Assert.Equal(before.AreaOf(n.Id), after.AreaOf(n.Id));
        var ctx = new RenderContext(q, Editor);
        var rect = q.TopLevel.ToDictionary(n => n.Id, n => NodeRenderer.Render(ctx, n).Bounds);
        bool Within(Rect inner, Rect outer) => inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
        foreach (var n in q.TopLevel)
            if (after.AreaOf(n.Id) is { } a) Assert.True(Within(rect[n.Id], rect[a]), $"{n.Id} sticks out of {a}");
        // no two cards overlap, no two areas overlap unless one holds the other, cards outside areas are outside every frame
        var cards = q.TopLevel.Where(n => n is not AreaNode).ToList();
        for (var i = 0; i < cards.Count; i++)
            for (var j = i + 1; j < cards.Count; j++)
                Assert.False(rect[cards[i].Id].Intersects(rect[cards[j].Id]), $"{cards[i].Id} overlaps {cards[j].Id}");
        var frames = q.TopLevel.OfType<AreaNode>().ToList();
        for (var i = 0; i < frames.Count; i++)
            for (var j = i + 1; j < frames.Count; j++)
            {
                var (a, b) = (frames[i].Id, frames[j].Id);
                if (after.Chain(a).Any(x => x.Id == b) || after.Chain(b).Any(x => x.Id == a)) continue;
                Assert.False(rect[a].Intersects(rect[b]), $"{a} overlaps {b}");
            }
        foreach (var n in cards.Where(n => after.AreaOf(n.Id) is null))
            Assert.All(frames, f => Assert.False(rect[n.Id].Intersects(rect[f.Id]), $"{n.Id} overlaps {f.Id}"));
        // inside a site the tiers still hold: the ISP box above the firewall
        Assert.True(q.Find("p-isp")!.Y < q.Find("p-fw")!.Y);
        // an empty area keeps its size
        Assert.Equal((400.0, 300.0), (((AreaNode)q.Find("empty")!).W!.Value, ((AreaNode)q.Find("empty")!).H));
        // arranging again changes nothing
        Assert.Equal(ProjectJson.Serialize(q), ProjectJson.Serialize(q.Run(AutoPlace.ArrangeAll(q))));
    }

    [Fact]
    public void A_card_that_grows_in_an_area_pushes_within_it_the_frame_grows_and_the_area_moves_others_as_a_whole()
    {
        var p = new Project().Run(new AddNode
        {
            Node = new DeviceNode { Id = "a", Name = "desktop", X = 40, Y = 80, Ports = [.. Enumerable.Range(1, 6).Select(i => new Port { Id = $"p{i}" })] },
        });
        var a = Box(p, "a");
        p = p.Run(new AddNode { Node = new DeviceNode { Id = "b", Name = "laptop", X = a.Right + 16, Y = 80 } });
        var b = Box(p, "b");
        p = p.Run(
            new AddNode { Node = new AreaNode { Id = "home", Name = "Home", X = 0, Y = 0, W = b.Right + 40, H = a.Bottom + 40 } },
            new AddNode { Node = new AreaNode { Id = "parents", Name = "Parents", X = b.Right + 80, Y = 0, W = 480, H = 320 } },
            new AddNode { Node = new DeviceNode { Id = "c", Name = "router", X = b.Right + 120, Y = 80 } });
        var before = Areas.Of(p, Editor);
        Assert.Equal(("home", "home", "parents"), (before.AreaOf("a"), before.AreaOf("b"), before.AreaOf("c")));

        var after = p.Run(MakeRoom.With(p, new ApplyTemplate { Id = "a", Template = "switch" }, Editor));   // wider and taller
        var map = Areas.Of(after, Editor);
        Assert.Equal(("home", "home", "parents"), (map.AreaOf("a"), map.AreaOf("b"), map.AreaOf("c")));
        foreach (var (card, area) in new[] { ("a", "home"), ("b", "home"), ("c", "parents") })
            Assert.True(Holds(Box(after, area), Box(after, card)), $"{card} sticks out of {area}");
        Assert.False(Box(after, "a").Intersects(Box(after, "b")));
        Assert.False(Box(after, "home").Intersects(Box(after, "parents")));
        // the other site moved with its router, by the same distance
        var moved = after.Find("parents")!.X - p.Find("parents")!.X;
        Assert.True(moved > 0);
        Assert.Equal(moved, after.Find("c")!.X - p.Find("c")!.X);
        Assert.Equal(p.Find("home")!.X, after.Find("home")!.X);
    }

    private static Rect Box(Project q, string id) => NodeRenderer.Render(new RenderContext(q, Editor), q.Find(id)!).Bounds;

    private static bool Holds(Rect frame, Rect r) => r.X >= frame.X && r.Y >= frame.Y && r.Right <= frame.Right && r.Bottom <= frame.Bottom;

    /// <summary>A narrow rack with a desktop right beside it, and a NAS (wider than the rack: Docker in two columns) further down.</summary>
    private static Project RackAndNas() => new Project().Run(
        new AddNode { Node = new AreaNode { Id = "rack", Name = "Rack", X = 0, Y = 0, W = 480, H = 720, Dashed = false } },
        new AddNode { Node = new DeviceNode { Id = "pc", Name = "desktop", X = 560, Y = 80 } },
        new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "vault", X = 0, Y = 1600 } },
        new AddNode { Node = new ZoneNode { Id = "docker", Parent = "nas", Name = "Docker", Columns = 2 } },
        new AddNode { Node = new ItemNode { Id = "immich", Parent = "docker", Type = "DOCKER", Name = "immich", Column = 0 } },
        new AddNode { Node = new ItemNode { Id = "paperless", Parent = "docker", Type = "DOCKER", Name = "paperless", Column = 1 } });

    [Fact]
    public void A_card_dropped_into_a_small_area_grows_the_frame_to_hold_it_and_pushes_what_is_beside_it_in_one_step()
    {
        var p = RackAndNas();
        Assert.True(Box(p, "nas").W > 480 - 2 * Areas.Pad, $"{Box(p, "nas")}");
        var drop = MakeRoom.With(p, new Batch { Commands = [new MoveNode { Id = "nas", X = 40, Y = 80 }], Name = "Move" }, Editor);
        Assert.Equal("Move", drop.Label);
        var after = p.Run(drop);

        Assert.Equal("rack", Areas.Of(after, Editor).AreaOf("nas"));
        var (rack, nas) = (Box(after, "rack"), Box(after, "nas"));
        Assert.True(Holds(rack, nas), "the NAS sticks out of the rack");
        Assert.InRange(rack.Right - nas.Right, Areas.Pad, Areas.Pad + 8);   // room to spare, on the grid
        Assert.Equal((40, 80), (after.Find("nas")!.X, after.Find("nas")!.Y));   // where it was dropped
        // the desktop beside the rack made room, and stays outside it
        Assert.False(rack.Intersects(Box(after, "pc")));
        Assert.Null(Areas.Of(after, Editor).AreaOf("pc"));
    }

    [Fact]
    public void A_card_dropped_over_an_areas_top_or_left_edge_goes_inside_below_the_name()
    {
        var p = RackAndNas().Run(new SetNodeProps { Id = "rack", Props = new() { ["w"] = 1200 } }, new MoveNode { Id = "pc", X = 1400, Y = 80 });
        var after = p.Run(MakeRoom.With(p, new MoveNode { Id = "nas", X = -120, Y = -40 }, Editor));
        Assert.Equal((Areas.Pad, Areas.Head), (after.Find("nas")!.X!.Value, after.Find("nas")!.Y!.Value));
        Assert.True(Holds(Box(after, "rack"), Box(after, "nas")));
    }

    [Fact]
    public void Moving_a_card_outside_the_areas_or_an_area_with_its_content_changes_no_frame()
    {
        var p = RackAndNas();
        var outside = new MoveNode { Id = "nas", X = 1200, Y = 1600 };
        Assert.Same(outside, MakeRoom.With(p, outside, Editor));
        // a card that sticks out of an area moved together with it: the frame stays as it is
        p = p.Run(new MoveNode { Id = "nas", X = 40, Y = 80 });
        var both = Areas.Move(p, Areas.Of(p, Editor), ["rack"], 0, 400);
        Assert.Same(both, MakeRoom.With(p, both, Editor));
    }

    [Fact]
    public void A_palette_click_puts_a_new_card_outside_every_area_and_a_new_area_off_the_cards()
    {
        var p = TestData.Small();
        var ws = TemplateSet.BuiltIn.Find("workstation")!.Create();
        var free = AutoPlace.SpotFor(p, ws, new Pt(0, 0));
        // a rack right where the workstation would have gone
        p = p.Run(new AddNode { Node = new AreaNode { Id = "rack", Name = "Rack", X = free.X - 40, Y = free.Y - 40, W = 640, H = 960, Dashed = false } });
        var spot = AutoPlace.SpotFor(p, ws, new Pt(0, 0));
        var placed = p.Run(new AddNode { Node = ws with { Id = "ws", X = spot.X, Y = spot.Y } });
        Assert.Null(Areas.Of(placed, Editor).AreaOf("ws"));
        Assert.False(Box(placed, "rack").Intersects(Box(placed, "ws")));

        var room = TemplateSet.BuiltIn.Find("room")!.Create();
        var at = AutoPlace.SpotFor(placed, room, new Pt(Box(placed, "pc").Cx, Box(placed, "pc").Cy));
        var withRoom = placed.Run(new AddNode { Node = room with { Id = "room", X = at.X, Y = at.Y } });
        Assert.Empty(Areas.Of(withRoom, Editor).Inside("room"));
    }

    [Fact]
    public void A_palette_click_with_an_area_selected_puts_the_card_into_it_and_the_frame_grows_when_it_is_full()
    {
        var p = RackAndNas();
        var server = TemplateSet.BuiltIn.Find("server")!.Create();   // wider than the rack
        string Add(ref Project q)
        {
            var add = AutoPlace.AddInto(q, server, "rack");
            Assert.Equal("Add", add.Label);
            var r = MakeRoom.With(q, add, Editor).Apply(q);
            Assert.True(r.Ok, r.Error);
            q = r.Project!;
            return r.Created[0];
        }

        var first = Add(ref p);
        Assert.Equal((Areas.Pad, Areas.Head), (p.Find(first)!.X!.Value, p.Find(first)!.Y!.Value));
        var second = Add(ref p);
        var map = Areas.Of(p, Editor);
        Assert.Equal(("rack", "rack"), (map.AreaOf(first), map.AreaOf(second)));
        var rack = Box(p, "rack");
        Assert.True(Holds(rack, Box(p, first)) && Holds(rack, Box(p, second)), "a server sticks out of the rack");
        Assert.True(Box(p, second).Y >= Box(p, first).Bottom);
        // the desktop beside the rack made room
        Assert.False(rack.Intersects(Box(p, "pc")));
        Assert.Null(map.AreaOf("pc"));
    }

    [Fact]
    public void Area_templates_are_places_with_their_own_names_and_borders()
    {
        var places = TemplateSet.BuiltIn.All.Where(t => t.Group == "Places" && t.InPalette).ToList();
        Assert.Equal(["Room", "Rack", "Site", "Cloud provider"], places.Select(t => t.Name));
        Assert.All(places, t => Assert.IsType<AreaNode>(t.Create()));
        Assert.False(((AreaNode)TemplateSet.BuiltIn.Find("rack")!.Create()).Dashed);
        Assert.True(((AreaNode)TemplateSet.BuiltIn.Find("site")!.Create()).Dashed);
        // a new rack holds a new server card
        var server = NodeRenderer.Render(new RenderContext(new Project(), Editor), TemplateSet.BuiltIn.Find("server")!.Create() with { Id = "s" });
        Assert.True(((AreaNode)TemplateSet.BuiltIn.Find("rack")!.Create()).W >= server.Width + 2 * Areas.Pad);
        // "Add area here" keeps its plain area
        Assert.Equal("Area", ((AreaNode)TemplateSet.BuiltIn.Find("area")!.Create()).Name);
    }

    [Theory]
    [InlineData("Rack", false, "Rack")]
    [InlineData("Rack 2", false, "Rack")]
    [InlineData("Shelf", false, "Rack")]
    [InlineData("Room", true, "Room")]
    [InlineData("room: basement", true, "Room")]
    [InlineData("Site parents", true, "Site")]
    [InlineData("Cloud provider", true, "Cloud provider")]
    [InlineData("Hetzner", true, "Area")]
    [InlineData("Roomba dock", true, "Area")]
    public void An_area_is_called_the_place_it_was_made_as_where_its_name_or_border_tells(string name, bool dashed, string kind) =>
        Assert.Equal(kind, TemplateSet.BuiltIn.KindName(new AreaNode { Id = "a", Name = name, Dashed = dashed }));

    [Fact]
    public void A_rack_drawn_inside_a_room_stays_on_top_of_it_whatever_the_file_order()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new AreaNode { Id = "rack", Name = "Rack", X = 0, Y = 0, W = 400, H = 600 } },
            new AddNode { Node = new AreaNode { Id = "room", Name = "Room", X = -100, Y = -100, W = 1600, H = 1200 } });
        var order = new LayoutCache().Build(p, Editor).Nodes.Keys.ToList();
        Assert.True(order.IndexOf("room") < order.IndexOf("rack"));
        Assert.True(order.IndexOf("rack") < order.IndexOf("sw"));
    }
}
