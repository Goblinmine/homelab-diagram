using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Places top-level nodes that have no position yet (e.g. in a file an AI wrote): panels in a left column,
/// the network in tiers (internet → ISP box → firewall → switch → devices → servers → clusters → UPS / PDU), each tier centred.
/// Cloud hosts (VPS, off-site services) sit right of the internet node. Nodes that already have a position are left
/// alone; new ones go below them.
/// </summary>
public static class AutoPlace
{
    private const double Margin = 40, RowGap = 90, NodeGap = 48, PanelGap = 32;

    public static int Tier(Node n) => n switch
    {
        InternetNode => 0,
        DeviceNode d => d.Role switch
        {
            "cloud" => 0,   // in the internet's row, right of it
            "isp" => 1,
            "firewall" => 2,
            "switch" => 3,
            "server" or "nas" => 5,
            "cluster" => 6,   // below its nodes
            "ups" or "pdu" => 7,
            _ => 4,
        },
        _ => -1,   // panels: left column
    };

    private static bool IsCloud(Node n) => n is DeviceNode { Role: "cloud" };

    /// <summary>Move commands for every unplaced top-level node (empty when all have positions).</summary>
    public static ImmutableList<Command> Commands(Project p)
    {
        var unplaced = p.TopLevel.Where(n => n.X is null || n.Y is null).ToList();
        if (unplaced.Count == 0) return [];
        var ctx = new RenderContext(p, new RenderOptions { Editor = true });
        var size = unplaced.ToDictionary(n => n.Id, n =>
        {
            var l = NodeRenderer.Render(ctx, n);
            return (l.Width, l.Height);
        });

        var placed = p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToList();
        var startY = Margin;
        if (placed.Count > 0)
        {
            var bottoms = placed.Select(n => n.Y!.Value + NodeRenderer.Render(ctx, n).Height);
            startY = bottoms.Max() + RowGap;
        }

        var cmds = ImmutableList.CreateBuilder<Command>();
        // left column: title, VLAN table, legend
        var panels = unplaced.Where(n => Tier(n) < 0)
            .OrderBy(n => n switch { TitleNode => 0, VlanTableNode => 1, _ => 2 }).ToList();
        var py = startY;
        var leftW = 0.0;
        foreach (var n in panels)
        {
            cmds.Add(new MoveNode { Id = n.Id, X = Margin, Y = py });
            py += size[n.Id].Height + (n is TitleNode ? PanelGap / 2 : PanelGap);
            leftW = Math.Max(leftW, size[n.Id].Width);
        }

        // cloud hosts go right of an internet node that is already placed; otherwise into the internet's row
        var clouds = unplaced.Where(IsCloud).ToList();
        var placedInternet = clouds.Count > 0 && !unplaced.Any(n => n is InternetNode)
            ? placed.FirstOrDefault(n => n is InternetNode) : null;
        if (placedInternet is not null)
        {
            var obstacles = placed.Select(n => NodeRenderer.Render(ctx, n).Bounds.Inflate(FreeGap)).ToList();
            var at = new Pt(placedInternet.X!.Value + NodeRenderer.Render(ctx, placedInternet).Width + NodeGap, placedInternet.Y!.Value);
            foreach (var c in clouds)
            {
                var (w, h) = size[c.Id];
                var spot = FreeSpot(new Pt(Snap(at.X), Snap(at.Y)), w, h, obstacles, rowFirst: true);
                cmds.Add(new MoveNode { Id = c.Id, X = spot.X, Y = spot.Y });
                obstacles.Add(new Rect(spot.X, spot.Y, w, h).Inflate(FreeGap));
                at = new Pt(spot.X + w + NodeGap, spot.Y);
            }
            unplaced = [.. unplaced.Where(n => !IsCloud(n))];
        }

        // devices on Wi-Fi only go in their access point's row, right of it, so their links stay short
        var clients = WirelessClients(p, unplaced);
        var placedAps = clients.Where(c => p.Find(c.Value) is { X: not null, Y: not null }).GroupBy(c => c.Value).ToList();
        if (placedAps.Count > 0)
        {
            var obstacles = p.TopLevel.Where(n => n.X is not null && n.Y is not null).Select(n => NodeRenderer.Render(ctx, n).Bounds.Inflate(FreeGap)).ToList();
            foreach (var g in placedAps)
            {
                var ap = p.Find(g.Key)!;
                var at = new Pt(ap.X!.Value + NodeRenderer.Render(ctx, ap).Width + NodeGap, ap.Y!.Value);
                foreach (var c in g)
                {
                    var (w, h) = size[c.Key];
                    var spot = FreeSpot(new Pt(Snap(at.X), Snap(at.Y)), w, h, obstacles, rowFirst: true);
                    cmds.Add(new MoveNode { Id = c.Key, X = spot.X, Y = spot.Y });
                    obstacles.Add(new Rect(spot.X, spot.Y, w, h).Inflate(FreeGap));
                    at = new Pt(spot.X + w + NodeGap, spot.Y);
                }
            }
            unplaced = [.. unplaced.Where(n => !placedAps.Any(g => g.Any(c => c.Key == n.Id)))];
        }
        var rowOf = unplaced.ToDictionary(n => n.Id, n => clients.TryGetValue(n.Id, out var ap) && unplaced.Any(u => u.Id == ap) ? Tier(p.Find(ap)!) : Tier(n));
        var rows = unplaced.Where(n => rowOf[n.Id] >= 0).GroupBy(n => rowOf[n.Id]).OrderBy(g => g.Key)
            .Select(g => WithClients(g.Where(n => !clients.ContainsKey(n.Id) || !g.Any(m => m.Id == clients[n.Id])).ToList(), g.ToList(), clients)).ToList();
        if (rows.Count == 0) return cmds.ToImmutable();
        var mainX = panels.Count > 0 ? Margin + leftW + 80 : Margin;
        // in the internet's row only the internet nodes are centred; cloud hosts hang off to their right
        List<Node> Centred(List<Node> r) => r.Any(n => !IsCloud(n)) ? [.. r.Where(n => !IsCloud(n))] : r;
        double RowWidth(List<Node> r) => r.Sum(n => size[n.Id].Width) + NodeGap * (r.Count - 1);
        var maxW = rows.Max(r => RowWidth(Centred(r)));
        var y = startY;
        foreach (var row in rows)
        {
            var x = mainX + (maxW - RowWidth(Centred(row))) / 2;
            var rowH = 0.0;
            foreach (var n in Centred(row).Concat(row.Except(Centred(row))))
            {
                cmds.Add(new MoveNode { Id = n.Id, X = Math.Round(x), Y = Math.Round(y) });
                x += size[n.Id].Width + NodeGap;
                rowH = Math.Max(rowH, size[n.Id].Height);
            }
            y += rowH + RowGap + (row.Count > 2 ? 40 : 0);
        }
        return cmds.ToImmutable();
    }

