using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Locking objects on the canvas: a locked top-level node (a card, the internet, an area, a note, a panel) can't be dragged,
/// resized, nudged or box-selected, and arranging or making room never moves it. The lock is about the object itself: what is
/// inside it (zones, items, ports, links) stays editable, and deleting it still works once it is selected.
/// </summary>
public static class Locks
{
    private static string N(string english) => english;

    /// <summary>Can be locked: a top-level node.</summary>
    public static bool CanLock(Node n) => n.Parent is null;

    /// <summary>A top-level node that is locked.</summary>
    public static bool IsLocked(Node? n) => n is { Locked: true, Parent: null };

    public static bool IsLocked(Project p, string id) => IsLocked(p.Find(id));

    /// <summary>A locked node that has a position: it stays where it is (an unplaced one is still placed on open).</summary>
    public static bool IsPinned(Node? n) => IsLocked(n) && n!.X is not null && n.Y is not null;

    /// <summary>
    /// One step that locks or unlocks the top-level nodes among <paramref name="ids"/> ("Lock {0}" with the name, or
    /// "Lock {0} items" for several); null when none of them changes.
    /// </summary>
    public static Batch? Set(Project p, IEnumerable<string> ids, bool locked)
    {
        var nodes = ids.Distinct().Select(p.Find).OfType<Node>().Where(n => CanLock(n) && n.Locked != locked).ToList();
        if (nodes.Count == 0) return null;
        var cmds = nodes.Select(n => (Command)new SetNodeProps { Id = n.Id, Props = new JsonObject { ["locked"] = locked ? true : null } }).ToImmutableList();
        return nodes.Count == 1
            ? new Batch { Commands = cmds, Name = locked ? N("Lock {0}") : N("Unlock {0}"), NameArgs = [NameOf(p, nodes[0])] }
            : new Batch { Commands = cmds, Name = locked ? N("Lock {0} items") : N("Unlock {0} items"), NameArgs = [nodes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)] };
    }

    /// <summary>The name a node is shown by: a panel's title (the diagram's title for the title panel), else its name or key.</summary>
    public static string NameOf(Project p, Node n)
    {
        var name = n switch
        {
            TitleNode => p.Meta.Title,
            VlanTableNode v => v.Title,
            LegendNode l => l.Title,
            _ => n.DisplayName,
        };
        return string.IsNullOrWhiteSpace(name) ? n.Id : name;
    }
}
