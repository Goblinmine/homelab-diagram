using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Where each top-level node is: the areas around it (a room, a rack, a remote site, a cloud provider). Nothing is stored:
/// a node belongs to the innermost area that contains its centre, and an area sits inside the innermost bigger area that
/// contains its centre. Nodes without a position are in no area.
/// </summary>
public sealed class AreaMap
{
    private readonly Dictionary<string, string> _parent;
    private readonly Dictionary<string, AreaNode> _areas;
    private readonly ILookup<string, string> _children;

    internal AreaMap(Dictionary<string, string> parent, Dictionary<string, AreaNode> areas, IEnumerable<string> order)
    {
        _parent = parent;
        _areas = areas;
        _order = [.. order];
        // the content of each area in file order
        _children = _order.Where(parent.ContainsKey).ToLookup(id => parent[id]);
    }

    public static AreaMap Empty { get; } = new([], [], []);

    private readonly List<string> _order;

    /// <summary>
    /// The same map with the top-level node <paramref name="id"/> (and what is inside it, when it is an area) put into the
    /// area <paramref name="area"/>, as if it had been dropped there: for laying out an area with a card that is still to come.
    /// </summary>
    public AreaMap With(string id, string area, AreaNode areaNode)
    {
        var parent = new Dictionary<string, string>(_parent) { [id] = area };
        var areas = new Dictionary<string, AreaNode>(_areas) { [area] = areaNode };
        var order = _order.Contains(id) ? _order : [.. _order, id];
        return new AreaMap(parent, areas, order);
    }

    /// <summary>
    /// <paramref name="after"/>, except that the nodes in <paramref name="unmoved"/> are in the area they were in in
    /// <paramref name="before"/> (or in none): a frame that a command made bigger doesn't swallow what it now covers.
    /// </summary>
    internal static AreaMap Blend(AreaMap after, AreaMap before, IEnumerable<string> unmoved)
    {
        var parent = new Dictionary<string, string>(after._parent);
        foreach (var id in unmoved)
            if (before._parent.TryGetValue(id, out var was) && after._areas.ContainsKey(was)) parent[id] = was;
            else parent.Remove(id);
        // (an area moved into one that stays put, which was in it before: the one that stayed leaves it)
        foreach (var id in unmoved)
        {
            var steps = 0;
            for (var cur = parent.GetValueOrDefault(id); cur is not null && steps < 64; cur = parent.GetValueOrDefault(cur), steps++)
                if (cur == id)
                {
                    parent.Remove(id);
                    break;
                }
        }
        return new AreaMap(parent, after._areas, after._order);
    }

    /// <summary>No top-level node is inside an area.</summary>
    public bool IsEmpty => _parent.Count == 0;

    /// <summary>The innermost area a top-level node is in (its id), or null.</summary>
    public string? AreaOf(string id) => _parent.GetValueOrDefault(id);

    /// <summary>The areas around a top-level node, outermost first ("Basement", "Rack 1"); empty when it is in none.</summary>
    public IReadOnlyList<AreaNode> Chain(string id)
    {
        var chain = new List<AreaNode>();
        for (var cur = AreaOf(id); cur is not null && chain.Count < 64; cur = AreaOf(cur))
            if (_areas.TryGetValue(cur, out var a)) chain.Add(a);
        chain.Reverse();
        return chain;
    }

    /// <summary>"Basement / Rack 1": the names of the areas around a top-level node, outermost first; null when it is in none.</summary>
    /// <param name="id">The top-level node.</param>
    /// <param name="name">What to call an area (the inventory adds its kind of place: "Garage (Rack)"); null: its name.</param>
    public string? Location(string id, Func<AreaNode, string>? name = null)
    {
        var chain = Chain(id);
        return chain.Count == 0 ? null : string.Join(" / ", chain.Select(a => name?.Invoke(a) ?? (string.IsNullOrWhiteSpace(a.Name) ? a.Id : a.Name.Trim())));
    }

    /// <summary>The top-level nodes (and areas) directly in an area, in file order.</summary>
    public IEnumerable<string> Children(string areaId) => _children[areaId];

    /// <summary>Everything in an area, also in the areas inside it (not the area itself).</summary>
    public IReadOnlyList<string> Inside(string areaId)
    {
        var all = new List<string>();
        var todo = new Stack<string>([areaId]);
        var seen = new HashSet<string> { areaId };
        while (todo.Count > 0)
            foreach (var c in _children[todo.Pop()])
                if (seen.Add(c))
                {
                    all.Add(c);
                    todo.Push(c);
                }
        return all;
    }
}

/// <summary>Areas know their content by position: <see cref="Of(Project, IReadOnlyDictionary{string, Rect})"/>; dragging one moves it.</summary>
public static class Areas
{
    /// <summary>Room at the top of a frame for its name and note: cards inside start below it.</summary>
    public const double Head = 72;

    /// <summary>Room left inside a frame around its content (left, right and below).</summary>
    public const double Pad = 32;

    /// <summary>The rectangle an area is drawn with (as the renderer sizes it), without laying it out.</summary>
    public static Rect Frame(AreaNode a) => new(a.X ?? 0, a.Y ?? 0, Math.Max(a.W ?? 600, 120), Math.Max(a.H, 40));

