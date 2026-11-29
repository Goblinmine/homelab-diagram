using HomelabDiagram.Core.Commands;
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
}
