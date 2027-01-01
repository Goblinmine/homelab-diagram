using System.Globalization;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// Something wrong in a project, with the card to show for it. <see cref="Text"/> is an English template ("{0} and {1} both
/// use {2}") translated where it is shown; <see cref="Args"/> are names, keys and addresses from the diagram.
/// </summary>
public sealed record Problem(string Text, IReadOnlyList<string> Args, string? Node, string? Link = null)
{
    /// <summary>The English message with its values filled in.</summary>
    public string Message => string.Format(CultureInfo.InvariantCulture, Text, [.. Args]);
    public override string ToString() => Message;
}

/// <summary>Finds broken references in a project: unknown parents, networks, link ends, and ports with two links.
/// The messages name the cards as the canvas shows them.</summary>
public static class ProjectValidator
{
    private static string N(string english) => english;

    /// <summary>The problems as English messages.</summary>
    public static List<string> Check(Project p) => [.. Problems(p).Select(x => x.Message)];

    public static IEnumerable<Problem> Problems(Project p)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in p.Nodes)
            if (!byId.TryAdd(n.Id, n))
                yield return new Problem(N("Two cards share the key “{0}”"), [n.Id], n.Id);
        var vlans = p.Vlans.ToDictionary(v => v.Id, v => v, StringComparer.Ordinal);
        string Name(Node n) => string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName;
        string NameOf(string id) => byId.TryGetValue(id, out var n) ? Name(n) : id;
        string PortName(Port port) => port.Label ?? port.Id;

        foreach (var n in p.Nodes)
        {
            if (n.Parent is { } parent && !byId.ContainsKey(parent))
                yield return new Problem(N("{0} is inside “{1}”, which isn't in the diagram"), [Name(n), parent], n.Id);
            else if (n.Parent is { } up && byId[up] is var holder && !Commands.Command.Accepts(holder.Kind, n.Kind))
                yield return new Problem(N("{0} is inside {1}, which can't hold it, so it isn't drawn"), [Name(n), Name(holder)], n.Id);
            // items hold items one level deep: what is inside an item inside an item isn't drawn
            else if (n.Parent is { } inner && byId[inner] is ItemNode holderItem && holderItem.Parent is { } outer
                     && byId.TryGetValue(outer, out var outerNode) && outerNode is ItemNode)
                yield return new Problem(N("{0} is inside {1}, which is inside {2}: items hold items one level deep, so it isn't drawn"),
                    [Name(n), Name(holderItem), Name(outerNode)], n.Id);
            var ports = n switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };
            foreach (var port in ports)
                foreach (var v in port.Tagged.Prepend(port.Untagged).OfType<string>().Where(v => !vlans.ContainsKey(v)))
                    yield return new Problem(N("Port {1} on {0} uses the network “{2}”, which doesn't exist"), [Name(n), PortName(port), v], n.Id);
            foreach (var port in ports.Where(x => x.CustomType is not null && p.FindPortType(x.CustomType) is null))
                yield return new Problem(N("Port {1} on {0} is of the port type “{2}”, which the project doesn't define: it is drawn as a plain jack"),
                    [Name(n), PortName(port), port.CustomType!], n.Id);
            var own = n switch { DeviceNode d => d.Vlan, ZoneNode z => z.Vlan, ItemNode i => i.Vlan, AreaNode a => a.Vlan, _ => null };
            if (own is not null && !vlans.ContainsKey(own))
                yield return new Problem(N("{0} is on the network “{1}”, which doesn't exist"), [Name(n), own], n.Id);
            foreach (var i in n.Nics.Where(i => i.Vlan is not null && !vlans.ContainsKey(i.Vlan)))
                yield return new Problem(N("The interface {1} on {0} uses the network “{2}”, which doesn't exist"), [Name(n), i.Name, i.Vlan!], n.Id);
            // a box in a card that stands for a card or item that was deleted (it shows its own fields only)
            if (n is ItemNode { Of: { } of } box && !byId.ContainsKey(of))
                yield return new Problem(N("The box {0} stands for “{1}”, which isn't in the diagram"), [Name(box), of], n.Id);
            if (n is DeviceNode dev)
                foreach (var s in dev.Ssids)
                {
                    if (s.Id is not null && p.FindSsid(s.Id) is null)
                        yield return new Problem(N("{0} broadcasts the SSID “{1}”, which the project doesn't define"), [Name(n), s.Id], n.Id);
                    foreach (var v in s.Vlans.Prepend(s.Vlan).OfType<string>().Where(v => !vlans.ContainsKey(v)))
                        yield return new Problem(N("The SSID {1} on {0} uses the network “{2}”, which doesn't exist"), [Name(n), s.Name, v], n.Id);
                }
            foreach (var o in n.OverlayIds)
            {
                if (!vlans.TryGetValue(o, out var ov))
                    yield return new Problem(N("{0} is a member of the overlay network “{1}”, which doesn't exist"), [Name(n), o], n.Id);
                else if (!ov.Overlay)
                    yield return new Problem(N("{0} is a member of {1}, which is not an overlay network"), [Name(n), ov.Name], n.Id);
            }
            if (n is DeviceNode { Members: { } members })
                foreach (var m in members)
                {
                    if (!byId.TryGetValue(m, out var member))
                        yield return new Problem(N("{0} lists “{1}” as a node, which isn't in the diagram"), [Name(n), m], n.Id);
                    else if (member is not (DeviceNode or ItemNode))
                        yield return new Problem(N("{0} lists {1} as a node; a cluster's nodes are devices or items"), [Name(n), Name(member)], n.Id);
                }
        }

        var used = new HashSet<string>();
        var outlets = new HashSet<(string Node, int Number)>();
        foreach (var c in p.Links)
        {
            var ends = new[] { c.A, c.B };
            // the card to show for a link: an end that exists
            var shown = ends.Select(e => e.Node).FirstOrDefault(byId.ContainsKey);
            if (shown is null)
            {
                yield return new Problem(N("A link between “{0}” and “{1}”: neither is in the diagram"), [c.A.Node, c.B.Node], null, c.Id);
                continue;
            }
            foreach (var end in ends)
            {
                var from = NameOf((end == c.A ? c.B : c.A).Node);
                if (!byId.TryGetValue(end.Node, out var node))
                {
                    yield return new Problem(N("A link from {0} goes to “{1}”, which isn't in the diagram"), [from, end.Node], shown, c.Id);
                    continue;
                }
                var ports = node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => null };
                if (!Commands.Command.IsLinkEnd(node))
                    yield return new Problem(N("A link from {0} ends on {1}, which can't take a link"), [from, Name(node)], shown, c.Id);
                else if (c.Kind == LinkKind.Power && node is not DeviceNode)
                    yield return new Problem(N("Power from {0} goes to {1}; power runs between devices"), [from, Name(node)], shown, c.Id);
                else if (c.Kind == LinkKind.Powerline && node is not DeviceNode)
                    yield return new Problem(N("Powerline from {0} goes to {1}; powerline runs between devices"), [from, Name(node)], shown, c.Id);
                else if (end.Outlet is { } number)
                {
                    if (c.Kind != LinkKind.Power || end != c.A || end.Port is not null || node is not DeviceNode d || number < 1 || number > d.Outlets)
                        yield return new Problem(N("The link from {0} can't use outlet {2} on {1}"), [from, Name(node), number.ToString()], node.Id, c.Id);
                    else if (!outlets.Add((node.Id, number)))
                        yield return new Problem(N("Outlet {1} on {0} has more than one link"), [Name(node), number.ToString()], node.Id, c.Id);
                }
                else if (end.Port is null)
                {
                    if (c.Kind == LinkKind.Cable)
                        yield return new Problem(N("The cable from {0} has no port on {1}"), [from, Name(node)], node.Id, c.Id);
                    continue;
                }
                else if (ports?.Find(x => x.Id == end.Port) is null)
                    yield return new Problem(N("The link from {0} goes to port “{2}” on {1}, which doesn't exist"), [from, Name(node), end.Port], node.Id, c.Id);
                if (end.Port is not null && !used.Add(end.ToString()))
                {
                    var port = ports?.Find(x => x.Id == end.Port);
                    yield return new Problem(N("Port {1} on {0} has more than one link"), [Name(node), port is null ? end.Port : PortName(port)], node.Id, c.Id);
                }
            }
            if (c.Vlan is { } lv && !vlans.ContainsKey(lv))
                yield return new Problem(N("The link between {0} and {1} uses the network “{2}”, which doesn't exist"), [NameOf(c.A.Node), NameOf(c.B.Node), lv], shown, c.Id);
            if (c.Type is { } lt && (c.Kind != LinkKind.Console || p.FindLinkType(lt) is null))
                yield return new Problem(c.Kind == LinkKind.Console
                    ? N("The link between {0} and {1} is of the link type “{2}”, which the project doesn't define: it is drawn as a console link")
                    : N("The link between {0} and {1} has the link type “{2}”, but only console links take one"), [NameOf(c.A.Node), NameOf(c.B.Node), lt], shown, c.Id);
        }
    }
}

