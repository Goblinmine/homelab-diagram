using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class JsonTests
{
    [Fact]
    public void Project_round_trips()
    {
        var p = TestData.Small().Run(new AddIcon { Name = "x", Svg = "<svg/>" },
            new SetCableWaypoints { Id = "c1", Waypoints = [new Pt(3, 4)] });
        var json = ProjectJson.Serialize(p);
        Assert.Contains("\"kind\": \"device\"", json);
        Assert.Contains("\"style\": \"physical\"", json);
        var back = ProjectJson.Deserialize(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
        Assert.IsType<GuestNode>(back.Find("ct1"));
    }

    [Fact]
    public void Commands_round_trip()
    {
        var c = new Batch { Commands = [new MoveNode { Id = "pc", X = 1, Y = 2 }, new Connect { Cable = new Cable { Id = "", A = new("a", "1"), B = new("b", "2") } }] };
        var json = ProjectJson.Serialize(c);
        Assert.Contains("\"op\": \"batch\"", json);
        var back = ProjectJson.DeserializeCommand(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
    }

    [Fact]
    public void Newer_schema_is_rejected()
    {
        var ex = Assert.ThrowsAny<Exception>(() => ProjectJson.Deserialize("{\"schemaVersion\": 99}"));
        Assert.Contains("schema version", ex.Message);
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
