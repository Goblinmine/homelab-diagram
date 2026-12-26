using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Mcp;

/// <summary>
/// The bodies of the read tools (get_overview, find, get_node, get_problems, render). They change nothing and answer text for
/// the model in the project file's vocabulary (ids, network keys, kinds, item types), in English. Bad arguments throw
/// <see cref="ArgumentException"/>, which <see cref="McpTools.Run"/> turns into an error result.
/// </summary>
internal static class ReadTools
{
    // ------------------------------------------------------------------ get_overview

    /// <summary>get_overview: the title, the networks, an outline of every card and what runs in it, areas, counts, problems.</summary>
    public static ToolOutcome Overview(JsonObject args, ToolContext ctx)
    {
        var p = ctx.Project;
        var under = Str(args, "under");
        var limit = Int(args, "limit", 300, 1, 2000);
        Node? root = null;
        if (under is not null && (root = p.Find(under)) is null) return ToolOutcome.Fail(Unknown(p, under, "node"));

        var o = new Outline(ctx, limit);
        var sb = new StringBuilder(Header(ctx));
        if (root is null)
        {
            sb.Append('\n').Append(Networks(p, o.Rows));
            if (p.Ssids.Count > 0) sb.Append('\n').Append(SsidList(p));
            if (p.LinkTypes.Count > 0) sb.Append('\n').Append(LinkTypes(p));
            if (p.PortTypes.Count > 0) sb.Append('\n').Append(PortTypes(p));
            sb.Append('\n').Append(Outline.Legend).Append('\n');
            foreach (var row in o.Rows.Values.Where(r => r.Node.Parent is null)) o.Walk(row.Node, 0);
            // what isn't inside a card: a missing parent, or an item in an area or a note
            var stray = p.Nodes.Where(n => n is DeviceNode or InternetNode or ItemNode or ZoneNode or GroupNode && !o.Seen(n.Id)
                                           && (n.Parent is null || p.Find(n.Parent) is null or not (DeviceNode or InternetNode or ZoneNode or GroupNode))).ToList();
            if (stray.Count > 0)
            {
                o.Text("Not inside a device (a missing or wrong parent; see get_problems):");
                foreach (var n in stray) o.Walk(n, 1);
            }
            sb.Append(o.Done());
            sb.Append(Others(p, o.Areas));
            sb.Append('\n').Append(Counts(p));
            var problems = Problems.Check(p).Count;
            sb.Append('\n').Append(problems == 0 ? "Problems: none." : $"Problems: {problems} (get_problems lists them).");
        }
        else
        {
            sb.Append("\nOnly ").Append(root.Id).Append(" and what is in it.\n").Append(Outline.Legend).Append('\n');
            if (root is AreaNode area) o.WalkArea(area, 0);
            else o.Walk(root, 0);
            sb.Append(o.Done());
        }
        return ToolOutcome.Read(sb.ToString().TrimEnd());
    }

    private static string Header(ToolContext ctx)
    {
        var p = ctx.Project;
        var sb = new StringBuilder();
        sb.Append('"').Append(p.Meta.Title).Append("\" · file ").Append(ctx.FileName ?? "not saved yet");
        if (p.Meta.Labels.Count > 0) sb.Append(" · labels: ").AppendJoin(", ", p.Meta.Labels);
        if (!string.IsNullOrWhiteSpace(p.Meta.Domain)) sb.Append(" · domain ").Append(p.Meta.Domain.Trim());
        if (p.Meta.OtherDomains is { Count: > 0 } others) sb.Append(" · other domains ").AppendJoin(", ", others);
        if (!string.IsNullOrWhiteSpace(p.Meta.LocalDomain)) sb.Append(" · local domain ").Append(p.Meta.LocalDomain.Trim());
        if (p.HiddenLayers is { Count: > 0 } hidden) sb.Append(" · hidden layers: ").AppendJoin(", ", hidden.Select(KindName));
        if (p.HiddenLinkTypes is { Count: > 0 } types) sb.Append(" · hidden link types: ").AppendJoin(", ", types);
        return sb.Append('\n').ToString();
    }

    /// <summary>The project's SSIDs: key, name, network and who broadcasts each.</summary>
    private static string SsidList(Project p)
    {
        var sb = new StringBuilder("SSIDs (a device broadcasts one with {\"id\": key} in its ssids; change its name or network with apply_commands setSsid, for all its devices; key: name · network · devices):\n");
        foreach (var s in p.Ssids)
        {
            var on = string.Join(", ", s.Vlans.Prepend(s.Vlan).OfType<string>());
            var senders = string.Join(", ", Commands.ProjectSsids.Senders(p, s.Id).Select(d => d.Id));
            sb.Append($"{s.Id}: {s.Name} · {(on.Length == 0 ? "no network" : on)} · {(senders.Length == 0 ? "none" : senders)}\n");
        }
        return sb.ToString();
    }

    /// <summary>The project's link types: key, name, look, and how many links use each.</summary>
    private static string LinkTypes(Project p)
    {
        var sb = new StringBuilder("Link types (connect with kind console and type = the key; key: name · look · links):\n");
        foreach (var t in p.LinkTypes)
        {
            var marks = string.Join(", ", new[] { t.Start != LinkEndMark.None ? $"{Word(t.Start)} at a" : null, t.End != LinkEndMark.None ? $"{Word(t.End)} at b" : null }.OfType<string>());
            sb.Append(CultureInfo.InvariantCulture, $"{t.Id}: {t.Name} · {Word(t.Pattern)} {t.Color} {t.Width} px");
            if (marks.Length > 0) sb.Append(", ").Append(marks);
            sb.Append(CultureInfo.InvariantCulture, $" · {p.Links.Count(l => p.TypeOf(l) == t)}\n");
        }
        return sb.ToString();
        static string Word<T>(T e) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(e.ToString());
    }