/// <summary>
/// Everything the inventory's Problems strip lists: the broken references of <see cref="ProjectValidator"/>, IP addresses used
/// by more than one device or item, and IPs outside their network's subnet.
/// </summary>
public static class Problems
{
    private static string N(string english) => english;

    public static IReadOnlyList<Problem> Check(Project p) =>
        [.. ProjectValidator.Problems(p), .. DuplicateIps(p), .. OutsideSubnet(p), .. LoneBonds(p)];

    /// <summary>A cable in a bond that no other cable between the same two devices is in: its partner joins other devices.</summary>
    public static IEnumerable<Problem> LoneBonds(Project p)
    {
        string NameOf(string id) => p.Find(id) is { } n ? Named(n) : id;
        foreach (var l in Bonds.Alone(p))
            yield return new Problem(N("The cable between {0} and {1} is in the bond “{2}”, but no other cable between them is"),
                [NameOf(l.A.Node), NameOf(l.B.Node), l.Bond!.Trim()], l.A.Node, l.Id);
    }

    /// <summary>
    /// One problem per address that two or more devices or items use, naming them in file order (the first is the one to show).
    /// An item that uses its own device's address (an app or a container on the host's network) shares it with that device
    /// and is not counted.
    /// </summary>
    public static IEnumerable<Problem> DuplicateIps(Project p)
    {
        var byAddress = new Dictionary<string, List<Node>>();
        var hostOf = HostIps(p);
        foreach (var n in p.Nodes)
        {
            // a box in a card is a picture of something, not a second user of its address
            if (Layout.CardGrid.IsBox(p, n)) continue;
            var text = n switch { DeviceNode d => d.Ip, ItemNode i => Search.FullIp(p, i) ?? i.Ip, _ => null };
            foreach (var key in Addresses(text, n))
            {
                // on one of the host's addresses: the host owns it (an app in a VM on the VM's address: the VM does)
                if (n is ItemNode && hostOf.TryGetValue(n.Id, out var host) && host.Ips.Contains(key)) continue;
                if (n is ItemNode { Parent: { } up } && p.Find(up) is ItemNode holder && Addresses(Search.FullIp(p, holder) ?? holder.Ip, holder).Contains(key)) continue;
                if (!byAddress.TryGetValue(key, out var list)) byAddress[key] = list = [];
                list.Add(n);
            }
        }
        foreach (var (ip, nodes) in byAddress.Where(kv => kv.Value.Count > 1))
        {
            var first = nodes[0];
            yield return nodes.Count == 2
                ? new Problem(N("{0} and {1} both use {2}"), [Named(first), Named(nodes[1]), ip], first.Id)
                : new Problem(N("{0} and {1} more use {2}"), [Named(first), (nodes.Count - 1).ToString(CultureInfo.InvariantCulture), ip], first.Id);
        }
    }

