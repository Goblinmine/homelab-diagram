using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class UnknownSpeedTests
{
    [Fact]
    public void A_cable_without_a_speed_has_no_tag_and_no_legend_row()
    {
        var p = TestData.Small();
        p = p with { Links = [.. p.Links.Select(c => c.Id == "c1" ? c with { Speed = "" } : c)] };
        Assert.Equal(["10G"], LegendInfo.Of(p).Speeds);
        p = p with { Links = [.. p.Links.Where(c => c.Id == "c1")] };
        Assert.DoesNotContain("speed", LegendInfo.Of(p).Used);
        Assert.Equal("", ProjectJson.Deserialize(ProjectJson.Serialize(p)).Links[0].Speed); // stays empty, not 1G
    }
}
