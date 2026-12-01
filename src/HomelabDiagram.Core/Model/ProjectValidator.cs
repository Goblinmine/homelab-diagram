namespace HomelabDiagram.Core.Model;

/// <summary>Finds broken references in a project: unknown parents, networks, link ends, and ports with two links.</summary>
public static class ProjectValidator
{
    public static List<string> Check(Project p)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        foreach (var n in p.Nodes)
            if (!ids.Add(n.Id)) problems.Add($"duplicate node id '{n.Id}'");
        var vlans = p.Vlans.Select(v => v.Id).ToHashSet();

        void Vlan(string? id, string where)
        {
            if (id is not null && !vlans.Contains(id)) problems.Add($"{where}: unknown network '{id}'");
        }

        foreach (var n in p.Nodes)
        {
            if (n.Parent is { } parent && !ids.Contains(parent)) problems.Add($"{n.Id}: unknown parent '{parent}'");
            var ports = n switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };
            foreach (var port in ports)
            {
                Vlan(port.Untagged, $"{n.Id}:{port.Id}");
                foreach (var t in port.Tagged) Vlan(t, $"{n.Id}:{port.Id}");
            }
            switch (n)
            {
                case DeviceNode d:
                    Vlan(d.Vlan, d.Id);
                    foreach (var s in d.Ssids) Vlan(s.Vlan, $"{d.Id} SSID {s.Name}");
                    break;
                case ZoneNode z: Vlan(z.Vlan, z.Id); break;
                case ItemNode i: Vlan(i.Vlan, i.Id); break;
                case AreaNode a: Vlan(a.Vlan, a.Id); break;
            }
            foreach (var o in n.OverlayIds)
            {
                Vlan(o, $"{n.Id} overlay");
                if (p.FindVlan(o) is { Overlay: false }) problems.Add($"{n.Id}: network '{o}' is not an overlay network");
            }
        }

        var used = new HashSet<string>();
        foreach (var c in p.Links)
        {
            var what = c.Kind == LinkKind.Cable ? "cable" : "link";
            foreach (var end in new[] { c.A, c.B })
            {
                var node = p.Find(end.Node);
                var ports = node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => null };
                if (node is null) problems.Add($"{what} {c.Id}: unknown node '{end.Node}'");
                else if (!Commands.Command.IsLinkEnd(node)) problems.Add($"{what} {c.Id}: a link can't end on a {node.Kind} ('{end.Node}')");
                else if (c.Kind == LinkKind.Power && node is not DeviceNode) problems.Add($"link {c.Id}: power runs between devices, not to '{end.Node}'");
                else if (end.Port is null)
                {
                    if (c.Kind == LinkKind.Cable) problems.Add($"cable {c.Id}: no port on '{end.Node}'");
                    continue;
                }
                else if (ports is null || !ports.Any(x => x.Id == end.Port)) problems.Add($"{what} {c.Id}: unknown port '{end}'");
                if (end.Port is not null && !used.Add(end.ToString())) problems.Add($"port {end} has more than one link");
            }
            Vlan(c.Vlan, $"{what} {c.Id}");
        }
        return problems;
    }
}
