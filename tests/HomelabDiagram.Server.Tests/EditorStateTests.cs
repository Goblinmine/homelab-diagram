using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Server.Tests;

/// <summary>The open project (App/Services/EditorState): here because this project references the editor.</summary>
public class EditorStateTests
{
    private static DeviceNode Device(string id, double? at) => new() { Id = id, Name = id, X = at, Y = at };

    /// <summary>Two networks with one key: a file like that is refused when it is read, so this stands for any project that
    /// can't be drawn. Without a position it fails while its cards are placed, with one while it is laid out.</summary>
    [Theory]
    [InlineData(null), InlineData(200.0)]
    public void A_project_that_fails_to_load_leaves_the_open_one_working(double? at)
    {
        var state = new EditorState(new McpBridgeTests.Echo());
        state.Load(new Project { Nodes = [Device("a", 200)] }, "good.homelab.json");
        Assert.True(state.Dispatch(new AddNode { Node = Device("b", 600) }).Ok);
        state.SelectNode("a");
        var open = state.Project;
        var saves = 0;
        state.ProjectChanged += () => saves++;

        var broken = new Project { Vlans = [new Vlan { Id = "lan", Name = "LAN" }, new Vlan { Id = "lan", Name = "LAN2" }], Nodes = [Device("x", at)] };
        Assert.ThrowsAny<Exception>(() => state.Load(broken, "broken.homelab.json"));

        Assert.Same(open, state.Project);
        Assert.Equal("good.homelab.json", state.FileName);
        Assert.Equal("a", state.Selection.Single);
        Assert.Equal(0, saves);

        // the next edit is drawn and autosaved, and undo still goes back past the failed open
        Assert.True(state.Dispatch(new AddNode { Node = Device("c", 1000) }).Ok);
        Assert.Contains("c", state.Layout.Nodes.Keys);
        Assert.Equal(1, saves);
        state.Undo();
        state.Undo();
        Assert.Equal(["a"], state.Layout.Nodes.Keys);
    }

    [Fact]
    public void After_opening_a_project_only_its_own_changes_count()
    {
        var state = new EditorState(new McpBridgeTests.Echo());
        state.Load(new Project { Nodes = [Device("a", 200)] });
        var saves = 0;
        state.ProjectChanged += () => saves++;
        state.Load(new Project { Nodes = [Device("b", 200)] }, "next.homelab.json");
        Assert.Equal((1, "next.homelab.json", false), (saves, state.FileName, state.History.CanUndo));
        Assert.True(state.Dispatch(new AddNode { Node = Device("c", 600) }).Ok);
        Assert.Equal(2, saves);
    }
}
