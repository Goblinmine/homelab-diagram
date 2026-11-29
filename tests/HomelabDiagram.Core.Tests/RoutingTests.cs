using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class RoutingTests
{
    private static DiagramLayout ExampleLayout() =>
        new LayoutCache().Build(AutoPlace.Apply(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")))),
            new RenderOptions());

    [Fact]
    public void Example_cables_do_not_run_through_other_cards()
    {
        var layout = ExampleLayout();
        var hits = new List<string>();
        foreach (var c in layout.Cables)
        {
            var ends = new[] { c.Cable.A.Node, c.Cable.B.Node };
            foreach (var n in layout.Nodes.Values.Where(n => !ends.Contains(n.Node.Id) && n.Node is not AreaNode))
            {
                var r = n.Bounds;
                for (var i = 0; i < c.Points.Count - 1; i++)
                {
                    var (p, q) = (c.Points[i], c.Points[i + 1]);
                    var hit = Math.Abs(p.Y - q.Y) < 0.01
                        ? p.Y > r.Y && p.Y < r.Bottom && Math.Max(p.X, q.X) > r.X && Math.Min(p.X, q.X) < r.Right
                        : p.X > r.X && p.X < r.Right && Math.Max(p.Y, q.Y) > r.Y && Math.Min(p.Y, q.Y) < r.Bottom;
                    if (hit) hits.Add($"{c.Cable.Id} through {n.Node.Id}");
                }
            }
        }
        Assert.True(hits.Count == 0, string.Join("\n", hits.Distinct()));
    }

    [Fact]
    public void Routes_are_orthogonal_and_end_at_their_ports()
    {
        foreach (var c in ExampleLayout().Cables)
        {
            for (var i = 0; i < c.Points.Count - 1; i++)
                Assert.True(Math.Abs(c.Points[i].X - c.Points[i + 1].X) < 0.01 || Math.Abs(c.Points[i].Y - c.Points[i + 1].Y) < 0.01, c.Cable.Id);
            Assert.Equal(c.A.Point, c.Points[0]);
            Assert.Equal(c.B.Point, c.Points[^1]);
        }
    }

    [Fact]
    public void Manual_waypoints_are_kept()
    {
        var p = TestData.Small().Run(new HomelabDiagram.Core.Commands.SetCableWaypoints { Id = "c1", Waypoints = [new Pt(0, 240)] });
        var layout = new LayoutCache().Build(p, new RenderOptions());
        Assert.Contains(layout.Cables.Single(c => c.Cable.Id == "c1").Points, q => Math.Abs(q.Y - 240) < 0.01);
    }
}
