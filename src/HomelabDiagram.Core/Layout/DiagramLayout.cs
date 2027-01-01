using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Layout;

/// <summary>The whole diagram laid out: every top-level node and every routed link that is drawn (hidden layers left out).</summary>
public sealed class DiagramLayout
{
    public required RenderContext Ctx { get; init; }
    public required IReadOnlyDictionary<string, NodeLayout> Nodes { get; init; }
    /// <summary>In the project's order. Cables and links between top-level cards are drawn under the cards, links with a nested
    /// end (<see cref="RoutedLink.Over"/>) over them.</summary>
    public required IReadOnlyList<RoutedLink> Links { get; init; }

    /// <summary>The areas (rooms, racks, sites), bigger ones first: drawn before everything else, also before the links between
    /// cards, so a link that runs over an area is drawn on top of it and takes the click there (the canvas draws in the same
    /// order as the export).</summary>
    public IEnumerable<NodeLayout> Backdrops => Nodes.Values.Where(n => n.Node is AreaNode);

    /// <summary>Every top-level node but the areas, in drawing order: over the links between cards.</summary>
    public IEnumerable<NodeLayout> Cards => Nodes.Values.Where(n => n.Node is not AreaNode);

    public Rect Bounds
    {
        get
        {
            Rect? r = null;
            foreach (var n in Nodes.Values) r = r is { } x ? Rect.Union(x, n.Bounds) : n.Bounds;
            foreach (var c in Links)
                foreach (var p in c.Points)
                    r = r is { } x ? Rect.Union(x, new Rect(p.X, p.Y, 0, 0)) : new Rect(p.X, p.Y, 0, 0);
            return r ?? new Rect(0, 0, 800, 600);
        }
    }

    /// <summary>The top-level node that contains a nested node (or the node itself).</summary>
    public static string TopLevelOf(Project p, string id)
    {
        var n = p.Find(id);
        while (n?.Parent is { } parent) n = p.Find(parent);
        return n?.Id ?? id;
    }
}

/// <summary>
/// Re-lays out only the top-level nodes whose content changed. A node's layout depends on its own data
/// (not its position), its descendants, the cables plugged into it and their peers' names, VLANs, icons and meta.
/// </summary>
public sealed class LayoutCache
{
    private readonly Dictionary<string, (List<object?> Key, NodeLayout Layout)> _cache = [];

