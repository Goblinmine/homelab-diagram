using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class JsonTests
{
    [Fact]
    public void Project_round_trips()
    {
        var p = TestData.Small().Run(new AddIcon { Name = "x", Svg = "<svg/>" },
            new SetLinkRoute { Id = "c1", Waypoints = [new Pt(3, 4)] });
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"kind\": \"device\"", json);
        Assert.Contains("\"kind\": \"cable\"", json);
        Assert.Contains("\"links\": [", json);
        Assert.DoesNotContain("\"cables\"", json);
        var back = ProjectJson.Deserialize(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
        Assert.IsType<ItemNode>(back.Find("ct1"));
        Assert.Contains("\"kind\": \"item\"", json);
        Assert.Contains("\"ref\": \"149\"", json);
    }

    [Fact]
    public void An_uploaded_image_icon_survives_save_and_open()
    {
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 4 4\"><image width=\"4\" height=\"4\" " +
            "href=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==\"/></svg>";
        var p = TestData.Small().Run(new AddIcon { Name = "custom-my-nas", Svg = svg },
            new SetNodeProps { Id = "srv", Props = new JsonObject { ["icons"] = new JsonArray("custom-my-nas") } });
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        Assert.Equal(svg, back.Icons["custom-my-nas"]);
        Assert.Equal(["custom-my-nas"], back.Find<DeviceNode>("srv")!.Icons);
    }

    [Fact]
    public void A_powerline_link_and_its_hidden_layer_survive_save_and_open()
    {
        var p = TestData.Small().Run(
            new Connect { Link = new Link { Id = "plc", Kind = LinkKind.Powerline, A = new("pc"), B = new("srv"), Label = "600 Mbit/s", Vlan = "10" } },
            new SetLayers { Hidden = [LinkKind.Powerline] });
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"kind\": \"powerline\"", json);
        var back = ProjectJson.Deserialize(json);
        Assert.Equal((LinkKind.Powerline, "600 Mbit/s", "10"), (back.FindLink("plc")!.Kind, back.FindLink("plc")!.Label, back.FindLink("plc")!.Vlan));
        Assert.Equal([LinkKind.Powerline], back.HiddenLayers!);
        Assert.Equal(json, ProjectJson.Serialize(back));
        // only between devices
        Assert.Contains("powerline runs between devices", TestData.Small().Fails(
            new Connect { Link = new Link { Id = "x", Kind = LinkKind.Powerline, A = new("pc"), B = new("ct1") } }));
    }

    [Fact]
    public void A_label_moved_along_its_link_is_saved_and_files_without_it_still_open()
    {
        var p = TestData.Small().Run(new MoveLinkLabel { Id = "c1", At = 0.25 });
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"labelAt\": 0.25", json);
        Assert.Equal(0.25, ProjectJson.Deserialize(json).FindLink("c1")!.LabelAt);

        // a file from before: no labelAt anywhere, so every label is placed automatically
        var old = ProjectJson.Deserialize(ProjectJson.Serialize(TestData.Small()));
        Assert.All(old.Links, l => Assert.Null(l.LabelAt));
        Assert.DoesNotContain("labelAt", ProjectJson.Serialize(old));
        Assert.Null(p.Run(new MoveLinkLabel { Id = "c1" }).FindLink("c1")!.LabelAt);
    }

    [Fact]
    public void A_pools_disks_and_use_are_saved_and_other_items_write_none()
    {
        var props = System.Text.Json.Nodes.JsonNode.Parse("""
            {"type": "POOL", "pool": {"usedPercent": 48.5, "warnPercent": 40, "free": "44.2 TiB", "usable": "85.6 TiB", "layout": "7 HDD + 2 SSD", "vdevs": [
              {"role": "data", "layout": "RAIDZ1", "disk": "hdd", "count": 7, "model": "Seagate Exos 16 TB"},
              {"role": "special", "layout": "mirror", "disk": "ssd", "count": 2, "note": "metadata"},
              {"disk": "nvme"}]}}
            """)!.AsObject();
        var p = TestData.Small().Run(new SetNodeProps { Id = "ct1", Props = props });
        var json = ProjectJson.Serialize(p);
        var back = ProjectJson.Deserialize(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
        var pool = back.Find<ItemNode>("ct1")!.Pool!;
        Assert.Equal((48.5, 40.0, "44.2 TiB", "85.6 TiB", "7 HDD + 2 SSD"), (pool.UsedPercent, pool.WarnPercent, pool.Free, pool.Usable, pool.Layout));
        Assert.Equal(
            [
                new PoolVdev { Role = "data", Layout = "RAIDZ1", Disk = DiskKind.Hdd, Count = 7, Model = "Seagate Exos 16 TB" },
                new PoolVdev { Role = "special", Layout = "mirror", Disk = DiskKind.Ssd, Count = 2, Note = "metadata" },
                new PoolVdev { Disk = DiskKind.Nvme, Count = 1 },
            ],
            pool.Vdevs);

        Assert.DoesNotContain("\"pool\"", ProjectJson.Serialize(TestData.Small()));
        // nonsense is refused, the pool stays as it was
        Assert.False(new SetNodeProps { Id = "ct1", Props = new() { ["pool"] = new System.Text.Json.Nodes.JsonObject { ["usedPercent"] = 120 } } }.Apply(p).Ok);
        Assert.False(new SetNodeProps { Id = "ct1", Props = new() { ["pool"] = System.Text.Json.Nodes.JsonNode.Parse("""{"vdevs": [{"count": 0}]}""") } }.Apply(p).Ok);
    }

    [Fact]
    public void Service_columns_are_saved_and_files_without_them_still_open()
    {
        var p = TestData.Small().Run(new SetNodeProps { Id = "srv", Props = new() { ["serviceColumns"] = 1 } });
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"serviceColumns\": 1", json);
        Assert.Equal(1, ProjectJson.Deserialize(json).Find<DeviceNode>("srv")!.ServiceColumns);

        Assert.DoesNotContain("serviceColumns", ProjectJson.Serialize(TestData.Small()));
        Assert.Null(p.Run(new SetNodeProps { Id = "srv", Props = new() { ["serviceColumns"] = null } }).Find<DeviceNode>("srv")!.ServiceColumns);
        // 1–4 only; the device stays as it was
        Assert.False(new SetNodeProps { Id = "srv", Props = new() { ["serviceColumns"] = 0 } }.Apply(p).Ok);
        Assert.False(new SetNodeProps { Id = "srv", Props = new() { ["serviceColumns"] = 5 } }.Apply(p).Ok);
    }

    [Fact]
    public void Commands_round_trip()
    {
        var c = new Batch { Commands = [new MoveNode { Id = "pc", X = 1, Y = 2 }, new Connect { Link = new Link { Id = "", A = new("a", "1"), B = new("b", "2") } }] };
        var json = ProjectJson.Serialize(c);
        Assert.Contains("\"op\": \"batch\"", json);
        var back = ProjectJson.DeserializeCommand(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
    }

    [Fact]
    public void Newer_schema_is_rejected()
    {
        var ex = Assert.ThrowsAny<Exception>(() => ProjectJson.Deserialize("{\"schemaVersion\": 99}"));
        Assert.Contains("newer version", ex.Message);
    }

    [Theory]
    [InlineData("""{"vlans":[{"id":"lan","name":"LAN"},{"id":"lan","name":"LAN2"}]}""", "two networks share the key “lan”")]
    [InlineData("""{"schemaVersion":3,"links":[{"id":"l","kind":"cable","a":{"node":"x"},"b":{"node":"y"}},{"id":"l","kind":"cable","a":{"node":"x"},"b":{"node":"z"}}]}""", "two links share the key “l”")]
    [InlineData("""{"schemaVersion":3,"nodes":[{"kind":"item","id":"a","name":"A","type":"VM","parent":"a"}]}""", "cards can't be inside each other: a → a")]
    // the second card is inside the first, or itself
    [InlineData("""{"schemaVersion":3,"nodes":[{"kind":"device","id":"nas","name":"NAS"},{"kind":"item","id":"nas","name":"nas","type":"VM","parent":"nas"}]}""", "Two cards share the key “nas”")]
    [InlineData("""{"schemaVersion":3,"nodes":[{"kind":"device","id":"a","name":"A","x":40,"y":40},{"kind":"device","id":"a","name":"B","x":600,"y":40}]}""", "Two cards share the key “a”")]
    // c is only on the way into the circle, so it isn't named
    [InlineData("""{"schemaVersion":3,"nodes":[{"kind":"item","id":"c","name":"C","type":"VM","parent":"a"},{"kind":"item","id":"a","name":"A","type":"VM","ip":".5","parent":"b"},{"kind":"item","id":"b","name":"B","type":"APP","parent":"a"}]}""", "cards can't be inside each other: a → b → a")]
    public void A_file_the_editor_cannot_draw_is_refused_and_says_why(string json, string why) =>
        Assert.Equal(why, Assert.Throws<ProjectFileException>(() => ProjectJson.Deserialize(json)).Message);

    [Fact]
    public void Nested_cards_and_a_parent_that_is_missing_still_open()
    {
        var p = ProjectJson.Deserialize("""
            {"schemaVersion":3,"nodes":[{"kind":"item","id":"app","name":"App","type":"APP","parent":"vm"},{"kind":"item","id":"vm","name":"VM","type":"VM","parent":"d"},
              {"kind":"device","id":"d","name":"host"},{"kind":"item","id":"lost","name":"Lost","type":"VM","parent":"gone"}]}
            """);
        Assert.Equal(4, p.Nodes.Count);
    }
}

