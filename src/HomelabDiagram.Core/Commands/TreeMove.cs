using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Where a node is dropped relative to another one in a tree (the editor's outline).</summary>
public enum DropPosition { Before, After, Into }

/// <summary>
/// Moving a nested node in the outline: before or after a sibling, or into a container. Builds the same commands as
/// dragging a chip on the canvas (<see cref="ReorderNode"/> / <see cref="ReparentNode"/>), so it is one undo step.
/// </summary>
public static class TreeMove
{
    /// <summary>The command for the drop, or null when it isn't allowed or changes nothing.</summary>
    public static Command? For(Project p, string id, string target, DropPosition at)
    {
        if (id == target || p.Find(id) is not { } n || p.Find(target) is not { } t) return null;
        var parentId = at == DropPosition.Into ? t.Id : t.Parent;
        if (parentId is null || p.Find(parentId) is not { } parent) return null;
        if (!Command.Accepts(parent.Kind, n.Kind)) return null;
        if (parentId == id || p.Descendants(id).Any(d => d.Id == parentId)) return null;

        // index among the new siblings, counted without the moving node (as ReorderNode and ReparentNode count)
        var siblings = p.Children(parentId).Where(s => s.Id != id).ToList();
        var index = at == DropPosition.Into ? siblings.Count : siblings.FindIndex(s => s.Id == t.Id) + (at == DropPosition.After ? 1 : 0);

        // in a zone, a group or chip dropped next to another one takes that one's column
        int? column = at != DropPosition.Into && parent is ZoneNode ? ColumnOf(t) : null;
        var columnChanges = column is { } c && ColumnOf(n) is { } own && own != c;

        var cmds = new List<Command>();
        if (n.Parent == parentId)
        {
            var old = p.Children(parentId).ToList().FindIndex(s => s.Id == id);
            if (old == index && !columnChanges) return null;
            if (old != index) cmds.Add(new ReorderNode { Id = id, Index = index });
        }
        else cmds.Add(new ReparentNode { Id = id, Parent = parentId, Index = index });
        if (columnChanges) cmds.Add(new SetNodeProps { Id = id, Props = new JsonObject { ["column"] = column } });
        return new Batch { Commands = [.. cmds], Name = "Move into" };
    }

    /// <summary>Child kinds a node of this kind can hold (for drop targets in a tree).</summary>
    public static IEnumerable<string> ChildKinds(string? parentKind) =>
        new[] { "zone", "group", "guest" }.Where(k => Command.Accepts(parentKind, k));

    private static int? ColumnOf(Node n) => n switch { GroupNode g => g.Column, GuestNode g => g.Column, _ => null };
}
