using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class ClipboardTests
{
    [Fact]
    public void Duplicate_a_device_with_everything_inside_and_the_cables_between()
    {
        var p = TestData.Small();
        var clip = ClipboardOps.Copy(p, ["srv", "pc", "ct1"]);   // ct1 is inside srv: copied once
        Assert.Equal(["pc", "srv"], clip.Roots);
        Assert.Empty(clip.Cables);   // c1/c2 go to the switch, which isn't copied
        var (cmd, roots) = ClipboardOps.Paste(p, clip);
        var q = p.Run(cmd);
        Assert.Equal(2, roots.Count);
        var srv2 = q.Find(roots[1])!;
        Assert.Equal(p.Find("srv")!.X + 32, srv2.X);
        Assert.Equal(p.Descendants("srv").Count(), q.Descendants(srv2.Id).Count());
        Assert.All(q.Descendants(srv2.Id), d => Assert.NotEqual(d.Id, p.Find(d.Id)?.Id ?? "-"));   // all new ids
    }

    [Fact]
    public void Cables_between_copied_nodes_are_copied()
    {
        var p = TestData.Small();
        var (cmd, roots) = ClipboardOps.Paste(p, ClipboardOps.Copy(p, ["sw", "pc"]));
        var q = p.Run(cmd);
        var c = q.Cables.Single(x => x.A.Node == roots[0] || x.B.Node == roots[0] && x.Id != "c1");
        Assert.Contains(c.A.Node, roots);
        Assert.Contains(c.B.Node, roots);
        Assert.Equal(p.Cables.Count + 1, q.Cables.Count);
    }

    [Fact]
    public void Chips_paste_into_the_selected_container()
    {
        var p = TestData.Small().Run(new AddNode { Node = new GroupNode { Id = "g2", Parent = "dmz", Name = "Other" } });
        var (cmd, roots) = ClipboardOps.Paste(p, ClipboardOps.Copy(p, ["ct1"]), target: "g2");
        var q = p.Run(cmd);
        Assert.Equal("g2", q.Find(roots[0])!.Parent);
        // target is a chip: paste next to it, into its group
        var (cmd2, roots2) = ClipboardOps.Paste(q, ClipboardOps.Copy(q, ["ct2"]), target: "ct1");
        Assert.Equal("g1", q.Run(cmd2).Find(roots2[0])!.Parent);
    }

    [Fact]
    public void Clip_round_trips_as_text()
    {
        var p = TestData.Small();
        var text = ClipboardOps.ToJson(ClipboardOps.Copy(p, ["srv"]));
        var clip = ClipboardOps.FromJson(text);
        Assert.NotNull(clip);
        Assert.Equal(["srv"], clip!.Roots);
        Assert.Null(ClipboardOps.FromJson("hello"));
    }
}
