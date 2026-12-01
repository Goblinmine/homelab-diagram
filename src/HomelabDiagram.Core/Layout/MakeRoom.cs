using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Keeps a growing card from covering its neighbours. When a command makes a top-level card bigger (Change type adds a port
/// row, an item is dropped in, a part is added…), every card it now overlaps and didn't before moves away: down when the card
/// grew downward, right when it grew sideways, by the overlap plus <see cref="Gap"/>, and so on for whatever a moved card then
/// runs into. Overlaps that were there before are left alone, and areas (frames behind the cards) never move or push.
/// </summary>
public static class MakeRoom
{
    /// <summary>Space left between a grown card and a card it pushed away (the auto-layout's gap between cards).</summary>
    public const double Gap = 48;

    private const double Grid = 8;

    /// <summary>
    /// <paramref name="c"/> together with the moves that make room for what it made bigger, as one step (one undo).
    /// Just <paramref name="c"/> when it fails or nothing grows into a neighbour.
    /// </summary>
    /// <param name="before">Rectangles of the top-level nodes as drawn now (the editor's layout); null = laid out here.</param>
    public static Command With(Project p, Command c, RenderOptions? options = null, IReadOnlyDictionary<string, Rect>? before = null)
    {
        var r = c.Apply(p);
        if (!r.Ok) return c;
        var moves = Moves(p, r.Project!, options, before);
        return moves.IsEmpty ? c : new Batch { Commands = [c, .. moves], Name = c.Label };
    }

    /// <summary>The moves that push cards away from the cards that grew between <paramref name="before"/> and <paramref name="after"/>.</summary>
    public static ImmutableList<Command> Moves(Project before, Project after, RenderOptions? options = null, IReadOnlyDictionary<string, Rect>? beforeRects = null)
    {
        options ??= new RenderOptions { Editor = true };
        var grown = Grown(before, after);
        if (grown.Count == 0) return [];

        var ctxBefore = new RenderContext(before, options);
        var ctxAfter = new RenderContext(after, options);
        Rect RectBefore(Node n) => beforeRects is not null && beforeRects.TryGetValue(n.Id, out var known) ? known : NodeRenderer.Render(ctxBefore, n).Bounds;

        // every placed card after the command: same size as before unless it changed
        var rects = new Dictionary<string, Rect>();
        var cards = after.TopLevel.Where(n => n is not AreaNode && n.X is not null && n.Y is not null).ToList();
        foreach (var n in cards)
        {
            var old = before.Find(n.Id);
            rects[n.Id] = grown.Contains(n.Id) || old is not { X: not null, Y: not null }
                ? NodeRenderer.Render(ctxAfter, n).Bounds
                : RectBefore(old) with { X = n.X!.Value, Y = n.Y!.Value };
        }

        var queue = new Queue<(string Id, Rect Was, Rect Now, bool Down, bool Right)>();
        foreach (var id in grown)
        {
            if (before.Find(id) is not { X: not null, Y: not null } old || !rects.TryGetValue(id, out var now)) continue;
            var was = RectBefore(old) with { X = now.X, Y = now.Y };   // where the command left it, at its old size
            if (now.W > was.W || now.H > was.H) queue.Enqueue((id, was, now, now.H > was.H, now.W > was.W));
        }

        var moved = new Dictionary<string, Rect>();
        for (var steps = 0; queue.Count > 0 && steps < 2000; steps++)
        {
            var (id, was, now, down, right) = queue.Dequeue();
            foreach (var n in cards)
            {
                if (n.Id == id) continue;
                var other = rects[n.Id];
                if (!now.Intersects(other) || was.Intersects(other)) continue;   // not hit, or covered already before
                // which way: the way the pushing card grew or moved, and the shorter push when both fit
                var dy = Up(now.Bottom + Gap - other.Y);
                var dx = Up(now.Right + Gap - other.X);
                var canDown = down && other.Y >= was.Bottom - 0.5;
                var canRight = right && other.X >= was.Right - 0.5;
                if (!canDown && !canRight) (canDown, canRight) = (down, right);
                var goDown = canDown && (!canRight || dy <= dx);
                var to = goDown ? other.Offset(0, dy) : other.Offset(dx, 0);
                rects[n.Id] = to;
                moved[n.Id] = to;
                queue.Enqueue((n.Id, other, to, goDown, !goDown));
            }
        }
        return [.. moved.Select(kv => (Command)new MoveNode { Id = kv.Key, X = kv.Value.X, Y = kv.Value.Y })];
    }

    /// <summary>A push rounded up to the 8 px grid, so cards that sat on it stay on it.</summary>
    private static double Up(double d) => Math.Ceiling(d / Grid) * Grid;

    /// <summary>Top-level nodes present before and after whose content changed (themselves or something inside them).</summary>
    private static HashSet<string> Grown(Project before, Project after)
    {
        var old = before.Nodes.ToDictionary(n => n.Id);
        var changed = new HashSet<string>();
        foreach (var n in after.Nodes)
        {
            if (old.TryGetValue(n.Id, out var o) && ReferenceEquals(o, n)) continue;
            var top = DiagramLayout.TopLevelOf(after, n.Id);
            if (before.Find(top) is not null) changed.Add(top);
        }
        // panels drawn from the whole project: the network table grows with a network, the legend with a new kind of link
        if (!ReferenceEquals(before.Vlans, after.Vlans) || !ReferenceEquals(before.Nodes, after.Nodes))
            changed.UnionWith(after.TopLevel.OfType<VlanTableNode>().Select(n => n.Id));
        if (!ReferenceEquals(before.Links, after.Links) || !ReferenceEquals(before.Nodes, after.Nodes) || !Equals(before.HiddenLayers, after.HiddenLayers))
            changed.UnionWith(after.TopLevel.OfType<LegendNode>().Where(n => n.Rows is null).Select(n => n.Id));
        // a node that left a card (moved elsewhere or deleted) only makes that card smaller: nothing to push
        changed.RemoveWhere(id => after.Find(id) is AreaNode or null || before.Find(id) is null);
        return changed;
    }
}
