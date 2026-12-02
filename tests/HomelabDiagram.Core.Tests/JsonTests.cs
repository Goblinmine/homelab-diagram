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