    /// <summary>
    /// Devices whose links are all Wi-Fi (at least one), with the device at the other end of the first one: their access point
    /// (or router with Wi-Fi). Only devices still to be placed.
    /// </summary>
    private static Dictionary<string, string> WirelessClients(Project p, List<Node> unplaced)
    {
        var result = new Dictionary<string, string>();
        static bool Broadcasts(Node? d) => d is DeviceNode { Role: "ap" } or DeviceNode { Ssids.Count: > 0 };
        int LinksOf(string id) => p.Links.Count(l => l.Touches(id));
        foreach (var n in unplaced.OfType<DeviceNode>().Where(d => !Broadcasts(d)))
        {
            var links = p.Links.Where(l => l.Touches(n.Id)).ToList();
            if (links.Count == 0 || links.Any(l => l.Kind != LinkKind.Wireless)) continue;
            // the access point: the end with Wi-Fi (or, without SSIDs anywhere, the end with more links)
            var ap = links[0].Other(n.Id)!.Node;
            if (ap != n.Id && p.Find(ap) is DeviceNode or InternetNode && (Broadcasts(p.Find(ap)) || LinksOf(ap) > links.Count))
                result[n.Id] = ap;
        }
        // a client of a client stays in its own tier
        foreach (var id in result.Keys.Where(id => result.ContainsKey(result[id])).ToList()) result.Remove(id);
        return result;
    }

    /// <summary>A row with each access point's clients right after it.</summary>
    private static List<Node> WithClients(List<Node> own, List<Node> all, Dictionary<string, string> clients)
    {
        var row = new List<Node>();
        foreach (var n in own)
        {
            row.Add(n);
            row.AddRange(all.Where(c => clients.TryGetValue(c.Id, out var ap) && ap == n.Id));
        }
        return row;
    }