public class MetaTests
{
    [Fact]
    public void Old_watermark_and_date_become_labels()
    {
        var p = ProjectJson.Deserialize("""{"meta":{"title":"T","watermark":"u/x","date":"May"}}""");
        Assert.Equal(["u/x", "May"], p.Meta.Labels);
        var json = ProjectJson.Serialize(p);
        Assert.DoesNotContain("watermark", json);
        Assert.DoesNotContain("\"date\"", json);
    }
}

public class MigrationTests
{
    [Fact]
    public void Files_without_a_version_are_version_1()
    {
        var p = ProjectJson.Deserialize("""{"meta":{"title":"Old"}}""");
        Assert.Equal("Old", p.Meta.Title);
        Assert.Equal(Project.CurrentSchemaVersion, p.SchemaVersion);
    }

    [Fact]
    public void Steps_run_in_order_up_to_the_target()
    {
        var steps = new Dictionary<int, Func<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>>
        {
            [1] = o => { o["meta"]!["title"] = (string)o["meta"]!["name"]!; ((System.Text.Json.Nodes.JsonObject)o["meta"]!).Remove("name"); return o; },
            [2] = o => { o["meta"]!["title"] = (string)o["meta"]!["title"]! + "!"; return o; },
        };
        var raw = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""{"schemaVersion":1,"meta":{"name":"Lab"}}""")!;
        var up = ProjectMigrations.Upgrade(raw, target: 3, steps);
        Assert.Equal(3, (int)up["schemaVersion"]!);
        Assert.Equal("Lab!", (string)up["meta"]!["title"]!);
    }

    [Fact]
    public void Missing_step_and_newer_files_are_clear_errors()
    {
        var raw = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""{"schemaVersion":1}""")!;
        Assert.Contains("No converter", Assert.ThrowsAny<Exception>(() => ProjectMigrations.Upgrade(raw, target: 2, steps: new Dictionary<int, Func<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>>())).Message);
        Assert.Contains("newer version", Assert.ThrowsAny<Exception>(() => ProjectJson.Deserialize("""{"schemaVersion":99}""")).Message);
    }
}
