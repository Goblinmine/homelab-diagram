using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>Dragging in the outline: before / after a sibling or into a container, as one undo step.</summary>
public class TreeMoveTests
{
    private static Project Example() =>
        AutoPlace.Apply(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json"))));

    private static IEnumerable<string> Kids(Project p, string id) => p.Children(id).Select(n => n.Id);

    [Fact]
    public void A_container_moves_to_another_group_and_undo_restores_it()
    {
        var start = Example();
        var h = new History(start);
        var cmd = TreeMove.For(start, "ct-212", "ct-221", DropPosition.After)!;
        Assert.True(h.Dispatch(cmd).Ok);
        Assert.Equal(["ct-210", "ct-211", "ct-213"], Kids(h.Current, "grp-media"));
        Assert.Equal(["ct-220", "ct-221", "ct-212", "ct-222", "ct-223"], Kids(h.Current, "grp-cloud"));
        h.Undo();
        Assert.Same(start, h.Current);
    }

    [Fact]
    public void Before_after_and_into()
    {
        var p = Example();
        Assert.Equal(["ct-211", "ct-212", "ct-210", "ct-213"],
            Kids(p.Run(TreeMove.For(p, "ct-210", "ct-212", DropPosition.After)!), "grp-media"));
        Assert.Equal(["ct-213", "ct-210", "ct-211", "ct-212"],
            Kids(p.Run(TreeMove.For(p, "ct-213", "ct-210", DropPosition.Before)!), "grp-media"));
        Assert.Equal(["ct-230", "ct-231", "ct-201"],
            Kids(p.Run(TreeMove.For(p, "ct-201", "grp-dev", DropPosition.Into)!), "grp-dev"));
        // a chip straight into the server card, and a group out of one column into another
        Assert.Contains("ct-200", Kids(p.Run(TreeMove.For(p, "ct-200", "hydra", DropPosition.Into)!), "hydra"));
        var moved = p.Run(TreeMove.For(p, "grp-mon", "grp-cloud", DropPosition.Before)!);
        Assert.Equal(2, moved.Find<GroupNode>("grp-mon")!.Column);
    }

    [Fact]
    public void Drops_that_break_the_nesting_rules_or_change_nothing_give_no_command()
    {
        var p = Example();
        Assert.Null(TreeMove.For(p, "apps", "grp-dev", DropPosition.Into));        // a group can't hold a zone
        Assert.Null(TreeMove.For(p, "grp-edge", "ct-201", DropPosition.Into));     // a chip holds no group
        Assert.Null(TreeMove.For(p, "apps", "grp-edge", DropPosition.After));      // into its own subtree
        Assert.Null(TreeMove.For(p, "ct-201", "nas", DropPosition.Before));        // top level takes no chips
        Assert.Null(TreeMove.For(p, "ct-201", "ct-201", DropPosition.After));
        Assert.Null(TreeMove.For(p, "ct-201", "ct-202", DropPosition.Before));     // already there
        Assert.Null(TreeMove.For(p, "ct-201", "missing", DropPosition.Before));
        Assert.Equal(["zone", "item"], TreeMove.ChildKinds("device"));
        Assert.Equal(["item"], TreeMove.ChildKinds("item"));   // one level deep: see Command.CanHold
    }

    [Fact]
    public void Move_to_lists_every_container_that_takes_the_node_and_moves_it_there()
    {
        var p = Example();
        var targets = TreeMove.Targets(p, "ct-201");
        Assert.Contains("nas", targets);                // any device takes items, not only servers
        Assert.Contains("switch", targets);
        Assert.Contains("apps", targets);               // the zone it is in
        Assert.Contains("grp-edge", targets);           // and its groups
        Assert.DoesNotContain("internet", targets);
        Assert.True(targets.ToList().IndexOf("hydra") < targets.ToList().IndexOf("apps"));   // a device, then what is inside it

        var zoneTargets = TreeMove.Targets(p, "apps");
        Assert.Contains("nas", zoneTargets);
        Assert.DoesNotContain("apps", zoneTargets);      // not into itself
        Assert.DoesNotContain("grp-edge", zoneTargets);  // groups take no zones
        Assert.Empty(TreeMove.Targets(p, "nas"));        // top-level cards are dragged, not moved into something

        var parent = p.Find("ct-201")!.Parent!;
        Assert.Null(TreeMove.MoveTo(p, "ct-201", parent));   // already there
        Assert.Null(TreeMove.MoveTo(p, "ct-201", "internet"));
        var moved = p.Run(TreeMove.MoveTo(p, "ct-201", "nas")!);
        Assert.Equal("nas", moved.Find("ct-201")!.Parent);
        Assert.Equal(p.Find<ItemNode>("ct-201")! with { Parent = "nas" }, moved.Find<ItemNode>("ct-201"));
    }
}
