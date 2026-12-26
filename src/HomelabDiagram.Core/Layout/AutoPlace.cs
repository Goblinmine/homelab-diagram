using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Places top-level nodes that have no position yet (e.g. in a file an AI wrote): panels in a left column,
/// the network in tiers (internet → ISP box → firewall → switch → devices → servers → clusters → UPS / PDU), each tier centred, a long one in several lines.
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
        CardNode => -2,   // cards of your own: a column right of the network
        _ => -1,   // panels: left column
    };

    private static bool IsCloud(Node n) => n is DeviceNode { Role: "cloud" };

    /// <summary>Move commands for every unplaced top-level node (empty when all have positions).</summary>
    public static ImmutableList<Command> Commands(Project p) => Commands(p, null);

    /// <summary>
    /// With <paramref name="only"/>: moves that arrange just those top-level nodes as if nothing else were in the diagram
    /// (the content of one area), starting at the top left margin. Without: every unplaced node, below the placed ones.
    /// </summary>
    private static ImmutableList<Command> Commands(Project p, IReadOnlySet<string>? only)
    {
        var unplaced = p.TopLevel.Where(n => only?.Contains(n.Id) ?? (n.X is null || n.Y is null)).ToList();
        if (unplaced.Count == 0) return [];
        var measure = new Measure(p);
        var size = unplaced.ToDictionary(n => n.Id, n =>
        {
            var r = measure.Box(n);
            return (Width: r.W, Height: r.H);
        });

        var placed = only is not null ? [] : p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToList();
        // cards of your own go in a column right of the network, placed once the rows are (see Cards below)
        var cards = unplaced.Where(n => n is CardNode).ToList();
        unplaced = [.. unplaced.Where(n => n is not CardNode)];
        var startY = Margin;
        double? besidePanels = null;
        if (placed.Count > 0 && placed.All(n => n is TitleNode or VlanTableNode or LegendNode) && unplaced.All(n => Tier(n) >= 0))
        {
            // a new diagram's title and network table: the network goes to their right, from the top, as in a file laid out on open
            besidePanels = placed.Max(n => measure.Box(n).Right) + 80;
        }
        else if (placed.Count > 0)
        {
            var bottoms = placed.Select(n => measure.Box(n).Bottom);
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
            var obstacles = placed.Select(n => measure.Box(n).Inflate(FreeGap)).ToList();
            var at = new Pt(measure.Box(placedInternet).Right + NodeGap, placedInternet.Y!.Value);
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

        // what has a place so far: the placed nodes and those just put beside them
        Dictionary<string, Rect> Taken()
        {
            var t = placed.ToDictionary(n => n.Id, measure.Box);
            foreach (var m in cmds.OfType<MoveNode>())
                if (size.TryGetValue(m.Id, out var s)) t[m.Id] = new Rect(m.X, m.Y, s.Width, s.Height);
            return t;
        }

        // devices on Wi-Fi only go in their access point's row, right of it, so their links stay short (or below it, never left)
        var clients = WirelessClients(p, unplaced);
        var placedAps = clients.Where(c => only is null && p.Find(c.Value) is { X: not null, Y: not null }).GroupBy(c => c.Value).ToList();
        if (placedAps.Count > 0)
        {
            var taken = Taken();
            foreach (var g in placedAps)
            {
                foreach (var c in g)
                {
                    var (w, h) = size[c.Key];
                    var spot = WifiSpot(p, g.Key, w, h, taken);
                    cmds.Add(new MoveNode { Id = c.Key, X = spot.X, Y = spot.Y });
                    taken[c.Key] = new Rect(spot.X, spot.Y, w, h);
                }
            }
            unplaced = [.. unplaced.Where(n => !placedAps.Any(g => g.Any(c => c.Key == n.Id)))];
        }

        // a cluster whose nodes are placed goes below them, not below everything
        var clusters = only is null ? unplaced.Where(n => n is DeviceNode { Members.Count: > 0 }).ToList() : [];
        if (clusters.Count > 0)
        {
            var taken = Taken();
            foreach (var c in clusters)
            {
                var (w, h) = size[c.Id];
                if (BelowMembers(p, c, w, h, taken) is not { } spot) continue;
                cmds.Add(new MoveNode { Id = c.Id, X = spot.X, Y = spot.Y });
                taken[c.Id] = new Rect(spot.X, spot.Y, w, h);
                unplaced.Remove(c);
            }
        }
        var rowOf = unplaced.ToDictionary(n => n.Id, n => clients.TryGetValue(n.Id, out var ap) && unplaced.Any(u => u.Id == ap) ? Tier(p.Find(ap)!) : Tier(n));
        var rows = unplaced.Where(n => rowOf[n.Id] >= 0).GroupBy(n => rowOf[n.Id]).OrderBy(g => g.Key)
            .Select(g => WithClients(g.Where(n => !clients.ContainsKey(n.Id) || !g.Any(m => m.Id == clients[n.Id])).ToList(), g.ToList(), clients)).ToList();
        // the cards: from the top of what is placed now, right of everything (the panels, the rows, the cards already placed)
        void Cards(double x, double y)
        {
            foreach (var c in cards)
            {
                cmds.Add(new MoveNode { Id = c.Id, X = Math.Round(x), Y = Math.Round(y) });
                y += size[c.Id].Height + PanelGap;
            }
        }
        double RightOfAll(double min) => Taken().Values.Select(r => r.Right + 80).Append(min).Max();
        if (rows.Count == 0)
        {
            if (cards.Count > 0)
                Cards(only is null && placed.Count > 0 ? RightOfAll(Margin) : panels.Count > 0 ? Margin + leftW + 80 : Margin,
                    only is null && placed.Count > 0 ? placed.Min(n => measure.Box(n).Y) : startY);
            return cmds.ToImmutable();
        }
        var mainX = besidePanels ?? (panels.Count > 0 ? Margin + leftW + 80 : Margin);
        // in the internet's row only the internet nodes are centred; cloud hosts hang off to their right
        List<Node> Centred(List<Node> r) => r.Any(n => !IsCloud(n)) ? [.. r.Where(n => !IsCloud(n))] : r;
        double RowWidth(List<Node> r) => r.Sum(n => size[n.Id].Width) + NodeGap * (r.Count - 1);
        // each tier in one line, or in several where that would make the diagram far wider than a screen
        double LineH(List<Node> line) => line.Max(n => size[n.Id].Height) + RowGap + (line.Count > 2 ? 40 : 0);
        var lines = Wrap(rows, r => RowWidth(Centred(r)), LineH, mainX - Margin);
        var maxW = lines.Max(r => RowWidth(Centred(r)));
        var y = startY;
        foreach (var line in lines)
        {
            var x = mainX + (maxW - RowWidth(Centred(line))) / 2;
            foreach (var n in Centred(line).Concat(line.Except(Centred(line))))
            {
                cmds.Add(new MoveNode { Id = n.Id, X = Math.Round(x), Y = Math.Round(y) });
                x += size[n.Id].Width + NodeGap;
            }
            y += LineH(line);
        }
        if (cards.Count > 0) Cards(RightOfAll(mainX + maxW + 80), startY);
        return cmds.ToImmutable();
    }

    /// <summary>A diagram up to this wide, or up to this many times as wide as tall, keeps each tier in one line.</summary>
    private const double WrapWidth = 2600, WrapRatio = 2.2, ScreenRatio = 16 / 9.0;

    /// <summary>
    /// The tiers as lines: unchanged while the diagram isn't far wider than a screen; else long tiers are broken into lines of
    /// about the same width, as many as show the whole diagram largest on a 16:9 screen. The order stays. A tier with cloud
    /// hosts (the internet's) stays in one line.
    /// </summary>
    private static List<List<Node>> Wrap(List<List<Node>> tiers, Func<List<Node>, double> width, Func<List<Node>, double> height, double left)
    {
        double Wide(List<List<Node>> lines) => left + lines.Max(width);
        double Size(List<List<Node>> lines) => Math.Max(Wide(lines) / ScreenRatio, lines.Sum(height));
        if (Wide(tiers) <= Math.Max(WrapWidth, WrapRatio * tiers.Sum(height))) return tiers;

        List<List<Node>> Fill(List<Node> tier, double limit)
        {
            var lines = new List<List<Node>> { new() };
            foreach (var n in tier)
            {
                if (lines[^1].Count > 0 && width([.. lines[^1], n]) > limit) lines.Add([]);
                lines[^1].Add(n);
            }
            return lines;
        }
        // as many lines as the limit takes, then the narrowest limit with that many: no last line with one card left over
        List<List<Node>> Break(List<Node> tier, double limit)
        {
            if (tier.Any(IsCloud) || width(tier) <= limit) return [tier];
            var count = Fill(tier, limit).Count;
            var (lo, hi) = (0.0, limit);
            for (var i = 0; i < 16; i++)
            {
                var mid = (lo + hi) / 2;
                if (Fill(tier, mid).Count <= count) hi = mid;
                else lo = mid;
            }
            return Fill(tier, hi);
        }
        var widest = tiers.Max(width);
        var card = tiers.SelectMany(t => t).Max(n => width([n]));
        var best = tiers;
        for (var parts = 2; parts <= 40; parts++)
        {
            var limit = Math.Max(card, widest / parts);
            var lines = tiers.SelectMany(t => Break(t, limit)).ToList();
            if (Size(lines) < Size(best)) best = lines;
            if (limit <= card) break;
        }
        return best;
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
    /// panels' column: a device on Wi-Fi only goes right of its access point, or below it, never left (<see cref="WifiSpot"/>);
    /// a cluster whose nodes are placed goes below them (<see cref="BelowMembers"/>); a device whose only tie is an overlay network
    /// (Tailscale) goes next to a placed member of that network, the one nearest its own tier; a device cabled (or tunnelled)
    /// to a placed card goes near that upstream card (<see cref="NearUpstream"/>); anything else at the end of its tier's row,
    /// as a palette click would place it (<see cref="SpotFor"/>). With no card placed yet, everything is arranged as on open
    /// (<see cref="Commands(Project)"/>), right of a new diagram's title and network table.
    /// </summary>
    public static ImmutableList<Command> PlaceNew(Project p)
    {
        static bool IsPanel(Node n) => n is TitleNode or VlanTableNode or LegendNode or NoteNode or AreaNode or CardNode;
        var unplaced = p.TopLevel.Where(n => n.X is null || n.Y is null).ToList();
        if (unplaced.Count == 0) return [];
        if (!p.TopLevel.Any(n => !IsPanel(n) && n.X is not null && n.Y is not null) || unplaced.Any(IsPanel)) return Commands(p);
        var measure = new Measure(p);
        var bounds = p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToDictionary(n => n.Id, measure.Box);
        // a card with no tier placed before it starts from the middle of the cards (not the panels' corner)
        var cards = p.TopLevel.Where(n => !IsPanel(n) && bounds.ContainsKey(n.Id)).Select(n => bounds[n.Id]).ToList();
        var middle = new Pt((cards.Min(r => r.X) + cards.Max(r => r.Right)) / 2, (cards.Min(r => r.Y) + cards.Max(r => r.Bottom)) / 2);
        var cmds = ImmutableList.CreateBuilder<Command>();
        var work = p;
        foreach (var n in unplaced)
        {
            var size = measure.Box(n with { X = 0, Y = 0 });
            var (w, h) = (size.W, size.H);
            var obstacles = bounds.Values.Select(r => r.Inflate(FreeGap)).ToList();   // frames too: a card on one would be in that area
            Rect? beside = null;
            string? wifiFrom = null;
            var links = work.Links.Where(l => l.Touches(n.Id)).ToList();
            if (links.Count > 0 && links.All(l => l.Kind == LinkKind.Wireless) && links[0].Other(n.Id) is { } ap && bounds.ContainsKey(ap.Node))
                wifiFrom = ap.Node;
            else if (links.Count == 0 && n.OverlayIds.Count > 0)
                beside = work.TopLevel.Where(m => m.Id != n.Id && m.OverlayIds.Intersect(n.OverlayIds).Any() && bounds.ContainsKey(m.Id))
                    .OrderBy(m => Math.Abs(Tier(m) - Tier(n))).ThenByDescending(m => bounds[m.Id].Right)
                    .Select(m => (Rect?)bounds[m.Id]).FirstOrDefault();
            var cluster = BelowMembers(work, n, w, h, bounds);
            var up = beside is null && wifiFrom is null && cluster is null ? Upstream(work, n, links, bounds) : null;
            var at = cluster is { } c ? c
                : wifiFrom is not null ? WifiSpot(work, wifiFrom, w, h, bounds)
                : beside is { } b
                ? FreeSpot(new Pt(Snap(b.Right + NodeGap), Snap(b.Y)), w, h, obstacles, rowFirst: true)
                : up is not null ? NearUpstream(work, n, up, w, h, bounds, obstacles)
                : SpotFor(work, n, middle, bounds);
            cmds.Add(new MoveNode { Id = n.Id, X = at.X, Y = at.Y });
            bounds[n.Id] = new Rect(at.X, at.Y, w, h);
            work = work with { Nodes = work.Nodes.Replace(n, n with { X = at.X, Y = at.Y }) };
        }
        return cmds.ToImmutable();
    }

    private static bool IsPanelOrPlace(Node n) => n is TitleNode or VlanTableNode or LegendNode or NoteNode or AreaNode or CardNode;

    /// <summary>
    /// The placed card a new card hangs off: the other end of its first link (a cable, tunnel, Wi-Fi or console link; links
    /// where the new card is the downstream end first), as a top-level card. Null when none of them is placed.
    /// </summary>
    private static string? Upstream(Project p, Node n, List<Link> links, Dictionary<string, Rect> bounds) =>
        links.Where(l => l.Kind is LinkKind.Cable or LinkKind.Tunnel or LinkKind.Wireless or LinkKind.Console or LinkKind.Powerline)
            .OrderBy(l => l.B.Node == n.Id ? 0 : 1)
            .Select(l => l.Other(n.Id) is { } end ? DiagramLayout.TopLevelOf(p, end.Node) : null)
            .FirstOrDefault(id => id is not null && id != n.Id && bounds.ContainsKey(id) && p.Find(id) is { } c && !IsPanelOrPlace(c));

    /// <summary>
    /// Where a new card linked to a placed <paramref name="upstream"/> goes, so the cards behind one switch or router stay
    /// together and the tiers stay in order: right of the last card of its tier behind the same upstream; else in its tier's
    /// row, as near under the upstream as it is free; else in a new row below the upstream and the tiers before its own.
    /// Cards inside areas don't count for the rows.
    /// </summary>
    private static Pt NearUpstream(Project p, Node n, string upstream, double w, double h, Dictionary<string, Rect> bounds, List<Rect> obstacles)
    {
        var up = bounds[upstream];
        var frames = p.TopLevel.Where(x => x is AreaNode && bounds.ContainsKey(x.Id)).Select(x => bounds[x.Id]).ToList();
        var cards = p.TopLevel
            .Where(x => x.Id != n.Id && !IsPanelOrPlace(x) && bounds.TryGetValue(x.Id, out var r) && !frames.Any(f => f.Contains(new Pt(r.Cx, r.Cy))))
            .Select(x => (Node: x, Rect: bounds[x.Id])).ToList();
        var tier = Tier(n);
        var same = cards.Where(c => Tier(c.Node) == tier).ToList();
        var siblings = same.Where(c => c.Node.Id != upstream && p.Links.Any(l => l.Touches(c.Node.Id) && l.Touches(upstream))).ToList();
        Pt want;
        if (siblings.Count > 0)
        {
            var last = siblings.MaxBy(c => c.Rect.Right);
            want = new Pt(last.Rect.Right + NodeGap, last.Rect.Y);
        }
        else if (same.Count > 0)
            want = new Pt(up.Cx - w / 2, same.MinBy(c => Math.Abs(c.Rect.Cx - up.Cx)).Rect.Y);
        else
        {
            var before = cards.Where(c => Tier(c.Node) >= 0 && Tier(c.Node) < tier).Select(c => c.Rect.Bottom).DefaultIfEmpty(up.Bottom).Max();
            want = new Pt(up.Cx - w / 2, Math.Max(before, up.Bottom) + RowGap);
        }
        return FreeSpot(new Pt(Snap(want.X), Snap(want.Y)), w, h, obstacles, rowFirst: true);
    }

    /// <summary>
    /// Moves for arranging every top-level node from scratch (as if the file had no positions). With areas (rooms, racks,
    /// sites), what is inside each area stays inside it: the nodes outside any area are arranged first, at the top left, and the
    /// outermost areas are packed around them, without big holes and about half as wide again as they are tall: the area with
    /// the ISP box, firewall or switch first, next to the rest, then the others, tallest first. Inside an area its own cards
    /// are arranged in tiers as usual, the areas inside it packed below them, and the frame is resized around its content (an
    /// empty area keeps its size). Locked nodes stay where they are, and so does what is in a locked area; the rest is arranged
    /// without them and then moved down, as a whole, as far as it takes to keep clear of them. Links between cards that moved
    /// lose their hand-made routes (their old corners no longer fit) and are routed automatically again.
    /// </summary>
    /// <param name="areas">Which area each node is in, from the editor's layout; null = worked out here.</param>
    public static Batch ArrangeAll(Project p, AreaMap? areas = null)
    {
        var withAreas = p.TopLevel.Any(n => n is AreaNode);
        var map = withAreas ? areas ?? Areas.Of(p) : AreaMap.Empty;
        var pinned = Pinned(p, map);
        ImmutableList<Command> cmds;
        if (!withAreas)
        {
            if (pinned.Count > 0)
                cmds = ClearOf(p, Commands(p, p.TopLevel.Where(n => !pinned.Contains(n.Id)).Select(n => n.Id).ToHashSet()), pinned);
            else
            {
                var cleared = p with { Nodes = [.. p.Nodes.Select(n => n.Parent is null ? n with { X = null, Y = null } : n)] };
                cmds = Commands(cleared);
            }
            return new Batch { Commands = WithFreshRoutes(p, cmds), Name = "Arrange" };
        }
        var arranger = new Arranger(p, map, pinned);
        var outside = p.TopLevel.Where(n => n is not AreaNode && map.AreaOf(n.Id) is null && !pinned.Contains(n.Id)).ToList();
        var outer = p.TopLevel.OfType<AreaNode>().Where(a => map.AreaOf(a.Id) is null && !pinned.Contains(a.Id)).ToList();
        var all = arranger.Layout(outside, outer, AreaGap);
        var moves = p.TopLevel.Where(n => all.ContainsKey(n.Id))
            .Select(n => (Command)new MoveNode { Id = n.Id, X = Math.Round(Margin + all[n.Id].X), Y = Math.Round(Margin + all[n.Id].Y) });
        // the frames' sizes first, then every move, in file order
        cmds = ClearOf(p, [.. arranger.Sizes, .. moves], pinned);
        return new Batch { Commands = WithFreshRoutes(p, cmds), Name = "Arrange" };
    }

    /// <summary>
    /// Arranges what is in one area (a room, a rack, a site) as <see cref="ArrangeAll"/> does inside a frame: its cards in
    /// tiers, the areas inside it below them, the frame fitted around them with its top left corner where it was. When the frame
    /// then runs into a neighbour in the area around it, that area is arranged instead (and so on outwards); else the areas
    /// around it grow to hold it. Locked cards in it stay. Links between cards that moved are routed automatically again.
    /// Empty when the area is locked or there is nothing in it to arrange.
    /// </summary>
    /// <param name="map">Which area each node is in.</param>
    public static Batch ArrangeArea(Project p, AreaMap map, string areaId)
    {
        if (p.Find(areaId) is not AreaNode { X: not null, Y: not null } target) throw new ArgumentException($"{areaId} is not a placed area", nameof(areaId));
        var pinned = Pinned(p, map);
        if (pinned.Contains(target.Id)) return new Batch { Name = "Arrange" };
        var measure = new Measure(p);
        Rect Box(string id) => p.Find(id) is AreaNode a ? Areas.Frame(a) : measure.Box(p.Find(id)!);
        for (var guard = 0; guard < 64; guard++)
        {
            var arranger = new Arranger(p, map, pinned);
            var (inside, fw, fh) = arranger.Frame(target);
            var cmds = new List<Command>(arranger.Sizes);
            foreach (var n in p.TopLevel.Where(n => inside.ContainsKey(n.Id)))
                cmds.Add(new MoveNode { Id = n.Id, X = Math.Round(target.X!.Value + inside[n.Id].X), Y = Math.Round(target.Y!.Value + inside[n.Id].Y) });
            // up the areas around it: one that now overlaps a neighbour there is arranged as a whole instead; else they grow
            var (child, childId) = (new Rect(target.X!.Value, target.Y!.Value, fw, fh), target.Id);
            AreaNode? escalate = null;
            for (var up = map.AreaOf(childId); up is not null && p.Find(up) is AreaNode around; up = map.AreaOf(up))
            {
                var hit = map.Children(up).Where(id => id != childId && !inside.ContainsKey(id) && p.Find(id) is not null)
                    .Any(id => Box(id).Intersects(child.Inflate(FreeGap)));
                if (hit)
                {
                    if (!pinned.Contains(up)) escalate = around;
                    break;
                }
                var f = Areas.Frame(around);
                var (w, h) = (Math.Max(f.W, Up(child.Right + Areas.Pad - f.X)), Math.Max(f.H, Up(child.Bottom + Areas.Pad - f.Y)));
                if ((w == f.W && h == f.H) || pinned.Contains(up)) break;
                cmds.Add(new SetNodeProps { Id = up, Props = new System.Text.Json.Nodes.JsonObject { ["w"] = w, ["h"] = h } });
                (child, childId) = (f with { W = w, H = h }, up);
            }
            if (escalate is not null)
            {
                target = escalate;
                continue;
            }
            var inArea = map.Inside(target.Id).Where(pinned.Contains).ToHashSet();
            return new Batch { Commands = WithFreshRoutes(p, ClearOf(p, cmds, inArea)), Name = "Arrange" };
        }
        return new Batch { Name = "Arrange" };
    }

    /// <summary>Locked top-level nodes, and everything in a locked area.</summary>
    private static HashSet<string> Pinned(Project p, AreaMap map)
    {
        var pinned = p.TopLevel.Where(Locks.IsPinned).Select(n => n.Id).ToHashSet();
        foreach (var a in pinned.Where(id => p.Find(id) is AreaNode).ToList()) pinned.UnionWith(map.Inside(a));
        return pinned;
    }

    /// <summary>
    /// <paramref name="cmds"/> (moves and frame sizes) and, after them, a reset of the hand-made route of every link with an end
    /// on a card that moves: its old corners and sides no longer fit, so it is routed automatically again.
    /// </summary>
    public static ImmutableList<Command> WithFreshRoutes(Project p, IReadOnlyList<Command> cmds)
    {
        var moved = cmds.OfType<MoveNode>().Where(m => p.Find(m.Id) is { } n && (n.X != m.X || n.Y != m.Y)).Select(m => m.Id).ToHashSet();
        var resets = p.Links.Where(l => l.Manual && (moved.Contains(DiagramLayout.TopLevelOf(p, l.A.Node)) || moved.Contains(DiagramLayout.TopLevelOf(p, l.B.Node))))
            .Select(l => (Command)new SetLinkRoute { Id = l.Id });
        return [.. cmds, .. resets];
    }

    /// <summary>
    /// Lays out top-level nodes and areas from scratch, for <see cref="ArrangeAll"/> and <see cref="ArrangeArea"/>: positions
    /// relative to the top left corner of what is laid out, and the frames' new sizes (<see cref="Sizes"/>).
    /// </summary>
    private sealed class Arranger(Project p, AreaMap map, IReadOnlySet<string> pinned)
    {
        private readonly Measure _measure = new(p);

        /// <summary>The frames' new sizes, as they are worked out (inner frames first).</summary>
        public List<Command> Sizes { get; } = [];

        /// <summary>
        /// <paramref name="cards"/> in tiers at the top left, and the <paramref name="areas"/> (each with its content) packed
        /// around them: positions of everything, relative to the top left corner.
        /// </summary>
        public Dictionary<string, Pt> Layout(List<Node> cards, List<AreaNode> areas, double gap)
        {
            var pos = new Dictionary<string, Pt>();
            var blocks = new List<(string? Id, double W, double H, Dictionary<string, Pt> Inside)>();
            if (cards.Count > 0)
            {
                var (at, w, h) = Tiers(cards);
                blocks.Add((null, w, h, at));
            }
            // the area with the edge or the core of the network (ISP box, firewall, switch) next to the rest, then the
            // others, tallest first
            var frames = areas.Select((a, i) =>
            {
                var (inside, fw, fh) = Frame(a);
                var core = map.Inside(a.Id).Select(p.Find).OfType<Node>().Select(Tier).Where(t => t is >= 1 and <= 3).DefaultIfEmpty(99).Min();
                return (Area: a, W: fw, H: fh, Inside: inside, Core: core, I: i);
            }).OrderBy(f => f.Core).ThenByDescending(f => f.H).ThenBy(f => f.I).ToList();
            foreach (var f in frames) blocks.Add((f.Area.Id, f.W, f.H, f.Inside));
            var placed = Pack([.. blocks.Select(b => (b.W, b.H))], gap);
            for (var i = 0; i < blocks.Count; i++)
            {
                var (x, y) = (placed[i].X, placed[i].Y);
                if (blocks[i].Id is { } id) pos[id] = new Pt(x, y);
                foreach (var (n, pt) in blocks[i].Inside) pos[n] = new Pt(x + pt.X, y + pt.Y);
            }
            return pos;
        }

        /// <summary>Cards in tiers (<see cref="Commands(Project, IReadOnlySet{string})"/>): positions relative to the top left corner, and the size.</summary>
        private (Dictionary<string, Pt> At, double W, double H) Tiers(List<Node> cards)
        {
            var pos = new Dictionary<string, Pt>();
            double w = 0, h = 0;
            var moves = Commands(p, cards.Select(n => n.Id).ToHashSet()).OfType<MoveNode>().ToList();
            if (moves.Count == 0) return (pos, 0, 0);
            var (x0, y0) = (moves.Min(m => m.X), moves.Min(m => m.Y));
            foreach (var m in moves)
            {
                pos[m.Id] = new Pt(m.X - x0, m.Y - y0);
                var r = _measure.Box(p.Find(m.Id)!);
                (w, h) = (Math.Max(w, m.X - x0 + r.W), Math.Max(h, m.Y - y0 + r.H));
            }
            return (pos, w, h);
        }

        /// <summary>An area with its content arranged inside: positions relative to the frame, and the frame's size.</summary>
        public (Dictionary<string, Pt> At, double W, double H) Frame(AreaNode a)
        {
            var content = map.Children(a.Id).Where(id => !pinned.Contains(id)).Select(p.Find).OfType<Node>().ToList();
            var size = Areas.Frame(a);
            if (content.Count == 0) return ([], size.W, size.H);
            var inside = Layout([.. content.Where(n => n is not AreaNode)], [.. content.OfType<AreaNode>()], NodeGap);
            var (w, h) = (0.0, 0.0);
            foreach (var (id, pt) in inside)
            {
                var r = p.Find(id) is AreaNode inner ? InnerSize(inner) : _measure.Box(p.Find(id)!);
                (w, h) = (Math.Max(w, pt.X + r.W), Math.Max(h, pt.Y + r.H));
            }
            var (fw, fh) = (Math.Max(Snap(w + 2 * Areas.Pad), 240), Snap(h + Areas.Head + Areas.Pad));
            Sizes.Add(new SetNodeProps { Id = a.Id, Props = new System.Text.Json.Nodes.JsonObject { ["w"] = fw, ["h"] = fh } });
            return (inside.ToDictionary(kv => kv.Key, kv => new Pt(kv.Value.X + Areas.Pad, kv.Value.Y + Areas.Head)), fw, fh);
        }

        /// <summary>An inner area's size as just worked out (its last <see cref="Sizes"/> entry), else as it is.</summary>
        private Rect InnerSize(AreaNode a)
        {
            var f = Areas.Frame(a);
            return Sizes.OfType<SetNodeProps>().LastOrDefault(s => s.Id == a.Id) is { } s ? f with { W = (double)s.Props["w"]!, H = (double)s.Props["h"]! } : f;
        }
    }

    /// <summary>How much wider than tall a packed diagram should be (about a screen's shape).</summary>
    private const double Aspect = 1.6;

    /// <summary>
    /// Packs blocks (the first one at the top left corner) without big holes: each in turn at the highest free spot from the
    /// left, within a width limit; of several limits, the one whose result is smallest and nearest to <see cref="Aspect"/>.
    /// </summary>
    private static List<Pt> Pack(IReadOnlyList<(double W, double H)> items, double gap)
    {
        if (items.Count == 0) return [];
        var widest = items.Max(i => i.W);
        var sum = items.Sum(i => i.W + gap) - gap;
        var area = items.Sum(i => (i.W + gap) * (i.H + gap));
        var limits = new SortedSet<double> { widest, sum };
        foreach (var k in (ReadOnlySpan<double>)[0.8, 1.0, 1.15, 1.3, 1.5, 1.75, 2.0, 2.4, 3.0])
            limits.Add(Math.Clamp(Math.Round(Math.Sqrt(area * Aspect) * k), widest, sum));
        // the first block and each other one beside it
        foreach (var i in items.Skip(1)) limits.Add(Math.Min(sum, items[0].W + gap + i.W));
        List<Pt>? best = null;
        var bestCost = double.MaxValue;
        foreach (var limit in limits)
        {
            var at = Shelve(items, limit, gap);
            var (w, h) = (items.Select((x, i) => at[i].X + x.W).Max(), items.Select((x, i) => at[i].Y + x.H).Max());
            var cost = w * h * (1 + 0.6 * Math.Abs(Math.Log(w / Math.Max(1, h) / Aspect)));
            if (cost < bestCost - 0.5) (bestCost, best) = (cost, at);
        }
        return best!;
    }

    /// <summary>Each block at the highest spot within <paramref name="limit"/> where it touches no block placed before (then
    /// the leftmost): the free spots are at the left edge and right of a placed block.</summary>
    private static List<Pt> Shelve(IReadOnlyList<(double W, double H)> items, double limit, double gap)
    {
        var placed = new List<Rect>();
        var at = new List<Pt>();
        foreach (var (w, h) in items)
        {
            Pt? best = null;
            foreach (var x in placed.Select(r => r.Right + gap).Prepend(0).Distinct())
            {
                if (x > 0 && x + w > limit + 0.5) continue;
                // as high as it fits: below the blocks it would touch, tried from the top
                var ys = placed.Where(r => r.X < x + w + gap && r.Right + gap > x).Select(r => r.Bottom + gap).Prepend(0).Order();
                foreach (var y in ys)
                {
                    var box = new Rect(x, y, w, h);
                    if (placed.Any(r => r.Inflate(gap / 2).Intersects(box.Inflate(gap / 2 - 0.5)))) continue;
                    if (best is not { } b || y < b.Y - 0.5 || (Math.Abs(y - b.Y) <= 0.5 && x < b.X)) best = new Pt(x, y);
                    break;
                }
            }
            var spot = best ?? new Pt(0, placed.Select(r => r.Bottom + gap).DefaultIfEmpty(0).Max());
            placed.Add(new Rect(spot.X, spot.Y, w, h));
            at.Add(spot);
        }
        return at;
    }

    /// <summary>
    /// The arrangement <paramref name="cmds"/> (frame sizes and moves) moved down, all by the same amount, just far enough that
    /// nothing it places lies on one of the <paramref name="pinned"/> nodes (locked, or in a locked area), which stay put.
    /// </summary>
    private static ImmutableList<Command> ClearOf(Project p, IReadOnlyList<Command> cmds, IReadOnlySet<string> pinned)
    {
        if (pinned.Count == 0) return [.. cmds];
        var measure = new Measure(p);
        Rect Box(Node n) => n is AreaNode a ? Areas.Frame(a) : measure.Box(n);
        var sized = cmds.OfType<SetNodeProps>().GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Last().Props);
        var placed = cmds.OfType<MoveNode>().Select(m =>
        {
            var r = Box(p.Find(m.Id)!);
            if (sized.TryGetValue(m.Id, out var size)) r = r with { W = (double?)size["w"] ?? r.W, H = (double?)size["h"] ?? r.H };
            return r with { X = m.X, Y = m.Y };
        }).ToList();
        var fixedRects = pinned.Select(p.Find).OfType<Node>().Where(n => n.X is not null && n.Y is not null).Select(n => Box(n).Inflate(FreeGap)).ToList();
        bool Clear(double dy) => !placed.Any(r => fixedRects.Any(f => f.Intersects(r.Offset(0, dy))));
        var dy = fixedRects.SelectMany(f => placed.Select(r => Up(f.Bottom - r.Y))).Where(d => d > 0).Distinct().Order().Prepend(0).First(Clear);
        return dy == 0 ? [.. cmds] : [.. cmds.Select(c => c is MoveNode m ? m with { Y = m.Y + dy } : c)];
    }

    /// <summary>Room between areas (inside a frame: <see cref="Areas.Head"/> and <see cref="Areas.Pad"/>).</summary>
    private const double AreaGap = 96;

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
    /// anything else around <paramref name="center"/> (the middle of the view). Areas (rooms, racks, sites) are taken space:
    /// the new node lands outside every frame, and the cards inside them don't count for where its row is.
    /// </summary>
    /// <param name="bounds">Rectangles of the top-level nodes as drawn (null = laid out here).</param>
    public static Pt SpotFor(Project p, Node n, Pt center, IReadOnlyDictionary<string, Rect>? bounds = null)
    {
        var measure = new Measure(p);
        var size = measure.Box(n with { Id = "\u0001new", X = 0, Y = 0 });
        var (w, h) = (size.W, size.H);
        var placed = Placed(p, measure, bounds);
        var frames = placed.Where(x => x.Node is AreaNode).Select(x => x.Rect).ToList();
        var outside = placed.Where(x => x.Node is not AreaNode && !frames.Any(f => f.Contains(new Pt(x.Rect.Cx, x.Rect.Cy)))).ToList();

        Pt want;
        var tier = Tier(n);
        var same = outside.Where(x => tier >= 0 && Tier(x.Node) == tier).ToList();
        var before = outside.Where(x => tier >= 0 && Tier(x.Node) >= 0 && Tier(x.Node) < tier).ToList();
        bool IsPanel(Node x) => x is TitleNode or VlanTableNode or LegendNode;
        var panels = outside.Where(x => IsPanel(n) && IsPanel(x.Node)).ToList();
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

        // a card on a frame would be in that area, and an area on cards would hold them: both avoid everything
        var obstacles = placed.Select(x => x.Rect.Inflate(FreeGap)).ToList();
        // network cards keep to their row when the spot is taken (a device goes beside a server, not below it)
        return FreeSpot(new Pt(Snap(want.X), Snap(want.Y)), w, h, obstacles, rowFirst: same.Count + before.Count > 0);
    }

    /// <summary>
    /// Adding a node into an area (a palette click while the area is selected): the first free spot inside the frame below
    /// its name, row by row, or else below what is in it; the frame grows to hold the node, in the same step.
    /// </summary>
    /// <param name="bounds">Rectangles of the top-level nodes as drawn (null = laid out here).</param>
    public static Batch AddInto(Project p, Node n, string area, IReadOnlyDictionary<string, Rect>? bounds = null)
    {
        if (p.Find(area) is not AreaNode { X: not null, Y: not null } a) throw new ArgumentException($"{area} is not a placed area", nameof(area));
        var measure = new Measure(p);
        var size = measure.Box(n with { Id = "\u0001new", X = 0, Y = 0 });
        var (at, grow) = SpotIn(p, measure, a, size.W, size.H, bounds, new HashSet<string>());
        var cmds = ImmutableList.Create<Command>(new AddNode { Node = n with { X = at.X, Y = at.Y } });
        return new Batch { Commands = grow is null ? cmds : cmds.Add(grow), Name = "Add" };
    }

    /// <summary>
    /// Moving a placed top-level card into an area (an area takes what is inside it along): the area's content, the card with
    /// it, is arranged in tiers inside the frame (<see cref="ArrangeArea"/>), so cards moved in one by one end up in order (the
    /// ISP box above the firewall above the switch above the servers) rather than where there was room.
    /// </summary>
    /// <param name="map">Which area each card is in now (an area's content moves with it).</param>
    public static Batch MoveInto(Project p, AreaMap map, string id, string area)
    {
        if (p.Find(area) is not AreaNode { X: not null, Y: not null } a) throw new ArgumentException($"{area} is not a placed area", nameof(area));
        if (p.Find(id) is not { Parent: null, X: not null, Y: not null }) throw new ArgumentException($"{id} is not a placed top-level node", nameof(id));
        return ArrangeArea(p, map.With(id, area, a), area) with { Name = "Move into" };
    }

    /// <summary>
    /// The first free spot for a w × h card inside an area's frame, below its name, row by row, or else below what is in it
    /// (<paramref name="except"/> is not in the way), and the command that grows the frame to hold it (null when it fits or
    /// the frame is locked).
    /// </summary>
    private static (Pt At, Command? Grow) SpotIn(Project p, Measure measure, AreaNode a, double w, double h, IReadOnlyDictionary<string, Rect>? bounds, IReadOnlySet<string> except)
    {
        var f = Areas.Frame(a);
        // what is in the frame (cards and smaller areas); the area itself and those around it are not in the way
        var inside = Placed(p, measure, bounds)
            .Where(x => x.Node.Id != a.Id && !except.Contains(x.Node.Id) && !(x.Node is AreaNode && x.Rect.W * x.Rect.H >= f.W * f.H)
                        && f.Contains(new Pt(x.Rect.Cx, x.Rect.Cy)))
            .Select(x => x.Rect).ToList();
        var obstacles = inside.Select(r => r.Inflate(FreeGap)).ToList();
        bool Free(double x, double y) => !obstacles.Any(o => o.Intersects(new Rect(x, y, w, h)));

        var (x0, y0) = (Snap(f.X + Areas.Pad), Snap(f.Y + Areas.Head));
        Pt? spot = null;
        for (var y = y0; spot is null && y + h <= f.Bottom - Areas.Pad; y += SearchStep)
            for (var x = x0; x + w <= f.Right - Areas.Pad; x += SearchStep)
                if (Free(x, y))
                {
                    spot = new Pt(x, y);
                    break;
                }
        var at = spot ?? new Pt(x0, inside.Count == 0 ? y0 : Up(inside.Max(r => r.Bottom) + NodeGap));

        var (fw, fh) = (Math.Max(f.W, Up(at.X + w + Areas.Pad - f.X)), Math.Max(f.H, Up(at.Y + h + Areas.Pad - f.Y)));
        var grow = (fw > f.W || fh > f.H) && !Locks.IsLocked(a)   // a locked frame keeps its size
            ? new SetNodeProps { Id = a.Id, Props = new System.Text.Json.Nodes.JsonObject { ["w"] = fw, ["h"] = fh } }
            : null;
        return (at, grow);
    }

    private static List<(Node Node, Rect Rect)> Placed(Project p, Measure measure, IReadOnlyDictionary<string, Rect>? bounds) =>
        [.. p.TopLevel.Where(x => x.X is not null && x.Y is not null)
            .Select(x => (Node: x, Rect: bounds is not null && bounds.TryGetValue(x.Id, out var r) ? r : measure.Box(x)))];

    /// <summary>
    /// A card's rectangle as placing cards counts it: the larger of the card as the canvas draws it (unredacted, unless the
    /// redacted preview is on) and as a redacted export draws it (no fields shown on cards; the domain, SSID names and public
    /// addresses replaced, which can be longer), so it clears its neighbours in both.
    /// </summary>
    private sealed class Measure(Project p)
    {
        private readonly RenderContext _plain = new(p, new RenderOptions { Editor = true, Redacted = false });
        private readonly RenderContext _redacted = new(p, new RenderOptions { Editor = true, Redacted = true });

        public Rect Box(Node n)
        {
            var (a, b) = (NodeRenderer.Render(_plain, n).Bounds, NodeRenderer.Render(_redacted, n).Bounds);
            return a with { W = Math.Max(a.W, b.W), H = Math.Max(a.H, b.H) };
        }
    }

    private static double Snap(double v) => Math.Round(v / Grid) * Grid;
    private static double Up(double v) => Math.Ceiling(v / Grid) * Grid;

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
    /// Where a cluster card goes when its nodes are placed: centred below them (the clusters' tier is below the servers'), or
    /// on the free spot nearest to that (below the frame when the nodes are in an area). A node that is a VM counts as its
    /// host's card. Null for anything else, and for a cluster none of whose nodes is placed.
    /// </summary>
    /// <param name="placed">Rectangles of the placed top-level nodes.</param>
    private static Pt? BelowMembers(Project p, Node n, double w, double h, IReadOnlyDictionary<string, Rect> placed)
    {
        if (n is not DeviceNode { Members: { Count: > 0 } members }) return null;
        var hosts = members.Where(m => p.Find(m) is not null).Select(m => DiagramLayout.TopLevelOf(p, m)).Distinct()
            .Where(id => id != n.Id && placed.ContainsKey(id) && p.Find(id) is { } c && !IsPanelOrPlace(c))
            .Select(id => placed[id]).ToList();
        if (hosts.Count == 0) return null;
        var want = new Pt((hosts.Min(r => r.X) + hosts.Max(r => r.Right)) / 2 - w / 2, hosts.Max(r => r.Bottom) + RowGap);
        return FreeSpot(new Pt(Snap(want.X), Snap(want.Y)), w, h, [.. placed.Values.Select(r => r.Inflate(FreeGap))], rowFirst: false);
    }

    /// <summary>
    /// Where a new Wi-Fi client of the access point <paramref name="ap"/> goes, never left of it: in the access point's row,
    /// right after it and its clients there, or in a row below it, from its left edge, again after its clients there; whichever
    /// is nearer, counting the way past other cards and frames (rooms, racks) and, double, the way down (a client stays in its
    /// access point's tier unless there is room much nearer below it), so its link stays short. The access point's own clients
    /// cost nothing to pass, so its clients form rows; ties go to its own row, then the upper row.
    /// </summary>
    /// <param name="placed">Rectangles of the placed top-level nodes, the access point among them.</param>
    private static Pt WifiSpot(Project p, string ap, double w, double h, IReadOnlyDictionary<string, Rect> placed)
    {
        var a = placed[ap];
        var own = p.Links.Where(l => l.Kind == LinkKind.Wireless && l.Touches(ap)).Select(l => l.Other(ap)?.Node).OfType<string>().ToHashSet();
        var clients = new List<Rect>();
        var others = new List<Rect>();
        foreach (var (id, r) in placed)
            (own.Contains(id) && id != ap ? clients : others).Add(r.Inflate(FreeGap));

        // the free spot in the row at y from x0 rightwards and its cost (the way past anything but its own clients), if below budget
        (Pt At, double Cost)? InRow(double y, double x0, double budget)
        {
            var cost = 0.0;
            for (var x = x0; cost < budget && x < x0 + 400 * SearchStep; x += SearchStep)
            {
                var r = new Rect(x, y, w, h);
                if (others.Any(o => o.Intersects(r))) cost += SearchStep;
                else if (!clients.Any(o => o.Intersects(r))) return (new Pt(x, y), cost);
            }
            return null;
        }

        var best = InRow(Snap(a.Y), Up(a.Right + NodeGap), double.MaxValue);
        var (left, top) = (Up(a.X), Up(a.Bottom + NodeGap));
        for (var j = 0; j < 400; j++)
        {
            var down = j * SearchStep;
            var budget = (best?.Cost ?? double.MaxValue) - 2 * down;
            if (budget <= 0) break;
            if (InRow(top + down, left, budget) is { } below) best = (below.At, 2 * down + below.Cost);
        }
        return best?.At ?? new Pt(Up(a.Right + NodeGap), Snap(a.Y));
    }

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
