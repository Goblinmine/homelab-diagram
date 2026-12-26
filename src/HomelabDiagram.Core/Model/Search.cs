namespace HomelabDiagram.Core.Model;

/// <summary>A node that matched a search, and the text that matched when it isn't the node's name (to show why).</summary>
public sealed record SearchHit(string Id, string? Matched);

/// <summary>
/// Finds nodes by what you remember about them: name, id, IP address, hostname, type (also what the editor calls it: "NAS",
/// "Rack"), model, tag, field value, item row, service or hardware part, overlay network, an item's exposure (public, local,
/// LAN, VPN). Used by the editor's outline and the inventory's filter (and later the MCP tools).
/// </summary>
public static class Search
{
    /// <summary>Ids of the nodes that match every word of <paramref name="text"/> (case-insensitive), in file order.
    /// <paramref name="extra"/> adds texts to find a node by that the project alone doesn't know (the areas it is drawn in).</summary>
    public static IReadOnlyList<string> Find(Project p, string? text, Func<Node, IEnumerable<string?>>? extra = null) =>
        [.. Hits(p, text, extra).Select(h => h.Id)];

    /// <summary>Like <see cref="Find"/>, with the matching text for each node. Empty text finds nothing.</summary>
    public static IReadOnlyList<SearchHit> Hits(Project p, string? text, Func<Node, IEnumerable<string?>>? extra = null)
    {
        var words = Words(text);
        if (words.Length == 0) return [];
        var hits = new List<SearchHit>();
        foreach (var n in p.Nodes)
        {
            var terms = (extra is null ? Terms(p, n) : Terms(p, n).Concat(extra(n))).OfType<string>().Where(t => t.Trim().Length > 0).ToList();
            if (!words.All(w => terms.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)))) continue;
            // the first term that isn't the name and holds a word explains the hit ("10.20.30.201", "#critical")
            var name = n.DisplayName;
            var why = words.All(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))
                ? null
                : terms.Skip(1).FirstOrDefault(t => t != name && words.Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase)));
            hits.Add(new SearchHit(n.Id, why is null ? null : Line(why, words)));
        }
        return hits;
    }

    private static string[] Words(string? text) =>
        (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The texts a node can be found by. The first one is its name.</summary>
    public static IEnumerable<string?> Terms(Project p, Node n)
    {
        yield return n.DisplayName;
        yield return n.Id;
        switch (n)
        {
            case DeviceNode d:
                yield return d.Type;
                // what the editor calls it: the template it was made from ("Single-board PC")
                yield return Templates.TemplateSet.BuiltIn.KindName(d);
                yield return d.Role;
                yield return d.Model;
                yield return d.Ip;
                if (d.Dhcp) yield return Commands.Dhcp.Text;
                yield return d.Host;
                yield return d.Internal;
                yield return d.Os;
                yield return d.Config;
                foreach (var s in d.Services) yield return s.Name;
                foreach (var h in d.Hardware) yield return h.Value;
                foreach (var s in d.Ssids) yield return s.Name;
                // a cluster is found by its nodes' names
                if (d.Members is { Count: > 0 } members)
                    yield return string.Join(", ", members.Select(m => p.Find(m)?.DisplayName ?? m));
                break;
            case ItemNode i:
                yield return i.TypeAndRef ?? i.Type;
                yield return ShownIp(p, i);
                yield return FullIp(p, i);
                if (i.Dhcp) yield return Commands.Dhcp.Text;
                yield return i.Host;
                // Reachable from: "public" finds what the internet reaches, "local", "LAN" or "VPN" what only they reach
                yield return i.Exposure switch { "public" => "public", "local" => "local · LAN / VPN", _ => null };
                yield return i.Internal;
                yield return i.Note;
                yield return i.ClusterNode;
                foreach (var r in i.Rows)
                {
                    yield return r.Name;
                    yield return r.Host;
                    yield return r.Note;
                }
                // a pool by its disks: "Exos", "RAIDZ2", "special"
                if (i.Pool is { } pool)
                {
                    yield return pool.Summary;
                    foreach (var v in pool.Vdevs)
                    {
                        yield return v.Title;
                        yield return v.Model;
                        yield return v.Note;
                    }
                }
                break;
            case InternetNode i:
                yield return i.Note;
                break;
            case ZoneNode z:
                yield return z.Note;
                break;
            case AreaNode a:
                // the kind of place ("Rack", "Site")
                yield return Templates.TemplateSet.BuiltIn.KindName(a);
                yield return a.Note;
                break;
            case NoteNode t:
                yield return t.Text;
                break;
            case CardNode c:
                yield return c.Note;
                yield return c.Text;
                yield return c.Footer;
                foreach (var r in c.Rows)
                {
                    yield return r.Key;
                    yield return r.Name;
                    yield return r.Note;
                }
                break;
        }
        // devices and items are found by the name of their network ("SERVERS"), also one they get from their zone
        if (n is DeviceNode or ItemNode && NetworkOf(p, n) is { } net && p.FindVlan(net) is { } nv) yield return nv.Name;
        // a cluster's nodes are found by the cluster's name
        if (n is DeviceNode or ItemNode)
            foreach (var c in ClustersOf(p, n.Id)) yield return c.Name;
        foreach (var i in n.Nics)
        {
            yield return string.Join(" · ", new[] { i.Name, Commands.Dhcp.Shown(i.Ip, i.Dhcp), i.Internal }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (p.FindVlan(i.Vlan ?? "") is { } own) yield return own.Name;
        }
        // members of an overlay network are found by its name and label ("Tailscale", "tailnet")
        foreach (var o in n.OverlayIds)
            if (p.FindVlan(o) is { } v)
            {
                yield return v.Name;
                yield return v.Tag;
            }
        foreach (var t in n.Tags ?? []) yield return "#" + t;
        foreach (var f in n.Fields ?? []) yield return $"{f.Name}: {f.Value}";
        yield return n.Notes;
    }

    /// <summary>The IP a chip shows: its own, or ".ref" for a chip in a zone without one whose ref is a number (".149" for CT 149),
    /// unless it gets its address by DHCP.</summary>
    public static string? ShownIp(Project p, ItemNode i) =>
        i.Ip ?? (!i.Dhcp && i.NumericRef is { } r && InZone(p, i) ? $".{r}" : null);

    /// <summary>A short IP such as ".49" completed with the subnet of the item's network (its own, else its zone's).</summary>
    public static string? FullIp(Project p, ItemNode g)
    {
        var ip = ShownIp(p, g);
        if (ip is null || !ip.StartsWith('.')) return null;
        string? vlan = g.Vlan;
        for (var cur = p.Find(g.Parent ?? ""); vlan is null && cur is not null; cur = p.Find(cur.Parent ?? ""))
            vlan = cur switch { ItemNode holder => holder.Vlan, ZoneNode z => z.Vlan, DeviceNode d => d.Vlan, _ => null };
        var subnet = p.FindVlan(vlan ?? "")?.Subnet;
        if (subnet is null) return null;
        var net = subnet.Split('/')[0].Trim().Split('.');
        var tail = ip.TrimStart('.').Split('.');
        if (net.Length != 4 || tail.Length > 3 || !net.Concat(tail).All(x => byte.TryParse(x, out _))) return null;
        return string.Join('.', net.Take(4 - tail.Length).Concat(tail));
    }

    /// <summary>
    /// The network (id) a device or an item is on: its own; for an item without one, that of the item it is inside (a VM's
    /// pool or container), else its zone's, else its device's while that device isn't on a trunk (on a trunk, which network an
    /// item uses is unknown). The inventory's Network column.
    /// </summary>
    public static string? NetworkOf(Project p, Node n)
    {
        switch (n)
        {
            case DeviceNode d: return d.Vlan;
            case ItemNode { Vlan: { } own }: return own;
            case ItemNode:
                for (var cur = p.Find(n.Parent ?? ""); cur is not null; cur = p.Find(cur.Parent ?? ""))
                    switch (cur)
                    {
                        case ItemNode { Vlan: { } hv }: return hv;
                        case ZoneNode { Vlan: { } zv }: return zv;
                        case DeviceNode d: return d.Trunk ? null : d.Vlan;
                    }
                return null;
            default: return null;
        }
    }

    /// <summary>The clusters a device or an item is a node of, in file order.</summary>
    public static IEnumerable<DeviceNode> ClustersOf(Project p, string id) =>
        p.Nodes.OfType<DeviceNode>().Where(c => c.Members?.Contains(id) == true);

    /// <summary>Is the node inside a zone (directly or in one of its groups)?</summary>
    public static bool InZone(Project p, Node n)
    {
        for (var cur = p.Find(n.Parent ?? ""); cur is not null; cur = p.Find(cur.Parent ?? ""))
            if (cur is ZoneNode) return true;
        return false;
    }

    /// <summary>A long text (notes) shortened to the line that holds a word.</summary>
    private static string Line(string term, string[] words)
    {
        var lines = term.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var line = lines.FirstOrDefault(l => words.Any(w => l.Contains(w, StringComparison.OrdinalIgnoreCase))) ?? term;
        return line.Length > 80 ? line[..79] + "…" : line;
    }
}
