using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class ArrangeTests
{
    [Fact]
    public void Arrange_all_repositions_every_top_level_node()
    {
        var p = TestData.Small().Run(new MoveNode { Id = "pc", X = 5000, Y = 5000 });
        var q = p.Run(AutoPlace.ArrangeAll(p));
        Assert.True(q.Find("pc")!.Y < 5000);
        Assert.All(q.TopLevel, n => Assert.NotNull(n.X));
        Assert.True(q.Find("sw")!.Y < q.Find("pc")!.Y);   // switch tier above devices
    }
}
