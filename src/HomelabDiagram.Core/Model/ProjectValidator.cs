namespace HomelabDiagram.Core.Model;

/// <summary>Finds broken references in a project: unknown parents, networks, cable ends, and ports with two cables.</summary>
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
                case GuestNode g: Vlan(g.Vlan, g.Id); break;
                case AreaNode a: Vlan(a.Vlan, a.Id); break;
            }
        }

        var used = new HashSet<string>();
        foreach (var c in p.Cables)
        {
            foreach (var end in new[] { c.A, c.B })
            {
                var node = p.Find(end.Node);
                var ports = node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => null };
                if (ports is null) problems.Add($"cable {c.Id}: unknown node '{end.Node}'");
                else if (!ports.Any(x => x.Id == end.Port)) problems.Add($"cable {c.Id}: unknown port '{end}'");
                if (!used.Add(end.ToString())) problems.Add($"port {end} has more than one cable");
            }
        }
        return problems;
    }
}