    /// <summary>Which area each placed top-level node is in, from the rectangles the cards are drawn with.</summary>
    public static AreaMap Of(Project p, IReadOnlyDictionary<string, Rect> bounds)
    {
        var areas = new Dictionary<string, AreaNode>();
        var frames = new List<(AreaNode Area, Rect Rect, int Order)>();
        var order = 0;
        foreach (var n in p.Nodes)
        {
            order++;
            if (n is AreaNode a && a.Parent is null && a.X is not null && a.Y is not null && bounds.TryGetValue(a.Id, out var r))
            {
                areas[a.Id] = a;
                frames.Add((a, r, order));
            }
        }
        if (frames.Count == 0) return AreaMap.Empty;
        // smallest first: the first frame that holds a centre is the innermost (the one drawn later wins a tie)
        frames.Sort((x, y) =>
        {
            var c = (x.Rect.W * x.Rect.H).CompareTo(y.Rect.W * y.Rect.H);
            return c != 0 ? c : y.Order.CompareTo(x.Order);
        });
        var parent = new Dictionary<string, string>();
        foreach (var n in p.TopLevel)
        {
            if (n.X is null || n.Y is null || !bounds.TryGetValue(n.Id, out var r)) continue;
            var centre = new Pt(r.Cx, r.Cy);
            var size = r.W * r.H;
            foreach (var (a, ar, _) in frames)
            {
                if (a.Id == n.Id || !ar.Contains(centre)) continue;
                // an area only sits in a bigger one, so areas never hold each other
                if (n is AreaNode && ar.W * ar.H <= size) continue;
                parent[n.Id] = a.Id;
                break;
            }
        }
        return new AreaMap(parent, areas, p.TopLevel.Select(n => n.Id));
    }

    /// <summary>The same, from a laid-out diagram's cards.</summary>
    public static AreaMap Of(Project p, IReadOnlyDictionary<string, NodeLayout> layout) =>
        Of(p, layout.ToDictionary(kv => kv.Key, kv => kv.Value.Bounds));

    /// <summary>The same, laying out the cards here (tests, tools without a layout).</summary>
    public static AreaMap Of(Project p, RenderOptions? options = null)
    {
        if (!p.TopLevel.Any(n => n is AreaNode)) return AreaMap.Empty;
        var ctx = new RenderContext(p, options ?? new RenderOptions { Editor = true });
        return Of(p, p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToDictionary(n => n.Id, n => NodeRenderer.Render(ctx, n).Bounds));
    }

    /// <summary>
    /// The top-level nodes that move when <paramref name="ids"/> are dragged: those nodes, and with <paramref name="withContent"/>
    /// everything inside the areas among them (also in areas inside those). Each once, in file order. Locked nodes never move:
    /// a locked card stays behind when its area moves, and a locked area inside it stays with what is in it.
    /// </summary>
    public static IReadOnlyList<string> Moving(Project p, AreaMap map, IEnumerable<string> ids, bool withContent = true)
    {
        var set = new HashSet<string>();
        void Carry(string area)
        {
            foreach (var c in map.Children(area))
                if (!Locks.IsPinned(p.Find(c)) && set.Add(c) && p.Find(c) is AreaNode) Carry(c);
        }
        foreach (var id in ids)
        {
            if (p.Find(id) is not { Parent: null } n || Locks.IsPinned(n)) continue;
            set.Add(id);
            if (withContent && n is AreaNode) Carry(id);
        }
        return [.. p.TopLevel.Where(n => set.Contains(n.Id)).Select(n => n.Id)];
    }

    /// <summary>
    /// One step that moves <paramref name="ids"/> by (dx, dy): an area takes what is inside it along, unless
    /// <paramref name="withContent"/> is false (Alt: the frame alone).
    /// </summary>
    public static Batch Move(Project p, AreaMap map, IEnumerable<string> ids, double dx, double dy, bool withContent = true)
    {
        var moving = Moving(p, map, ids, withContent);
        return new()
        {
            Name = "Move",
            Commands =
            [
                .. moving.Select(id => p.Find(id)!).Select(n => (Command)new MoveNode
                {
                    Id = n.Id,
                    X = Math.Round((n.X ?? 0) + dx, 1),
                    Y = Math.Round((n.Y ?? 0) + dy, 1),
                }),
                .. CarriedRoutes(p, moving, dx, dy),
            ],
        };
    }

    /// <summary>
    /// The hand-made corners of the links between nodes that all move by (dx, dy) move with them, so a route keeps its shape
    /// when a room is dragged with its cards. A link with one end staying put keeps its corners where they are.
    /// </summary>
    public static IEnumerable<Command> CarriedRoutes(Project p, IReadOnlyCollection<string> moving, double dx, double dy)
    {
        if (dx == 0 && dy == 0) yield break;
        var set = moving as IReadOnlySet<string> ?? moving.ToHashSet();
        foreach (var c in p.Links)
            if (c.Waypoints.Count > 0 && set.Contains(DiagramLayout.TopLevelOf(p, c.A.Node)) && set.Contains(DiagramLayout.TopLevelOf(p, c.B.Node)))
                yield return new SetLinkRoute
                {
                    Id = c.Id,
                    Waypoints = [.. c.Waypoints.Select(w => new Pt(Math.Round(w.X + dx, 1), Math.Round(w.Y + dy, 1)))],
                    SideA = c.A.Side,
                    AtA = c.A.At,
                    SideB = c.B.Side,
                    AtB = c.B.At,
                };
    }
}