    private static string PortTypes(Project p)
    {
        var sb = new StringBuilder("Port types (a port with portType = the key, and type other, is drawn with its picture; key: name · width · what a drag from it makes · ports):\n");
        foreach (var t in p.PortTypes)
        {
            var link = p.LinkFrom(t) is { } l ? l.Type is { } lt ? $"{lt} links" : "console links" : "network cables";
            var uses = p.Nodes.Sum(n => Commands.Command.PortsOf(n)?.Count(x => x.CustomType == t.Id) ?? 0);
            sb.Append(CultureInfo.InvariantCulture, $"{t.Id}: {t.Name} · {System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(t.Width.ToString())} · {link} · {uses}\n");
        }
        return sb.ToString();
    }

    /// <summary>The networks table: key, name, VLAN or tag, subnet, policy, and how many cards are on it.</summary>
    private static string Networks(Project p, IReadOnlyDictionary<string, InventoryRow> rows)
    {
        if (p.Vlans.Count == 0) return "Networks: none yet (set_network adds one).\n";
        var sb = new StringBuilder("Networks (key: name · VLAN or tag · subnet · policy · devices and items on it):\n");
        foreach (var v in p.Vlans)
        {
            sb.Append("- ").Append(v.Id).Append(": ").Append(v.Name);
            if (v.VlanId is { } id) sb.Append(" · VLAN ").Append(id);
            else if (!string.IsNullOrWhiteSpace(v.Tag)) sb.Append(" · tag ").Append(v.Tag.Trim());
            else sb.Append(" · no VLAN");
            if (v.Overlay) sb.Append(" · overlay");
            if (v.Dhcp) sb.Append(" · DHCP");
            if (!string.IsNullOrWhiteSpace(v.Subnet)) sb.Append(" · ").Append(v.Subnet.Trim());
            if (!string.IsNullOrWhiteSpace(v.Note)) sb.Append(" · \"").Append(v.Note.Trim()).Append('"');
            var on = v.Overlay
                ? p.Nodes.Count(n => n.OverlayIds.Contains(v.Id))
                : rows.Values.Count(r => r.Network == v.Id);
            sb.Append(" · ").Append(v.Overlay ? Count(on, "member") : $"{on.ToString(CultureInfo.InvariantCulture)} on it");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The areas with what is in them, then the panels and notes.</summary>
    private static string Others(Project p, AreaMap areas)
    {
        var sb = new StringBuilder();
        var all = p.TopLevel.OfType<AreaNode>().ToList();
        if (all.Count > 0)
        {
            sb.Append("\nAreas (id \"name\" · kind of place · what is in it):\n");
            foreach (var a in all)
            {
                sb.Append("- ").Append(Ref(a)).Append(" · ").Append(TemplateSet.BuiltIn.KindName(a));
                if (areas.AreaOf(a.Id) is { } outer) sb.Append(" · in ").Append(outer);
                var inside = areas.Children(a.Id).Select(p.Find).OfType<Node>().ToList();
                sb.Append(" · ").Append(inside.Count == 0 ? "empty" : Count(inside.Count(n => n is not AreaNode), "card"));
                if (inside.Count(n => n is AreaNode) is > 0 and var sub) sb.Append(", ").Append(Count(sub, "area"));
                sb.Append('\n');
            }
            if (areas.IsEmpty) sb.Append("(No card is inside an area, or where the cards are isn't known.)\n");
        }
        var panels = p.TopLevel.Where(n => n is TitleNode or VlanTableNode or LegendNode).Select(n => $"{n.Id} ({n.Kind})").ToList();
        var notes = p.TopLevel.OfType<NoteNode>().Select(n => $"{n.Id} \"{Short(n.DisplayName, 40)}\"").ToList();
        var cards = p.TopLevel.OfType<CardNode>().Select(c => $"{c.Id} \"{Short(c.Name, 40)}\" ({CardSummary(p, c)})").ToList();
        if (panels.Count > 0) sb.Append("\nPanels: ").AppendJoin(", ", panels).Append('\n');
        if (notes.Count > 0) sb.Append(panels.Count > 0 ? "" : "\n").Append("Notes: ").AppendJoin(", ", notes).Append('\n');
        if (cards.Count > 0) sb.Append(panels.Count + notes.Count > 0 ? "" : "\n").Append("Cards: ").AppendJoin(", ", cards).Append('\n');
        return sb.ToString();
    }

    /// <summary>What a card holds: "6 rows, 13 boxes", "text", "empty".</summary>
    private static string CardSummary(Project p, CardNode c)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.Text)) parts.Add("text");
        if (c.Rows.Count > 0) parts.Add(Count(c.Rows.Count, "row"));
        if (Layout.CardGrid.Boxes(p, c.Id).Count is > 0 and var boxes) parts.Add(Count(boxes, "box", "boxes"));
        return parts.Count == 0 ? "empty" : string.Join(", ", parts);
    }

    private static string Counts(Project p)
    {
        int Of<T>() => p.Nodes.Count(n => n is T);
        var parts = new List<string>
        {
            Count(Of<DeviceNode>(), "device"), Count(p.Nodes.Count(n => n is ItemNode && !Layout.CardGrid.IsBox(p, n)), "item"), Count(Of<ZoneNode>(), "zone"),
            Count(Of<GroupNode>(), "group"), Count(Of<AreaNode>(), "area"), Count(Of<NoteNode>(), "note"), Count(Of<CardNode>(), "card"),
        };
        var links = p.Links.GroupBy(l => l.Kind).OrderBy(g => g.Key).Select(g => $"{g.Count()} {KindName(g.Key)}").ToList();
        return $"Counts: {string.Join(", ", parts)}; {Count(p.Links.Count, "link")}{(links.Count > 0 ? $" ({string.Join(", ", links)})" : "")}; {Count(p.Vlans.Count, "network")}.";
    }

    /// <summary>
    /// The outline: one line per card, zone, group and item (<see cref="Line"/>), indented under what holds it, cut after a
    /// number of lines (the rest is counted).
    /// </summary>
    private sealed class Outline
    {
        public const string Legend =
            "Outline (id \"name\" · type · ip · net <network key>[+overlay keys] · → linked to: cables first, then per kind · in <room / rack>). " +
            "Items are indented under their device and zone, and under the item (a VM) they run in; an item without its own net is on its holder's network.";

        private readonly Project _p;
        private readonly int _limit;
        private readonly ILookup<string, Node> _children;
        private readonly Dictionary<string, List<(string Peer, string Kind)>> _peers = [];
        private readonly HashSet<string> _seen = [];
        private readonly StringBuilder _sb = new();
        private int _lines, _hidden;

        public AreaMap Areas { get; }
        /// <summary>The inventory's rows by id (top-level cards in the inventory's order: internet, routers, switches…).</summary>
        public IReadOnlyDictionary<string, InventoryRow> Rows { get; }

        public Outline(ToolContext ctx, int limit = int.MaxValue)
        {
            _p = ctx.Project;
            _limit = limit;
            Areas = AreasOf(ctx);
            var rows = new Dictionary<string, InventoryRow>();
            foreach (var r in Inventory.Rows(_p, Areas)) rows.TryAdd(r.Id, r);
            Rows = rows;
            _children = _p.Nodes.Where(n => n.Parent is not null).ToLookup(n => n.Parent!);
            foreach (var l in _p.Links)
            {
                if (l.A.Node == l.B.Node) continue;
                Peer(l.A.Node, l.B.Node, l.Kind switch { LinkKind.Flow => "flow out", _ => KindName(l.Kind) });
                Peer(l.B.Node, l.A.Node, l.Kind switch { LinkKind.Flow => "flow in", _ => KindName(l.Kind) });
            }
        }

        private void Peer(string node, string peer, string kind)
        {
            if (!_peers.TryGetValue(node, out var list)) _peers[node] = list = [];
            list.Add((peer, kind));
        }

        public bool Seen(string id) => _seen.Contains(id);

        public void Text(string line) => _sb.Append(line).Append('\n');

        /// <summary>A node and everything inside it, one line each.</summary>
        public void Walk(Node n, int depth)
        {
            if (!_seen.Add(n.Id)) return;
            Emit(depth, Line(n));
            foreach (var c in _children[n.Id]) Walk(c, depth + 1);
        }

        /// <summary>An area, the cards in it with what runs in them, and the areas inside it.</summary>
        public void WalkArea(AreaNode a, int depth)
        {
            if (!_seen.Add(a.Id)) return;
            Emit(depth, Line(a));
            var inside = Areas.Children(a.Id).Select(_p.Find).OfType<Node>().ToList();
            if (inside.Count == 0) Emit(depth + 1, "(empty, or where the cards are isn't known)");
            foreach (var n in inside)
                if (n is AreaNode sub) WalkArea(sub, depth + 1);
                else Walk(n, depth + 1);
        }

        private void Emit(int depth, string line)
        {
            if (_lines++ >= _limit)
            {
                _hidden++;
                return;
            }
            _sb.Append(' ', depth * 2).Append(line).Append('\n');
        }

        /// <summary>The outline's text, with the count of the lines left out.</summary>
        public string Done()
        {
            if (_hidden > 0) _sb.Append($"… {_hidden} more lines: use under=<id> for one device or area, or find.\n");
            return _sb.ToString();
        }

        /// <summary>
        /// One node: <c>id "name" · type · ip · net key+overlays · → linked to · in location</c>, each part only where it has
        /// something (the name only where it isn't the id).
        /// </summary>
        public string Line(Node n)
        {
            var sb = new StringBuilder(Ref(n)).Append(" · ").Append(TypeOf(n));
            Rows.TryGetValue(n.Id, out var row);
            if (n is DeviceNode { Members.Count: > 0 } cluster) sb.Append(" · nodes ").AppendJoin(", ", cluster.Members);
            if (row is not null && Commands.Dhcp.Shown(row.Ip, row.Dhcp) is { } ip) sb.Append(" · ").Append(ip);
            var (own, trunk) = n switch
            {
                DeviceNode d => (d.Vlan, d.Trunk),
                ItemNode i => (i.Vlan, false),
                ZoneNode z => (z.Vlan, false),
                AreaNode a => (a.Vlan, false),
                _ => (null, false),
            };
            var net = (trunk ? "trunk" : own ?? "") + string.Concat(n.OverlayIds.Select(o => "+" + o));
            if (net.Length > 0) sb.Append(trunk ? " · " : " · net ").Append(net);
            if (_peers.TryGetValue(n.Id, out var peers))
            {
                // cables first, then each other kind once: "→ sw1, ap1; wireless: phone, tv; power: ups"
                var kinds = peers.GroupBy(x => x.Kind).OrderBy(g => g.Key == "cable" ? 0 : 1).Select(g =>
                    (g.Key == "cable" ? "" : g.Key + ": ") + string.Join(", ", g.GroupBy(x => x.Peer).Select(x => x.Count() > 1 ? $"{x.Key} ×{x.Count()}" : x.Key)));
                sb.Append(" · → ").AppendJoin("; ", kinds);
            }
            if (n.Parent is null && row?.Location is { } location) sb.Append(" · in ").Append(location);
            else if (n is AreaNode && Areas.Location(n.Id, a => TemplateSet.BuiltIn.PlaceName(a)) is { } outer) sb.Append(" · in ").Append(outer);
            return sb.ToString();
        }

        /// <summary>What a node is, short: a device's type as the inventory names it, an item's type and ref ("CT 200").</summary>
        private string TypeOf(Node n) => n switch
        {
            DeviceNode => Rows.TryGetValue(n.Id, out var r) ? r.Type : TemplateSet.BuiltIn.KindName(n),
            ItemNode i => i.TypeLabel ?? "item",
            AreaNode a => $"area ({TemplateSet.BuiltIn.KindName(a)})",
            _ => n.Kind,
        };
    }

    // ------------------------------------------------------------------ find

    /// <summary>find: the nodes (and networks) every word matches, with what matched.</summary>
    public static ToolOutcome Find(JsonObject args, ToolContext ctx)
    {
        var p = ctx.Project;
        var query = Str(args, "query");
        if (string.IsNullOrWhiteSpace(query)) return ToolOutcome.Fail("find needs a query: words that must all match.");
        var limit = Int(args, "limit", 50, 1, 200);
        var areas = AreasOf(ctx);
        // the areas a card is drawn in, with their kind of place ("Garage (Rack)"): "rack" finds what is in one
        IEnumerable<string?> Extra(Node n) => areas.IsEmpty ? []
            : areas.Chain(DiagramLayout.TopLevelOf(p, n.Id)).Where(a => a.Id != n.Id).Select(a => TemplateSet.BuiltIn.PlaceName(a));

        var hits = Search.Hits(p, query, Extra);
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // a network by the start of a word in its key, name, tag, subnet or policy ("lan" isn't "VLAN 10")
        var networks = p.Vlans.Where(v =>
        {
            var terms = new[] { v.Id, v.Name, v.Tag, v.Subnet, v.Note, v.Overlay ? "overlay" : null, v.Dhcp ? Commands.Dhcp.Text : null }.OfType<string>()
                .SelectMany(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToList();
            return words.All(w => terms.Any(t => t.StartsWith(w, StringComparison.OrdinalIgnoreCase)));
        }).ToList();
        var total = hits.Count + networks.Count;
        if (total == 0)
            return ToolOutcome.Read($"Nothing matches \"{query.Trim()}\" (every word must match, case-insensitive). Try fewer words, or get_overview for everything.");

        var o = new Outline(ctx);
        var sb = new StringBuilder($"{Count(total, "match", "matches")} for \"{query.Trim()}\" (id \"name\" · what it is · ip · where · what matched):\n");
        var shown = 0;
        foreach (var h in hits.Take(limit))
        {
            var n = p.Find(h.Id)!;
            sb.Append("- ").Append(Ref(n)).Append(" · ").Append(n switch
            {
                DeviceNode => $"device, {(o.Rows.TryGetValue(n.Id, out var r) ? r.Type : TemplateSet.BuiltIn.KindName(n))}",
                ItemNode i => $"item {i.TypeLabel ?? ""}".TrimEnd(),
                AreaNode a => $"area ({TemplateSet.BuiltIn.KindName(a)})",
                _ => n.Kind,
            });
            if (o.Rows.TryGetValue(n.Id, out var row) && Commands.Dhcp.Shown(row.Ip, row.Dhcp) is { } ip) sb.Append(" · ").Append(ip);
            if (n.Parent is not null) sb.Append(" · in ").Append(Path(p, n));
            if (h.Matched is { } m) sb.Append(" · matched \"").Append(m).Append('"');
            sb.Append('\n');
            shown++;
        }
        foreach (var v in networks.Take(Math.Max(0, limit - shown)))
        {
            sb.Append("- ").Append(v.Id).Append(" \"").Append(v.Name).Append("\" · network");
            if (v.VlanId is { } id) sb.Append(", VLAN ").Append(id);
            if (v.Overlay) sb.Append(", overlay");
            if (!string.IsNullOrWhiteSpace(v.Subnet)) sb.Append(" · ").Append(v.Subnet.Trim());
            sb.Append('\n');
            shown++;
        }
        if (total > shown) sb.Append($"… {total - shown} more: add words to narrow it down, or raise limit.\n");
        return ToolOutcome.Read(sb.ToString().TrimEnd());
    }

    // ------------------------------------------------------------------ get_node

    /// <summary>get_node: a node, a link or a network, with its JSON and what it is connected to.</summary>
    public static ToolOutcome NodeDetails(JsonObject args, ToolContext ctx)
    {
        var p = ctx.Project;
        var id = Str(args, "id");
        if (string.IsNullOrWhiteSpace(id)) return ToolOutcome.Fail("get_node needs an id: a node's or link's id, or a network's key.");
        id = id.Trim();
        var also = new List<string>();
        if (p.FindLink(id) is not null) also.Add("a link");
        if (p.FindVlan(id) is not null) also.Add("a network");
        if (p.Find(id) is { } n)
            return ToolOutcome.Read(NodeText(ctx, n) + (also.Count > 0 ? $"\n\n(There is also {string.Join(" and ", also)} with the id {id}.)" : ""));
        if (p.FindLink(id) is { } l) return ToolOutcome.Read(LinkText(ctx, l));
        if (p.FindVlan(id) is { } v) return ToolOutcome.Read(NetworkText(p, v));
        return ToolOutcome.Fail(Unknown(p, id, "node, link or network"));
    }

    private static string NodeText(ToolContext ctx, Node n)
    {
        var p = ctx.Project;
        var o = new Outline(ctx);
        var sb = new StringBuilder(o.Line(n)).Append('\n');
        if (n.Parent is not null) sb.Append("Inside: ").Append(Path(p, n)).Append('\n');
        switch (n)
        {
            case DeviceNode d:
                sb.Append("Role ").Append(d.Role);
                if (TemplateSet.BuiltIn.Current(d) is { } t) sb.Append(" · template ").Append(t.Id);
                sb.Append('\n');
                break;
            case ItemNode when o.Rows.TryGetValue(n.Id, out var r) && r.Network is { } net:
                sb.Append("Network: ").Append(net).Append(r.NetworkInherited ? " (from its zone or device)" : "").Append('\n');
                break;
        }
        if (o.Rows.TryGetValue(n.Id, out var row))
        {
            if (row.Hostname is { } h) sb.Append("Hostname: ").Append(h).Append('\n');
            if (row.Clusters.Count > 0) sb.Append("Node of cluster: ").AppendJoin(", ", Search.ClustersOf(p, n.Id).Select(c => c.Id)).Append('\n');
        }
        var top = DiagramLayout.TopLevelOf(p, n.Id);
        var chain = o.Areas.Chain(top);
        if (chain.Count > 0) sb.Append("Location: ").AppendJoin(" / ", chain.Select(a => $"{TemplateSet.BuiltIn.PlaceName(a)} ({a.Id})")).Append('\n');
        // where it is drawn, in the coordinates route_link takes
        Rect? drawn = n.Parent is null && ctx.CardBounds?.TryGetValue(n.Id, out var known) == true ? known
            : n.Parent is null && n.X is null ? null
            : RouteReport.BoundsOf(RouteReport.Drawn(p), p, n.Id);
        if (drawn is { } box) sb.Append("Drawn at: ").Append(RouteReport.Box(box)).Append(" (diagram px)\n");
        if (n is AreaNode area)
        {
            var inside = o.Areas.Children(area.Id).ToList();
            sb.Append("In this area: ").Append(inside.Count == 0 ? "nothing (or where the cards are isn't known)" : string.Join(", ", inside)).Append('\n');
        }

        sb.Append("\nJSON as in the project file (values at their default left out").Append(n.Parent is null ? "; position and size too: the editor places it" : "").Append("):\n");
        sb.Append(Json(NodeJson(n))).Append('\n');

        if (Commands.Command.PortsOf(n) is { Count: > 0 } ports)
        {
            var free = ports.Where(x => p.LinkAt(n.Id, x.Id) is null).Select(x => x.Id).ToList();
            sb.Append($"\nPorts: {ports.Count - free.Count} of {ports.Count} in use")
              .Append(free.Count > 0 ? $"; free: {string.Join(", ", free)}" : "; none free (connect adds one)").Append('\n');
            foreach (var port in ports)
                foreach (var at in p.Links.Where(l => l.A.Matches(n.Id, port.Id) || l.B.Matches(n.Id, port.Id)))
                    sb.Append("- ").Append(port.Id).Append(": ").Append(LinkLine(at)).Append('\n');
        }

        var children = p.Descendants(n.Id).ToList();
        if (children.Count > 0)
        {
            sb.Append($"\nInside ({children.Count}):\n");
            var inner = new Outline(ctx);
            foreach (var c in p.Children(n.Id)) inner.Walk(c, 1);
            sb.Append(inner.Done());
        }

        // those on one of its ports are listed with the port
        var portIds = (Commands.Command.PortsOf(n) ?? []).Select(x => x.Id).ToHashSet();
        bool OnPort(PortRef e) => e.Node == n.Id && e.Port is { } port && portIds.Contains(port);
        var own = p.Links.Where(l => l.Touches(n.Id) && !OnPort(l.A) && !OnPort(l.B)).ToList();
        if (own.Count > 0)
        {
            sb.Append($"\nLinks{(Commands.Command.PortsOf(n) is { Count: > 0 } ? " not on a port" : "")} ({own.Count}):\n");
            foreach (var l in own) sb.Append("- ").Append(LinkLine(l)).Append('\n');
        }
        var ids = children.Select(c => c.Id).ToHashSet();
        var innerLinks = p.Links.Where(l => !l.Touches(n.Id) && (ids.Contains(l.A.Node) || ids.Contains(l.B.Node))).ToList();
        if (innerLinks.Count > 0)
        {
            sb.Append($"\nLinks of what is inside ({innerLinks.Count}):\n");
            foreach (var l in innerLinks) sb.Append("- ").Append(LinkLine(l)).Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    private static string LinkText(ToolContext ctx, Link l)
    {
        var p = ctx.Project;
        var sb = new StringBuilder("Link ").Append(LinkLine(l)).Append('\n');
        foreach (var (end, which) in new[] { (l.A, "a"), (l.B, "b") })
        {
            sb.Append(which).Append(": ");
            if (p.Find(end.Node) is not { } n)
            {
                sb.Append(end.Node).Append(" (not in the diagram)\n");
                continue;
            }
            sb.Append(Ref(n)).Append(" (").Append(n is ItemNode i ? i.TypeLabel ?? "item" : TemplateSet.BuiltIn.KindName(n)).Append(')');
            if (n.Parent is not null) sb.Append(" in ").Append(Path(p, n));
            if (end.Port is { } portId)
            {
                var port = Commands.Command.PortsOf(n)?.Find(x => x.Id == portId);
                sb.Append(", port ").Append(portId);
                if (port is null) sb.Append(" (no such port)");
                else
                {
                    var bits = new List<string>();
                    if (port.Label is { } label && label != portId) bits.Add($"label \"{label}\"");
                    if (port.CustomType is { } pt) bits.Add($"port type {pt}");
                    else if (port.Type != PortType.Rj45) bits.Add(port.Type.ToString().ToLowerInvariant());
                    if (port.Untagged is { } u) bits.Add($"untagged {u}");
                    if (port.Tagged.Count > 0) bits.Add($"tagged {string.Join(", ", port.Tagged)}");
                    if (bits.Count > 0) sb.Append(" (").AppendJoin(", ", bits).Append(')');
                }
            }
            sb.Append('\n');
        }
        if (Bonds.For(p, l.Id) is { } bond)
            sb.Append("Bond: ").Append(bond.Text).Append(", cables ").AppendJoin(", ", bond.Members.Select(m => m.Id)).Append('\n');
        if (p.Shows(l) && RouteReport.Describe(RouteReport.Drawn(p), p, l.Id) is { } route) sb.Append(route).Append('\n');
        else if (!p.Shows(l)) sb.Append("Not drawn: its layer is hidden.\n");
        // the route is described above, in the coordinates route_link takes
        var json = ProjectJson.ToJsonObject(l);
        json.Remove("waypoints");
        json.Remove("labelAt");
        foreach (var e in new[] { "a", "b" })
            if (json[e] is JsonObject end)
            {
                end.Remove("side");
                end.Remove("at");
            }
        sb.Append("\nJSON as in the project file").Append(l.Manual || l.LabelAt is not null ? " (its hand-made route left out: see Route)" : "").Append(":\n").Append(Json(json));
        return sb.ToString();
    }

    private static string NetworkText(Project p, Vlan v)
    {
        var sb = new StringBuilder("Network ").Append(v.Id).Append(": ").Append(v.Name);
        sb.Append(v.VlanId is { } id ? $" · VLAN {id}" : v.Overlay ? " · overlay network" : " · plain network (no VLAN tag)");
        if (!string.IsNullOrWhiteSpace(v.Subnet)) sb.Append(" · ").Append(v.Subnet.Trim());
        sb.Append("\n\nJSON as in the project file:\n").Append(Json(ProjectJson.ToJsonObject(v))).Append('\n');

        if (v.Overlay)
        {
            var members = p.Nodes.Where(n => n.OverlayIds.Contains(v.Id)).Select(n => n.Id).ToList();
            sb.Append($"\nMembers ({members.Count}): ").Append(members.Count == 0 ? "none (devices and items join with overlays: [\"" + v.Id + "\"])" : string.Join(", ", members)).Append('\n');
            return sb.ToString().TrimEnd();
        }

        var on = p.Nodes.Where(n => n is DeviceNode or ItemNode && Search.NetworkOf(p, n) == v.Id).ToList();
        int untagged = 0, tagged = 0;
        foreach (var port in p.Nodes.SelectMany(n => Commands.Command.PortsOf(n) ?? []))
        {
            if (port.Untagged == v.Id) untagged++;
            if (port.Tagged.Contains(v.Id)) tagged++;
        }
        var uses = new (int N, string One)[]
        {
            (on.Count(n => n is DeviceNode), "devices"),
            (on.Count(n => n is ItemNode), "items"),
            (on.Count(n => n is ItemNode { Vlan: null }), "items through their zone or device"),
            (p.Nodes.Count(n => n is ZoneNode z && z.Vlan == v.Id), "zones"),
            (untagged, "untagged ports"),
            (tagged, "tagged ports"),
            (p.Nodes.OfType<DeviceNode>().SelectMany(d => d.Ssids).Count(s => s.Vlan == v.Id || s.Vlans.Contains(v.Id)), "SSIDs"),
            (p.Nodes.Sum(n => n.Nics.Count(i => i.Vlan == v.Id)), "interfaces"),
            (p.Links.Count(l => l.Vlan == v.Id), "links"),
            (p.Nodes.Count(n => n is AreaNode a && a.Vlan == v.Id), "areas"),
        }.Where(u => u.N > 0).Select(u => $"{u.One}: {u.N.ToString(CultureInfo.InvariantCulture)}").ToList();
        sb.Append("\nUsed by: ").Append(uses.Count == 0 ? "nothing yet" : string.Join(", ", uses)).Append('\n');
        if (on.Count > 0)
        {
            const int Most = 100;
            sb.Append("On it: ").AppendJoin(", ", on.Take(Most).Select(n => n.Id));
            if (on.Count > Most) sb.Append($" … and {on.Count - Most} more");
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>"sw-nas · cable 1G · bond LACP · "uplink" · net lan · switch:p3 → nas:eth0".</summary>
    private static string LinkLine(Link l)
    {
        var sb = new StringBuilder(l.Id).Append(" · ").Append(KindName(l.Kind));
        if (l.Kind == LinkKind.Cable && l.Speed.Length > 0) sb.Append(' ').Append(l.Speed);
        if (!string.IsNullOrWhiteSpace(l.Bond)) sb.Append(" · bond ").Append(l.Bond.Trim());
        if (!string.IsNullOrWhiteSpace(l.Label)) sb.Append(" · \"").Append(l.Label.Trim()).Append('"');
        if (l.Vlan is { } net) sb.Append(" · net ").Append(net);
        return sb.Append(" · ").Append(End(l.A)).Append(" → ").Append(End(l.B)).ToString();
    }

    private static string End(PortRef e) => e.Port is null ? e.Node : $"{e.Node}:{e.Port}";

    // ------------------------------------------------------------------ get_problems

    /// <summary>get_problems: what the inventory lists under Problems.</summary>
    public static ToolOutcome ProblemList(ToolContext ctx)
    {
        var problems = Problems.Check(ctx.Project);
        if (problems.Count == 0) return ToolOutcome.Read("No problems.");
        const int Most = 200;
        var sb = new StringBuilder($"{Count(problems.Count, "problem")}:\n");
        foreach (var x in problems.Take(Most))
        {
            sb.Append("- ").Append(x.Message);
            var about = new[] { x.Node is { } n ? $"node {n}" : null, x.Link is { } l ? $"link {l}" : null }.OfType<string>().ToList();
            if (about.Count > 0) sb.Append(" [").AppendJoin(", ", about).Append(']');
            sb.Append('\n');
        }
        if (problems.Count > Most) sb.Append($"… {problems.Count - Most} more.\n");
        return ToolOutcome.Read(sb.ToString().TrimEnd());
    }

    // ------------------------------------------------------------------ render

    /// <summary>Room around the cards of a partial render, in diagram px.</summary>
    private const double RegionMargin = 48;

    /// <summary>render: the diagram (or the part with some cards) as a self-contained SVG, which the tab turns into a PNG.</summary>
    public static ToolOutcome Render(JsonObject args, ToolContext ctx)
    {
        var p = ctx.Project;
        var ids = StrList(args, "ids");
        var maxPx = Int(args, "max_px", McpTools.DefaultMaxPx, 256, 4096);
        var redacted = Bool(args, "redacted", false);
        if (ids.FirstOrDefault(id => p.Find(id) is null) is { } missing) return ToolOutcome.Fail(Unknown(p, missing, "node"));

        // the editor places every card on open; one without a position yet is drawn where the editor would put it
        if (p.TopLevel.Any(n => n.X is null || n.Y is null)) p = AutoPlace.Apply(p);
        var layout = new LayoutCache().Build(p, new RenderOptions { Editor = false, Redacted = redacted });
        var options = new ExportOptions { Redacted = redacted, Fonts = ctx.Fonts };
        if (ids.Count > 0)
        {
            if (SvgExporter.RegionOf(layout, ids, RegionMargin) is not { } part)
                return ToolOutcome.Fail($"None of {string.Join(", ", ids)} is drawn: they are inside something that isn't in the diagram (see get_problems).");
            options = options with { Region = part };
        }
        var region = options.Region ?? layout.Bounds.Inflate(options.Padding);
        var svg = SvgExporter.Export(layout, options);

        // never more than twice the diagram's own size: a few cards don't need a big image
        var longest = Math.Max(region.W, region.H);
        var px = (int)Math.Clamp(Math.Ceiling(longest * 2), 1, maxPx);
        var scale = px / longest;
        var (w, h) = ((int)Math.Round(region.W * scale), (int)Math.Round(region.H * scale));
        var what = ids.Count > 0 ? $"The cards around {string.Join(", ", ids)} with a {RegionMargin} px margin (other cards in that part show too)" : "The whole diagram";
        var text = new StringBuilder(what)
            .Append(CultureInfo.InvariantCulture, $": {Math.Round(region.W)} × {Math.Round(region.H)} px drawn at {scale:0.##}× as a {w} × {h} PNG")
            .Append(redacted ? ", redacted (domain, SSID names and public IPs replaced, shown fields left out)." : ".")
            .Append(CultureInfo.InvariantCulture, $" Its top-left corner is at x {Math.Round(region.X)}, y {Math.Round(region.Y)} in diagram px (get_node and route_link use them): diagram x = {Math.Round(region.X)} + image x / {scale:0.###}.");
        if (p.HiddenLayers is { Count: > 0 } hidden) text.Append(" Hidden layers, not drawn: ").AppendJoin(", ", hidden.Select(KindName)).Append('.');
        if (p.HiddenLinkTypes is { Count: > 0 } types) text.Append(" Hidden link types, not drawn: ").AppendJoin(", ", types).Append('.');
        if (scale < 0.6) text.Append(" Small text may be hard to read: render ids=[…] for a closer look, or a larger max_px.");
        return new ToolOutcome { Text = text.ToString(), Svg = svg, MaxPx = px };
    }

    // ------------------------------------------------------------------ shared

    /// <summary>
    /// Which area each card is in: the tab's (<see cref="ToolContext.Areas"/>), else worked out from the card rectangles it
    /// sent or from a layout made here (tests, a server without a tab).
    /// </summary>
    private static AreaMap AreasOf(ToolContext ctx)
    {
        var p = ctx.Project;
        if (!ctx.Areas.IsEmpty || !p.TopLevel.Any(n => n is AreaNode)) return ctx.Areas;
        return ctx.CardBounds is { } bounds ? Areas.Of(p, bounds) : Areas.Of(p);
    }

    /// <summary><c>id "name"</c>, or the id alone when the name is the id (or empty).</summary>
    private static string Ref(Node n)
    {
        var name = n.DisplayName.Trim();
        return name.Length == 0 || name == n.Id ? n.Id : $"{n.Id} \"{Short(name, 60)}\"";
    }

    /// <summary>The ids of what holds a nested node, outermost first: "nas/nas-docker".</summary>
    private static string Path(Project p, Node n)
    {
        var up = new List<string>();
        for (var cur = n.Parent is { } id ? p.Find(id) : null; cur is not null && up.Count < 16; cur = cur.Parent is { } next ? p.Find(next) : null)
            up.Add(cur.Id);
        if (up.Count == 0 && n.Parent is { } missing) return $"{missing} (not in the diagram)";
        up.Reverse();
        return string.Join("/", up);
    }

    /// <summary>A link's kind as in the project file: cable, console, tunnel, wireless, power, flow.</summary>
    private static string KindName(LinkKind k) => k.ToString().ToLowerInvariant();

    private static string Count(int n, string one, string? many = null) =>
        $"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";

    private static string Short(string s, int max)
    {
        s = s.ReplaceLineEndings(" ").Trim();
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }

    /// <summary>The error for an id that isn't there, with the nodes a search for it finds.</summary>
    private static string Unknown(Project p, string id, string what)
    {
        var near = Search.Hits(p, id).Take(5).Select(h => p.Find(h.Id)!).Select(Ref).ToList();
        return $"There is no {what} '{id}'." + (near.Count > 0
            ? $" Did you mean: {string.Join(", ", near)}?"
            : " find turns a name, IP or hostname into an id; get_overview lists them all.");
    }

    /// <summary>
    /// A node's JSON as the model needs it: kind, id and parent first; no position or size (the editor's); no property at its
    /// default (what a new node of its kind has), no empty list and no "type": "rj45" in a port. The name always stays.
    /// </summary>
    private static JsonObject NodeJson(Node n)
    {
        var json = ProjectJson.ToJsonObject(n);
        var blank = ProjectJson.ToJsonObject(ProjectJson.NodeFromJson(new JsonObject { ["kind"] = n.Kind, ["id"] = n.Id }));
        var result = new JsonObject();
        foreach (var key in new[] { "kind", "id", "parent" })
            if (json[key] is { } first) result[key] = first.DeepClone();
        foreach (var (k, v) in json)
            if (k is not ("kind" or "id" or "parent" or "x" or "y" or "w" or "h") && (k is "name" or "text" || !JsonNode.DeepEquals(v, blank[k])))
                result[k] = Trim(v?.DeepClone());
        return result;
    }

    /// <summary>Leaves the empty lists and an RJ45 port's type out of nested objects (ports, hardware, services, rows).</summary>
    private static JsonNode? Trim(JsonNode? v)
    {
        switch (v)
        {
            case JsonArray a:
                foreach (var x in a) Trim(x);
                break;
            case JsonObject o:
                var empty = o.Where(kv => kv.Value is JsonArray { Count: 0 } || (kv.Key == "type" && kv.Value is JsonValue t && t.TryGetValue<string>(out var s) && s == "rj45"))
                    .Select(kv => kv.Key).ToList();
                foreach (var k in empty) o.Remove(k);
                foreach (var (_, x) in o) Trim(x);
                break;
        }
        return v;
    }

    // the project file's options (its source-generated types, so it works trimmed), compact, with "·" and "→" as they are
    private static readonly JsonSerializerOptions Plain = new(ProjectJson.Options) { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>JSON with one property per line and compact values; a long list gets one element per line.</summary>
    private static string Json(JsonObject o)
    {
        var sb = new StringBuilder("{\n");
        var i = 0;
        foreach (var (k, v) in o)
        {
            sb.Append("  \"").Append(k).Append("\": ");   // the model's property names: camelCase words
            var compact = v?.ToJsonString(Plain) ?? "null";
            if (v is JsonArray { Count: > 1 } a && compact.Length > 100)
                sb.Append("[\n").AppendJoin(",\n", a.Select(x => "    " + (x?.ToJsonString(Plain) ?? "null"))).Append("\n  ]");
            else sb.Append(compact);
            sb.Append(++i < o.Count ? ",\n" : "\n");
        }
        return sb.Append('}').ToString();
    }

    // ------------------------------------------------------------------ arguments

    private static string? Str(JsonObject args, string name) => args[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => throw new ArgumentException($"{name} must be a string"),
    };

    private static int Int(JsonObject args, string name, int fallback, int min, int max) => args[name] switch
    {
        null => fallback,
        JsonValue v when v.TryGetValue<int>(out var i) => i >= min && i <= max ? i : throw new ArgumentException($"{name} must be between {min} and {max}"),
        _ => throw new ArgumentException($"{name} must be a whole number"),
    };

    private static bool Bool(JsonObject args, string name, bool fallback) => args[name] switch
    {
        null => fallback,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        _ => throw new ArgumentException($"{name} must be true or false"),
    };

    private static List<string> StrList(JsonObject args, string name) => args[name] switch
    {
        null => [],
        JsonArray a => [.. a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new ArgumentException($"{name} must be a list of ids"))],
        _ => throw new ArgumentException($"{name} must be a list of ids"),
    };
}