    /// <summary>
    /// Moves for cards added to a diagram that is laid out already (an imported device list), one by one and never into the
    /// panels' column: a device on Wi-Fi only goes right of its access point; a device whose only tie is an overlay network
    /// (Tailscale) goes next to a placed member of that network, the one nearest its own tier; anything else at the end of
    /// its tier's row, as a palette click would place it (<see cref="SpotFor"/>). With no card placed yet, everything is
    /// arranged as on open (<see cref="Commands"/>).
    /// </summary>
    public static ImmutableList<Command> PlaceNew(Project p)
    {
        static bool IsPanel(Node n) => n is TitleNode or VlanTableNode or LegendNode or NoteNode or AreaNode;
        var unplaced = p.TopLevel.Where(n => n.X is null || n.Y is null).ToList();
        if (unplaced.Count == 0) return [];
        if (!p.TopLevel.Any(n => !IsPanel(n) && n.X is not null && n.Y is not null) || unplaced.Any(IsPanel)) return Commands(p);
        var ctx = new RenderContext(p, new RenderOptions { Editor = true });
        var bounds = p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToDictionary(n => n.Id, n => NodeRenderer.Render(ctx, n).Bounds);
        // a card with no tier placed before it starts from the middle of the cards (not the panels' corner)
        var cards = p.TopLevel.Where(n => !IsPanel(n) && bounds.ContainsKey(n.Id)).Select(n => bounds[n.Id]).ToList();
        var middle = new Pt((cards.Min(r => r.X) + cards.Max(r => r.Right)) / 2, (cards.Min(r => r.Y) + cards.Max(r => r.Bottom)) / 2);
        var cmds = ImmutableList.CreateBuilder<Command>();
        var work = p;
        foreach (var n in unplaced)
        {
            var size = NodeRenderer.Render(ctx, n with { X = 0, Y = 0 });
            var (w, h) = (size.Width, size.Height);
            var obstacles = bounds.Where(kv => work.Find(kv.Key) is not AreaNode).Select(kv => kv.Value.Inflate(FreeGap)).ToList();
            Rect? beside = null;
            var links = work.Links.Where(l => l.Touches(n.Id)).ToList();
            if (links.Count > 0 && links.All(l => l.Kind == LinkKind.Wireless) && links[0].Other(n.Id) is { } ap && bounds.TryGetValue(ap.Node, out var apRect))
                beside = apRect;
            else if (links.Count == 0 && n.OverlayIds.Count > 0)
                beside = work.TopLevel.Where(m => m.Id != n.Id && m.OverlayIds.Intersect(n.OverlayIds).Any() && bounds.ContainsKey(m.Id))
                    .OrderBy(m => Math.Abs(Tier(m) - Tier(n))).ThenByDescending(m => bounds[m.Id].Right)
                    .Select(m => (Rect?)bounds[m.Id]).FirstOrDefault();
            var at = beside is { } b
                ? FreeSpot(new Pt(Snap(b.Right + NodeGap), Snap(b.Y)), w, h, obstacles, rowFirst: true)
                : SpotFor(work, n, middle, bounds);
            cmds.Add(new MoveNode { Id = n.Id, X = at.X, Y = at.Y });
            bounds[n.Id] = new Rect(at.X, at.Y, w, h);
            work = work with { Nodes = work.Nodes.Replace(n, n with { X = at.X, Y = at.Y }) };
        }
        return cmds.ToImmutable();
    }

    /// <summary>Moves for arranging every top-level node from scratch (as if the file had no positions).</summary>
    public static Batch ArrangeAll(Project p)
    {
        var cleared = p with { Nodes = [.. p.Nodes.Select(n => n.Parent is null ? n with { X = null, Y = null } : n)] };
        return new Batch { Commands = Commands(cleared), Name = "Arrange" };
    }

    public static Project Apply(Project p)
    {
        var cmds = Commands(p);
        if (cmds.IsEmpty) return p;
        var r = new Batch { Commands = cmds, Name = "Arrange" }.Apply(p);
        return r.Project ?? p;
    }

    private const double Grid = 8, FreeGap = 24, SearchStep = 32;

