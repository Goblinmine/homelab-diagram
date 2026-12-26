using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Keeps a growing card from covering its neighbours. When a command makes a top-level card bigger (Change type adds a port
/// row, an item is dropped in, a part is added…), every card it now overlaps and didn't before moves away: down when the card
/// grew downward, right when it grew sideways, by the overlap plus <see cref="Gap"/>, and so on for whatever a moved card then
/// runs into. Overlaps that were there before are left alone. Inside an area (a room, a rack, a site) a grown card pushes the
/// cards of that area only and the frame grows around them; the area, frame and content together, then makes room outside
/// like a card, and is pushed as a whole; an empty area is pushed like a card (a room grown over it would swallow it). A card
/// moved or added into an area that stays put (dropped there, or added into it by a palette click) makes the frame grow to
/// hold it, which pushes the same way.
/// Locked nodes are never moved or resized here: a locked card stays put (a card pushed onto it stays there too), a locked
/// frame doesn't grow, and an area that holds a locked card isn't pushed.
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
        return moves.IsEmpty ? c : new Batch { Commands = [c, .. moves], Name = c.Label, NameArgs = c.LabelArgs };
    }

    /// <summary>
    /// The moves that push cards away from the cards that grew between <paramref name="before"/> and <paramref name="after"/>,
    /// and the frames that grow to hold a card moved or added into an area.
    /// </summary>
    public static ImmutableList<Command> Moves(Project before, Project after, RenderOptions? options = null, IReadOnlyDictionary<string, Rect>? beforeRects = null)
    {
        options ??= new RenderOptions { Editor = true, Redacted = false };   // as the canvas draws cards unless its redacted preview is on
        var grown = Grown(before, after);
        // cards the command moved or added: dropped into an area, the frame grows to hold them
        var withAreas = after.TopLevel.Any(n => n is AreaNode { X: not null, Y: not null });
        var arrived = withAreas
            ? after.TopLevel.Where(n => n is not AreaNode && n.X is not null && n.Y is not null && !Locks.IsPinned(n) && (before.Find(n.Id) is not { } o || o.X != n.X || o.Y != n.Y))
                .Select(n => n.Id).ToHashSet()
            : [];
        if (grown.Count == 0 && arrived.Count == 0) return [];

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

        var grew = new List<Push>();
        var member = new Dictionary<string, Rect>(rects);   // for which area a card is in: a grown card at its old size
        foreach (var id in grown)
        {
            if (before.Find(id) is not { X: not null, Y: not null } old || !rects.TryGetValue(id, out var now)) continue;
            var was = RectBefore(old) with { X = now.X, Y = now.Y };   // where the command left it, at its old size
            member[id] = was;
            if (now.W > was.W || now.H > was.H) grew.Add(new(id, was, now, now.H > was.H, now.W > was.W));
        }
        if (grew.Count == 0 && arrived.Count == 0) return [];
        var start = rects.ToDictionary(kv => kv.Key, kv => kv.Value);
        bool Pinned(string id) => Locks.IsPinned(after.Find(id));

        // the areas (rooms, racks, sites) and what is in them after the command (a grown card counts at its old size);
        // each frame's size before the command, where the command left it
        var map = AreaMap.Empty;
        var frames = new Dictionary<string, Rect>();
        var framesWere = new Dictionary<string, Rect>();
        if (withAreas)
        {
            foreach (var a in after.TopLevel.OfType<AreaNode>().Where(a => a.X is not null && a.Y is not null))
            {
                frames[a.Id] = member[a.Id] = Areas.Frame(a);
                framesWere[a.Id] = before.Find(a.Id) is AreaNode old ? Areas.Frame(old) with { X = a.X!.Value, Y = a.Y!.Value } : frames[a.Id];
            }
            map = Areas.Of(after, member);
            // a frame the command made bigger doesn't swallow what it now covers: what didn't move stays in the area it was in
            var was = before.TopLevel.Where(n => n.X is not null && n.Y is not null)
                .ToDictionary(n => n.Id, n => n is AreaNode a ? Areas.Frame(a) : RectBefore(n));
            var unmoved = after.TopLevel.Where(n => !arrived.Contains(n.Id) && before.Find(n.Id) is { } o && o.X == n.X && o.Y == n.Y).Select(n => n.Id);
            map = AreaMap.Blend(map, Areas.Of(before, was), unmoved);
        }
        string? Outermost(string id) => map.IsEmpty ? null : map.Chain(id) is { Count: > 0 } chain ? chain[0].Id : null;

        // cards moved or added into an area that stayed where it was: they go inside the frame (moved right or down
        // together when they stick out left or above it), and the frames grow around them below
        var entered = new HashSet<string>();
        foreach (var group in arrived.Where(id => map.AreaOf(id) is not null).GroupBy(id => map.AreaOf(id)!))
        {
            var chain = map.Chain(group.First());
            if (chain.Any(a => before.Find(a.Id) is not AreaNode { X: not null, Y: not null } was || was.X != a.X || was.Y != a.Y))
                continue;
            var f = frames[group.Key];
            var dx = group.Max(id => rects[id].X < f.X ? f.X + Areas.Pad - rects[id].X : 0);
            var dy = group.Max(id => rects[id].Y < f.Y ? f.Y + Areas.Head - rects[id].Y : 0);
            foreach (var id in group) rects[id] = rects[id].Offset(dx, dy);
            var framesGrew = chain.Any(a => frames[a.Id].W > framesWere[a.Id].W || frames[a.Id].H > framesWere[a.Id].H);
            if (framesGrew || dx > 0 || dy > 0 || group.Any(id => rects[id].Right > f.Right || rects[id].Bottom > f.Bottom))
                entered.Add(chain[0].Id);
        }
        if (grew.Count == 0 && entered.Count == 0) return [];

        // inside an area a grown card pushes the cards of that area only, and the frames grow around them; the area as a
        // whole (frame and content) then pushes what is outside it, like a card
        var outerPushes = grew.Where(g => Outermost(g.Id) is null).ToList();
        var resized = new HashSet<string>();
        var scopes = grew.Where(g => Outermost(g.Id) is not null).GroupBy(g => Outermost(g.Id)!).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var a in entered) scopes.TryAdd(a, []);
        foreach (var (scope, pushes) in scopes)
        {
            var inside = map.Inside(scope);
            if (pushes.Count > 0)
            {
                var units = cards.Where(n => inside.Contains(n.Id)).ToDictionary(n => n.Id, n => rects[n.Id]);
                foreach (var (id, r) in PushAll(units, [.. units.Keys.Where(id => !Pinned(id))], pushes)) rects[id] = r;
            }
            // the innermost frames first, each around its content with room to spare
            foreach (var a in inside.Append(scope).Where(id => frames.ContainsKey(id) && !Pinned(id)).OrderBy(id => frames[id].W * frames[id].H))
            {
                var content = map.Children(a).Select(id => rects.TryGetValue(id, out var r) ? r : frames.GetValueOrDefault(id)).Where(r => r.W > 0).ToList();
                if (content.Count == 0) continue;
                var f = frames[a];
                var (w, h) = (Math.Max(f.W, Up(content.Max(r => r.Right) + Areas.Pad - f.X)), Math.Max(f.H, Up(content.Max(r => r.Bottom) + Areas.Pad - f.Y)));
                if (w == f.W && h == f.H) continue;
                frames[a] = f with { W = w, H = h };
                resized.Add(a);
            }
            // the frame grown here or by the command (to hold a card added into it) pushes what is outside it
            var (was, now) = (framesWere[scope], frames[scope]);
            if (now.W > was.W || now.H > was.H) outerPushes.Add(new(scope, was, now, now.H > was.H, now.W > was.W));
        }

        // outside the areas: cards, and whole areas with what is in them (or empty)
        var outer = new Dictionary<string, Rect>();
        var members = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var n in after.TopLevel)
        {
            if (n is AreaNode && frames.TryGetValue(n.Id, out var f) && Outermost(n.Id) is null)
            {
                outer[n.Id] = f;
                if (map.Inside(n.Id) is { Count: > 0 } held) members[n.Id] = held;
            }
            else if (n is not AreaNode && rects.TryGetValue(n.Id, out var r) && Outermost(n.Id) is null)
                outer[n.Id] = r;
        }
        var outerStart = outer.ToDictionary(kv => kv.Key, kv => kv.Value);
        var pushable = outer.Keys.Where(id => !Pinned(id) && !(members.TryGetValue(id, out var held) && held.Any(Pinned))).ToList();
        foreach (var (id, to) in PushAll(outer, pushable, outerPushes))
        {
            var from = outerStart[id];
            var (dx, dy) = (to.X - from.X, to.Y - from.Y);
            if (members.TryGetValue(id, out var held))
            {
                frames[id] = frames[id].Offset(dx, dy);
                foreach (var m in held)
                    if (rects.TryGetValue(m, out var r)) rects[m] = r.Offset(dx, dy);
                    else if (frames.TryGetValue(m, out var fr)) frames[m] = fr.Offset(dx, dy);
            }
            else if (frames.ContainsKey(id)) frames[id] = to;
            else rects[id] = to;
        }

        var cmds = ImmutableList.CreateBuilder<Command>();
        foreach (var id in resized)
            cmds.Add(new SetNodeProps { Id = id, Props = new System.Text.Json.Nodes.JsonObject { ["w"] = frames[id].W, ["h"] = frames[id].H } });
        foreach (var n in after.TopLevel)
        {
            if (rects.TryGetValue(n.Id, out var r) && start.TryGetValue(n.Id, out var s) && (r.X != s.X || r.Y != s.Y))
                cmds.Add(new MoveNode { Id = n.Id, X = r.X, Y = r.Y });
            else if (n is AreaNode && frames.TryGetValue(n.Id, out var f) && (f.X != n.X || f.Y != n.Y))
                cmds.Add(new MoveNode { Id = n.Id, X = f.X, Y = f.Y });
        }
        return cmds.ToImmutable();
    }

    /// <summary>A card (or an area with its content) that grew or was pushed: where it was, where it is, which way it went.</summary>
    private readonly record struct Push(string Id, Rect Was, Rect Now, bool Down, bool Right);

    /// <summary>
    /// Pushes <paramref name="units"/> (in <paramref name="order"/>) away from the pushes in <paramref name="start"/>, and on
    /// for whatever a pushed one runs into. Changes <paramref name="units"/>; returns the new rectangles of those that moved.
    /// </summary>
    private static Dictionary<string, Rect> PushAll(Dictionary<string, Rect> units, IReadOnlyList<string> order, IEnumerable<Push> start)
    {
        var queue = new Queue<Push>(start);
        var moved = new Dictionary<string, Rect>();
        for (var steps = 0; queue.Count > 0 && steps < 2000; steps++)
        {
            var (id, was, now, down, right) = queue.Dequeue();
            // pushed again since (two cards pushed onto one spot push each other once more): only its latest push counts, or
            // the two would leapfrog each other to the right for ever
            if (units.TryGetValue(id, out var cur) && cur != now) continue;
            foreach (var other in order)
            {
                if (other == id) continue;
                var r = units[other];
                if (!now.Intersects(r) || was.Intersects(r)) continue;   // not hit, or covered already before
                // which way: the way the pushing card grew or moved, and the shorter push when both fit
                var dy = Up(now.Bottom + Gap - r.Y);
                var dx = Up(now.Right + Gap - r.X);
                var canDown = down && r.Y >= was.Bottom - 0.5;
                var canRight = right && r.X >= was.Right - 0.5;
                if (!canDown && !canRight) (canDown, canRight) = (down, right);
                var goDown = canDown && (!canRight || dy <= dx);
                var to = goDown ? r.Offset(0, dy) : r.Offset(dx, 0);
                units[other] = to;
                moved[other] = to;
                queue.Enqueue(new(other, r, to, goDown, !goDown));
            }
        }
        return moved;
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
        // a port type made wider: the cards with its jacks in their port row
        if (!Equals(before.PortTypesSet, after.PortTypesSet))
            changed.UnionWith(after.TopLevel.OfType<DeviceNode>()
                .Where(d => d.ShowPortRow && d.Ports.Any(x => x.CustomType is { } t && before.FindPortType(t)?.Width != after.FindPortType(t)?.Width))
                .Select(d => d.Id));
        // panels drawn from the whole project: the network table grows with a network, the legend with a new kind of link
        if (!ReferenceEquals(before.Vlans, after.Vlans) || !ReferenceEquals(before.Nodes, after.Nodes))
            changed.UnionWith(after.TopLevel.OfType<VlanTableNode>().Select(n => n.Id));
        if (!ReferenceEquals(before.Links, after.Links) || !ReferenceEquals(before.Nodes, after.Nodes) || !Equals(before.HiddenLayers, after.HiddenLayers)
            || !Equals(before.HiddenLinkTypes, after.HiddenLinkTypes) || !Equals(before.LinkTypesSet, after.LinkTypesSet))
            changed.UnionWith(after.TopLevel.OfType<LegendNode>().Where(n => n.Rows is null).Select(n => n.Id));
        // a card's boxes are laid out along the arrows between them and show what they stand for: an arrow added, or a card or
        // item a box stands for changed, can make the card bigger
        if (!ReferenceEquals(before.Links, after.Links) || !ReferenceEquals(before.Nodes, after.Nodes))
            changed.UnionWith(after.TopLevel.OfType<CardNode>().Where(c => after.Children(c.Id).Any()).Select(c => c.Id));
        // a node that left a card (moved elsewhere or deleted) only makes that card smaller: nothing to push
        changed.RemoveWhere(id => after.Find(id) is AreaNode or null || before.Find(id) is null);
        return changed;
    }
}
