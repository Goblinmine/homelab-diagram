using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class HistoryTests
{
    [Fact]
    public void Undo_redo_restore_exact_snapshots()
    {
        var start = TestData.Small();
        var h = new History(start);
        h.Dispatch(new MoveNode { Id = "pc", X = 50, Y = 60 });
        var moved = h.Current;
        h.Dispatch(new RemoveNode { Id = "srv" });
        h.Undo();
        Assert.Same(moved, h.Current);
        h.Undo();
        Assert.Same(start, h.Current);
        Assert.False(h.CanUndo);
        h.Redo();
        Assert.Same(moved, h.Current);
        h.Dispatch(new MoveNode { Id = "pc", X = 1, Y = 1 });
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void Failed_command_leaves_history_untouched()
    {
        var h = new History(TestData.Small());
        var r = h.Dispatch(new RemoveNode { Id = "nope" });
        Assert.False(r.Ok);
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void Preview_then_commit_is_one_step()
    {
        var start = TestData.Small();
        var h = new History(start);
        for (var i = 0; i < 10; i++) h.Preview(new MoveNode { Id = "pc", X = i, Y = i });
        Assert.Equal(9, h.Current.Find("pc")!.X);
        h.Commit(new MoveNode { Id = "pc", X = 100, Y = 100 });
        Assert.Equal(100, h.Current.Find("pc")!.X);
        h.Undo();
        Assert.Same(start, h.Current);
    }

    [Fact]
    public void Cancel_preview_restores()
    {
        var start = TestData.Small();
        var h = new History(start);
        h.Preview(new MoveNode { Id = "pc", X = 7, Y = 7 });
        h.CancelPreview();
        Assert.Same(start, h.Current);
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void A_step_names_what_changed_with_its_values_through_undo_and_redo()
    {
        var p = TestData.Small();
        var h = new History(p);
        var edit = new Batch
        {
            Commands = [new SetNodeProps { Id = "pc", Props = new() { ["w"] = 900 } }],
            Name = "Change the nodes of {0}",
            NameArgs = ["Homelab"],
        };
        var withRoom = MakeRoom.With(p, edit);   // the wider card pushes the server: the step keeps its name and values
        Assert.NotSame(edit, withRoom);
        h.Dispatch(withRoom);
        Assert.Equal("Change the nodes of {0}", h.UndoLabel);
        Assert.Equal(["Homelab"], h.UndoArgs);
        h.Undo();
        Assert.Equal("Change the nodes of {0}", h.RedoLabel);
        Assert.Equal(["Homelab"], h.RedoArgs);
        h.Redo();
        Assert.Equal(["Homelab"], h.UndoArgs);
        // most steps have no values
        h.Dispatch(new MoveNode { Id = "pc", X = 8, Y = 8 });
        Assert.Equal("Move", h.UndoLabel);
        Assert.Empty(h.UndoArgs);
    }
}