    /// <summary>
    /// Where a node added by clicking the palette goes (its top-left corner, on the 8 px grid), always on a free spot:
    /// a network card next to the last card of its tier, or below the lowest card of an earlier tier
    /// (internet → ISP box → firewall → switch → devices → servers); a panel below the other panels;
    /// anything else around <paramref name="center"/> (the middle of the view).
    /// </summary>
    /// <param name="bounds">Rectangles of the top-level nodes as drawn (null = laid out here).</param>
    public static Pt SpotFor(Project p, Node n, Pt center, IReadOnlyDictionary<string, Rect>? bounds = null)
    {
        var ctx = new RenderContext(p, new RenderOptions { Editor = true });
        var size = NodeRenderer.Render(ctx, n with { Id = "\u0001new", X = 0, Y = 0 });
        var (w, h) = (size.Width, size.Height);
        var placed = p.TopLevel.Where(x => x.X is not null && x.Y is not null)
            .Select(x => (Node: x, Rect: bounds is not null && bounds.TryGetValue(x.Id, out var r) ? r : NodeRenderer.Render(ctx, x).Bounds))
            .ToList();

        Pt want;
        var tier = Tier(n);
        var same = placed.Where(x => tier >= 0 && Tier(x.Node) == tier).ToList();
        var before = placed.Where(x => tier >= 0 && Tier(x.Node) >= 0 && Tier(x.Node) < tier).ToList();
        bool IsPanel(Node x) => x is TitleNode or VlanTableNode or LegendNode;
        var panels = placed.Where(x => IsPanel(n) && IsPanel(x.Node)).ToList();
        if (same.Count > 0)
        {
            var last = same.MaxBy(x => (x.Rect.Bottom, x.Rect.Right));
            want = new Pt(last.Rect.Right + NodeGap, last.Rect.Y);
        }
        else if (before.Count > 0)
        {
            var above = before.MaxBy(x => x.Rect.Bottom);
            want = new Pt(above.Rect.Cx - w / 2, above.Rect.Bottom + RowGap);
        }
        else if (panels.Count > 0)
        {
            var above = panels.MaxBy(x => x.Rect.Bottom);
            want = new Pt(above.Rect.X, above.Rect.Bottom + PanelGap);
        }
        else want = new Pt(center.X - w / 2, center.Y - h / 2);

        // areas sit behind cards: they only avoid other areas, cards only avoid cards
        var obstacles = placed.Where(x => x.Node is AreaNode == n is AreaNode).Select(x => x.Rect.Inflate(FreeGap)).ToList();
        // network cards keep to their row when the spot is taken (a device goes beside a server, not below it)
        return FreeSpot(new Pt(Snap(want.X), Snap(want.Y)), w, h, obstacles, rowFirst: same.Count + before.Count > 0);
    }

    private static double Snap(double v) => Math.Round(v / Grid) * Grid;

    /// <summary>
    /// The containers a nested node added by clicking the palette could go into when nothing that takes it is selected:
    /// servers, NAS boxes and clusters for a zone or an item, zones for a group (in diagram order). Any device takes items and zones,
    /// but these are the obvious hosts. With exactly one, the node goes there; with none or several, the editor asks the user.
    /// </summary>
    public static IReadOnlyList<string> ContainersFor(Project p, string kind) =>
    [
        .. p.Nodes.Where(n => kind switch
        {
            "zone" or "item" => n is DeviceNode { Role: "server" or "nas" or "cluster" },
            "group" => n is ZoneNode,
            _ => false,
        }).Select(n => n.Id),
    ];

    /// <summary>
    /// The free spot nearest to <paramref name="want"/>: first along the same row when <paramref name="rowFirst"/>,
    /// then in rings of candidates around it (below and right win ties).
    /// </summary>
    private static Pt FreeSpot(Pt want, double w, double h, List<Rect> obstacles, bool rowFirst)
    {
        bool Free(Pt at) => !obstacles.Any(o => o.Intersects(new Rect(at.X, at.Y, w, h)));
        if (Free(want)) return want;
        if (rowFirst)
            for (var i = 1; i <= 120; i++)
                foreach (var dx in new[] { i * SearchStep, -i * SearchStep })
                    if (want with { X = want.X + dx } is var at && Free(at)) return at;
        for (var ring = 1; ring <= 120; ring++)
        {
            var candidates = new List<(int I, int J)>();
            for (var i = -ring; i <= ring; i++)
            {
                candidates.Add((i, -ring));
                candidates.Add((i, ring));
            }
            for (var j = -ring + 1; j < ring; j++)
            {
                candidates.Add((-ring, j));
                candidates.Add((ring, j));
            }
            foreach (var (i, j) in candidates.OrderBy(c => c.I * c.I + c.J * c.J).ThenBy(c => -c.J).ThenBy(c => -c.I))
            {
                var at = new Pt(want.X + i * SearchStep, want.Y + j * SearchStep);
                if (Free(at)) return at;
            }
        }
        return want;
    }
}