    public DiagramLayout Build(Project p, RenderOptions options)
    {
        var ctx = new RenderContext(p, options);
        var nodes = Nodes(p, options, ctx);
        var links = Moved(p, nodes);
        if (links is null)
        {
            var cables = CableRouter.Route(p, nodes, l => Rendering.LinkRenderer.LookOf(ctx, l).Width);
            // a cable's label moved by hand along its line (the others are placed by the renderer)
            var cards = nodes.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, Rect: n.Bounds.Inflate(2))).ToList();
            cables = [.. cables.Select(c => RouteLabel.Place(ctx, c, cards))];
            links = [.. cables.Concat(LinkRouter.Route(ctx, nodes, cables))];
            var order = p.Links.Select((c, i) => (c.Id, i)).ToDictionary(t => t.Id, t => t.i);
            links.Sort((l, r) => order[l.Link.Id].CompareTo(order[r.Link.Id]));
            // the labels: once for links that run together, none on top of another
            links = LinkLabels.Resolve(ctx, nodes, links);
        }
        _last = (p, nodes, links);
        return new DiagramLayout { Ctx = ctx, Nodes = nodes, Links = links };
    }

    /// <summary>The top-level cards laid out, without routing the links (the slow part): their sizes for <see cref="MakeRoom"/>
    /// while the diagram isn't on screen. Shares the cache with <see cref="Build"/>.</summary>
    public Dictionary<string, NodeLayout> Nodes(Project p, RenderOptions options) => Nodes(p, options, new RenderContext(p, options));

    private Dictionary<string, NodeLayout> Nodes(Project p, RenderOptions options, RenderContext ctx)
    {
        var nodes = new Dictionary<string, NodeLayout>();
        // areas are drawn behind the cards, bigger ones first: a rack inside a room stays on top of the room, to click and drag
        foreach (var n in p.TopLevel.OrderBy(x => x is AreaNode ? 0 : 1).ThenByDescending(x => x is AreaNode a ? Math.Max(a.W ?? 600, 120) * Math.Max(a.H, 40) : 0))
        {
            WorkBudget.Check();
            var key = KeyFor(p, n, options);
            if (_cache.TryGetValue(n.Id, out var hit) && SameKey(hit.Key, key))
            {
                nodes[n.Id] = ReferenceEquals(hit.Layout.Node, n) ? hit.Layout : hit.Layout.WithNode(n);
                continue;
            }
            var layout = NodeRenderer.Render(ctx, n);
            _cache[n.Id] = (key, layout);
            nodes[n.Id] = layout;
        }
        foreach (var gone in _cache.Keys.Where(k => !nodes.ContainsKey(k)).ToList()) _cache.Remove(gone);
        return nodes;
    }

    public void Clear()
    {
        _cache.Clear();
        _last = null;
    }

    private (Project Project, Dictionary<string, NodeLayout> Nodes, List<RoutedLink> Links)? _last;

    /// <summary>
    /// The last routes moved along, when everything moved together (select all, then an arrow key, or its undo): every card
    /// by the same whole even number of px, the same sizes, the same links and none routed by hand through fixed points.
    /// Routing is the slow part of a layout; it gives the same routes moved. Null otherwise.
    /// </summary>
    private List<RoutedLink>? Moved(Project p, Dictionary<string, NodeLayout> nodes)
    {
        if (_last is not { } last || !ReferenceEquals(last.Project.Links, p.Links) || !Equals(last.Project.HiddenLayers, p.HiddenLayers)
            || !Equals(last.Project.HiddenLinkTypes, p.HiddenLinkTypes) || !Equals(last.Project.LinkTypesSet, p.LinkTypesSet)
            || last.Nodes.Count != nodes.Count || p.Links.Any(l => !l.Waypoints.IsEmpty))
            return null;
        double? dx = null, dy = null;
        foreach (var (id, n) in nodes)
        {
            if (!last.Nodes.TryGetValue(id, out var o) || !SameShape(o, n)) return null;
            var (mx, my) = (n.X - o.X, n.Y - o.Y);
            if (dx is null) (dx, dy) = (mx, my);
            else if (mx != dx || my != dy) return null;
        }
        // (the routers round to whole px, half way to even: moving by an even number keeps that)
        if (dx is not { } x || dy is not { } y || x % 2 != 0 || y % 2 != 0) return null;
        return x == 0 && y == 0 ? last.Links : [.. last.Links.Select(l => l.Moved(x, y))];
    }

    /// <summary>Same size, ports and inner parts (a panel drawn again may have new but empty lists).</summary>
    private static bool SameShape(NodeLayout a, NodeLayout b) =>
        a.Width == b.Width && a.Height == b.Height && a.BodyTop == b.BodyTop && a.TabW == b.TabW
        && (ReferenceEquals(a.Ports, b.Ports) || (a.Ports.Count == 0 && b.Ports.Count == 0))
        && (ReferenceEquals(a.Outlets, b.Outlets) || (a.Outlets.Count == 0 && b.Outlets.Count == 0))
        && (ReferenceEquals(a.Regions, b.Regions) || (a.Regions.Count == 0 && b.Regions.Count == 0));

    /// <summary>The node as far as the drawing goes: notes, tags and the lock are never drawn (the canvas marks a locked card
    /// itself), the link only in an unredacted export, so editing them (the inventory's tags, bulk edits, locking) doesn't draw
    /// the card again.</summary>
    private static Node Drawn(Node n, RenderOptions o) =>
        (n is DeviceNode { Connections: not null } d ? d with { Connections = null } : n) with
        { X = null, Y = null, Notes = null, Tags = null, Url = o.Editor || o.Redacted ? null : n.Url, Locked = false };

    private static List<object?> KeyFor(Project p, Node n, RenderOptions o)
    {
        var key = new List<object?> { Drawn(n, o), p.Vlans, p.Icons, p.Meta, p.Redaction, p.Theme, p.ThemeColors, o };
        key.AddRange(p.Descendants(n.Id).Select(d => Drawn(d, o)));
        // a full public name on one card is hidden in the texts of every card
        if (o.Redacted) key.Add(string.Join(' ', Redactor.HiddenNames(p)));
        if (n is LegendNode)
        {
            // the automatic legend depends on every link and node, and on what is hidden
            key.Add(p.Links);
            key.Add(p.Nodes);
            key.Add(p.HiddenLayers);
            key.Add(p.HiddenLinkTypes);
            key.Add(p.LinkTypesSet);   // a row per link type, with its name and look
        }
        if (n is VlanTableNode) key.Add(p.Nodes);   // member counts of overlay networks
        // jacks of the project's port types: their picture and width, and the colour of a link type plugged in
        if (n is DeviceNode { ShowPortRow: true } dev && dev.Ports.Any(x => x.CustomType is not null))
        {
            key.Add(p.PortTypesSet);
            key.Add(p.LinkTypesSet);
        }
        // a cluster's NODES line: the names and icons of its nodes
        if (n is DeviceNode { Members: { Count: > 0 } members })
            foreach (var m in members)
                key.Add(p.Find(m) switch
                {
                    DeviceNode d => $"{d.Name}\u0001{d.Icons.FirstOrDefault()}",
                    ItemNode i => $"{i.Name}\u0001{i.Icons.FirstOrDefault()}\u0001{i.Type}",
                    _ => null,
                });
        // a card's boxes: what the boxes that stand for another card take from it
        if (n is CardNode)
            foreach (var box in p.Children(n.Id).OfType<ItemNode>())
                if (box.Of is { } of) key.Add(p.Find(of) is { } shown ? Drawn(shown, o) : null);
        // links plugged into the card or into something inside it
        var inside = p.Descendants(n.Id).Select(d => d.Id).Append(n.Id).ToHashSet();
        foreach (var c in p.Links)
        {
            if (!inside.Contains(c.A.Node) && !inside.Contains(c.B.Node)) continue;
            key.Add(c);
            var other = c.Other(n.Id);
            if (other is not null) key.Add(p.Find(other.Node)?.DisplayName);
        }
        return key;
    }

    private static bool SameKey(List<object?> a, List<object?> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            if (ReferenceEquals(x, y)) continue;
            if (x is null || y is null) return false;
            if (x is Node or RenderOptions or Meta or Redaction or string) { if (!x.Equals(y)) return false; }
            else return false;
        }
        return true;
    }
}