    /// <summary>A card's main address and its interfaces', parsed, each once.</summary>
    private static List<string> Addresses(string? main, Node n) =>
        [.. n.Nics.Select(i => i.Ip).Prepend(main).Select(Redactor.ParseIp).OfType<System.Net.IPAddress>().Select(a => a.ToString()).Distinct()];

    /// <summary>Every item's device and that device's parsed addresses, for the "on the host's address" rule.</summary>
    private static Dictionary<string, (string Id, List<string> Ips)> HostIps(Project p)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in p.Nodes) byId.TryAdd(n.Id, n);
        var map = new Dictionary<string, (string, List<string>)>();
        foreach (var n in p.Nodes.OfType<ItemNode>())
        {
            var cur = n.Parent is { } up ? byId.GetValueOrDefault(up) : null;
            for (var guard = 0; cur is not null and not DeviceNode && guard < 8; guard++)
                cur = cur.Parent is { } next ? byId.GetValueOrDefault(next) : null;
            if (cur is DeviceNode d) map[n.Id] = (d.Id, Addresses(d.Ip, d));
        }
        return map;
    }

    /// <summary>
    /// A device or item whose address isn't in the subnet of its network: its own network, or for an item its zone's (a
    /// network it only gets from its device isn't checked: Docker's bridge addresses differ from the host's on purpose).
    /// Short ".49" addresses are made from the subnet, so they always fit.
    /// </summary>
    public static IEnumerable<Problem> OutsideSubnet(Project p)
    {
        foreach (var n in p.Nodes)
        {
            foreach (var i in n.Nics)
                if (i.Vlan is not null && p.FindVlan(i.Vlan) is { Overlay: false } on && Redactor.ParseIp(i.Ip) is { } own
                    && Redactor.ParseSubnet(on.Subnet) is { } range && !Redactor.InSubnet(own, range))
                    yield return new Problem(N("{0} has {1}, outside {2} ({3})"), [$"{Named(n)} ({i.Name})", own.ToString(), on.Name, on.Subnet!.Trim()], n.Id);
            string? text, network;
            switch (n)
            {
                case DeviceNode d:
                    (text, network) = (d.Ip, d.Vlan);
                    break;
                case ItemNode i when i.Ip is { } own && !own.TrimStart().StartsWith('.') && !Layout.CardGrid.IsBox(p, i):
                    text = own;
                    // inside a VM or container: like on a device, its addresses may be the guest's own (Docker's bridge)
                    network = i.Vlan ?? (p.Find(i.Parent ?? "") is ItemNode ? null : ZoneVlan(p, i));
                    break;
                default:
                    continue;
            }
            if (network is null || p.FindVlan(network) is not { Overlay: false } v) continue;
            if (Redactor.ParseIp(text) is not { } ip || Redactor.ParseSubnet(v.Subnet) is not { } subnet) continue;
            if (!Redactor.InSubnet(ip, subnet))
                yield return new Problem(N("{0} has {1}, outside {2} ({3})"), [Named(n), ip.ToString(), v.Name, v.Subnet!.Trim()], n.Id);
        }
    }

    private static string? ZoneVlan(Project p, Node n)
    {
        for (var cur = p.Find(n.Parent ?? ""); cur is not null; cur = p.Find(cur.Parent ?? ""))
            if (cur is ZoneNode z) return z.Vlan;
        return null;
    }

    private static string Named(Node n) => string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName;
}
