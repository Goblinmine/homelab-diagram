namespace HomelabDiagram.Core.Model;

/// <summary>A node that matched a search, and the text that matched when it isn't the node's name (to show why).</summary>
public sealed record SearchHit(string Id, string? Matched);

/// <summary>
/// Finds nodes by what you remember about them: name, id, IP address, hostname, type, model, tag, field value,
/// app row, service or hardware part. Used by the editor's outline (and later the inventory and MCP tools).
/// </summary>
public static class Search
{
    /// <summary>Ids of the nodes that match every word of <paramref name="text"/> (case-insensitive), in file order.</summary>
    public static IReadOnlyList<string> Find(Project p, string? text) => [.. Hits(p, text).Select(h => h.Id)];

    /// <summary>Like <see cref="Find"/>, with the matching text for each node. Empty text finds nothing.</summary>
    public static IReadOnlyList<SearchHit> Hits(Project p, string? text)
    {
        var words = Words(text);
        if (words.Length == 0) return [];
        var hits = new List<SearchHit>();
        foreach (var n in p.Nodes)
        {
            var terms = Terms(p, n).OfType<string>().Where(t => t.Trim().Length > 0).ToList();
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
                yield return d.Role;
                yield return d.Model;
                yield return d.Ip;
                yield return d.Host;
                yield return d.Internal;
                yield return d.Os;
                yield return d.Config;
                foreach (var s in d.Services) yield return s.Name;
                foreach (var h in d.Hardware) yield return h.Value;
                foreach (var s in d.Ssids) yield return s.Name;
                break;
            case GuestNode g:
                yield return g.Vmid is { } id ? $"{g.GuestKind} {id}" : g.GuestKind;
                yield return ShownIp(p, g);
                yield return FullIp(p, g);
                yield return g.Host;
                yield return g.Internal;
                yield return g.Note;
                yield return g.ClusterNode;
                foreach (var a in g.Apps)
                {
                    yield return a.Name;
                    yield return a.Host;
                    yield return a.Note;
                }
                break;
            case InternetNode i:
                yield return i.Note;
                break;
            case ZoneNode z:
                yield return z.Note;
                break;
            case AreaNode a:
                yield return a.Note;
                break;
            case NoteNode t:
                yield return t.Text;
                break;
        }
        foreach (var t in n.Tags ?? []) yield return "#" + t;
        foreach (var f in n.Fields ?? []) yield return $"{f.Name}: {f.Value}";
        yield return n.Notes;
    }

    /// <summary>The IP a chip shows: its own, or ".vmid" for a chip in a zone without one.</summary>
    public static string? ShownIp(Project p, GuestNode g) =>
        g.Ip ?? (g.Vmid is { } v && InZone(p, g) ? $".{v}" : null);

    /// <summary>A short IP such as ".49" completed with the subnet of the guest's network (its own, else its zone's).</summary>
    public static string? FullIp(Project p, GuestNode g)
    {
        var ip = ShownIp(p, g);
        if (ip is null || !ip.StartsWith('.')) return null;
        string? vlan = g.Vlan;
        for (var cur = p.Find(g.Parent ?? ""); vlan is null && cur is not null; cur = p.Find(cur.Parent ?? ""))
            vlan = cur switch { ZoneNode z => z.Vlan, DeviceNode d => d.Vlan, _ => null };
        var subnet = p.FindVlan(vlan ?? "")?.Subnet;
        if (subnet is null) return null;
        var net = subnet.Split('/')[0].Trim().Split('.');
        var tail = ip.TrimStart('.').Split('.');
        if (net.Length != 4 || tail.Length > 3 || !net.Concat(tail).All(x => byte.TryParse(x, out _))) return null;
        return string.Join('.', net.Take(4 - tail.Length).Concat(tail));
    }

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
