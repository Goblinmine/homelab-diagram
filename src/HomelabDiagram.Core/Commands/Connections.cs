using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Building blocks for links: free ports, new ports, a cable from a port to a whole card, re-plugging, new links.</summary>
public static class Connections
{
    /// <summary>The node's first port without a cable (never <paramref name="except"/>), or null.</summary>
    public static Port? FirstFreePort(Project p, string node, PortRef? except = null)
    {
        if (p.Find(node) is not { } n || Command.PortsOf(n) is not { } ports) return null;
        // from a port of a type that makes console links (HDMI): a free port of that type; else a port that takes a cable
        var from = except is null ? null : p.PortTypeOf(Command.PortOf(p, except));
        bool Fits(Port x) => from is { MakesConsole: true } ? x.CustomType == from.Id : p.TakesCable(x);
        return ports.FirstOrDefault(x => p.LinkAt(node, x.Id) is null && !(except?.Matches(node, x.Id) ?? false) && Fits(x));
    }

    /// <summary>
    /// The link a drag from port <paramref name="a"/> to port <paramref name="b"/> makes: a network cable (10G to an SFP port),
    /// or, when either is of a port type that makes console links (HDMI), a console link of the link type it names.
    /// </summary>
    public static Link PortToPort(Project p, PortRef a, PortRef b)
    {
        Port? pa = Command.PortOf(p, a), pb = Command.PortOf(p, b);
        if ((p.LinkFrom(p.PortTypeOf(pa)) ?? p.LinkFrom(p.PortTypeOf(pb))) is { } console)
            return new Link { Id = "", Kind = console.Kind, Type = console.Type, A = a, B = b };
        return new Link { Id = "", A = a, B = b, Speed = DefaultSpeed(pa, pb) };
    }

    /// <summary>A port numbered after the existing ones (id "port3", label "3"); SFP for 5G and faster.</summary>
    public static Port NewPort(IReadOnlyList<Port> ports, string? speed = null)
    {
        var number = ports.Count + 1;
        return new Port
        {
            Id = Ids.NewPortId(ports, $"port{number}"),
            Label = number.ToString(),
            Type = speed is "10G" or "5G" ? PortType.Sfp : PortType.Rj45,
        };
    }

    /// <summary>
    /// The port a new cable takes on a card whose ports are all in use: "eth0" when it has none at all ("wan" on the
    /// internet), else one numbered after the existing ones. The user can rename it later.
    /// </summary>
    public static Port PortFor(Node n, IReadOnlyList<Port> ports, string? speed = null) =>
        ports.Count == 0
            ? new Port { Id = n is InternetNode ? "wan" : "eth0", Type = speed is "10G" or "5G" ? PortType.Sfp : PortType.Rj45 }
            : NewPort(ports, speed);

    /// <summary>A device's WAN port (its id or label starts with "wan"): a cable to a device behind it doesn't take it.</summary>
    public static bool IsWan(Port x) =>
        x.Id.StartsWith("wan", StringComparison.OrdinalIgnoreCase) || x.Label?.StartsWith("wan", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Plugs <paramref name="end"/> into a port for a cable: the one it names, else the card's first free port (not
    /// <paramref name="except"/>; on a device not its WAN port when the cable goes <paramref name="downstream"/>), else a new
    /// one (<see cref="PortFor"/>), added by a command put into <paramref name="cmds"/>. Null when the node can't have ports
    /// (a zone, an item).
    /// </summary>
    private static PortRef? CableEnd(Project p, PortRef end, PortRef? except, string? speed, ImmutableList<Command>.Builder cmds, bool downstream = false)
    {
        if (end.Port is not null) return end;
        end = end with { Outlet = null };
        if (p.Find(end.Node) is not { } n || Command.PortsOf(n) is not { } ports) return null;
        var free = downstream && n is DeviceNode
            ? ports.FirstOrDefault(x => !IsWan(x) && p.LinkAt(end.Node, x.Id) is null && !(except?.Matches(end.Node, x.Id) ?? false))
            : FirstFreePort(p, end.Node, except);
        if (free is not null) return end with { Port = free.Id };
        var added = PortFor(n, ports, speed);
        cmds.Add(new AddPort { Node = end.Node, Port = added });
        return end with { Port = added.Id };
    }

    /// <summary>
    /// A network cable from one card to another (devices or the internet): into a free port at each end, or a new one
    /// ("eth0" on a card without ports), all in one undo step. The ends' networks are shared as when plugging in by hand.
    /// <paramref name="downstream"/>: <paramref name="to"/> sits behind <paramref name="from"/> (a switch behind the router),
    /// so the cable leaves <paramref name="from"/> by a port that isn't its WAN port. <paramref name="fromPort"/> and
    /// <paramref name="toPort"/> name the ports to take (the Connect step refuses one that is taken); <paramref name="speed"/>
    /// the cable's speed (else 10G to an SFP port, 1G otherwise), which also makes a new port SFP for 5G and faster.
    /// </summary>
    public static Batch NewCable(Project p, string from, string to, bool downstream = false, string? fromPort = null, string? toPort = null, string? speed = null)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        var a = CableEnd(p, new PortRef(from, fromPort), null, speed, cmds, downstream) ?? new PortRef(from, fromPort);
        // (a port just added to the first end isn't in the project yet; the second end is another card)
        var b = CableEnd(p, new PortRef(to, toPort), a, speed, cmds) ?? new PortRef(to, toPort);
        speed ??= DefaultSpeed(Command.PortOf(p, a), Command.PortOf(p, b));
        cmds.Add(new Connect { Link = new Link { Id = "", Kind = LinkKind.Cable, A = a, B = b, Speed = speed }, ShareNetworks = true });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Connect" };
    }

    /// <summary>
    /// A link turned into a network cable: each end that sits on a card without a port is plugged into a free or a new port
    /// first, then the kind changes. One undo step; it fails like <see cref="SetLink"/> when an end can't take a port.
    /// </summary>
    public static Batch ToCable(Project p, Link link)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        var a = CableEnd(p, link.A, null, link.Speed, cmds);
        var b = CableEnd(p, link.B, a, link.Speed, cmds);
        if (a is not null && a != link.A) cmds.Add(new MoveLinkEnd { Id = link.Id, End = "a", To = a });
        if (b is not null && b != link.B) cmds.Add(new MoveLinkEnd { Id = link.Id, End = "b", To = b });
        cmds.Add(new SetLink { Id = link.Id, Props = new System.Text.Json.Nodes.JsonObject { ["kind"] = "cable" } });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Edit link" };
    }

    /// <summary>
    /// "Bond with another cable": one more cable between the cable's two cards, in one bond with it (LACP). At each end it takes
    /// the free port of the same kind nearest the cable's own (not a WAN port), else a new one like it; that port gets the same
    /// networks. The new
    /// cable has the same speed. Both get the bond's name (<paramref name="name"/> when the cable is in none yet). One undo step.
    /// </summary>
    public static Batch BondWith(Project p, Link cable, string name = "LACP")
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        var bond = string.IsNullOrWhiteSpace(cable.Bond) ? name : cable.Bond.Trim();
        var a = BondEnd(p, cable.A, cmds);
        var b = BondEnd(p, cable.B, cmds);
        if (cable.Bond != bond) cmds.Add(new SetLink { Id = cable.Id, Props = new System.Text.Json.Nodes.JsonObject { ["bond"] = bond } });
        cmds.Add(new Connect { Link = new Link { Id = "", Kind = LinkKind.Cable, A = a, B = b, SpeedSet = cable.SpeedSet, Bond = bond } });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Bond cables" };
    }

    /// <summary>The port for a bond's next cable at one end: free and nearest the cable's own port, else a new one like it.</summary>
    private static PortRef BondEnd(Project p, PortRef own, ImmutableList<Command>.Builder cmds)
    {
        var n = p.Find(own.Node) ?? throw new InvalidOperationException($"no node '{own.Node}'");
        var ports = Command.PortsOf(n) ?? [];
        var mine = ports.FindIndex(x => x.Id == own.Port);
        var model = mine >= 0 ? ports[mine] : new Port { Id = "" };
        // a bond's cables run at one speed: only a free port of the same kind (RJ45, SFP…) will do
        var free = ports.Select((x, i) => (x, i)).Where(t => t.i != mine && t.x.Type == model.Type && !IsWan(t.x) && p.LinkAt(own.Node, t.x.Id) is null)
            .OrderBy(t => Math.Abs(t.i - mine)).ThenBy(t => t.i).Select(t => t.x).FirstOrDefault();
        if (free is null)
        {
            var added = PortFor(n, ports) with { Type = model.Type, Untagged = model.Untagged, Tagged = model.Tagged };
            cmds.Add(new AddPort { Node = own.Node, Port = added });
            return own with { Port = added.Id, Side = null, At = null };
        }
        if (free.Untagged != model.Untagged || !free.Tagged.SequenceEqual(model.Tagged))
            cmds.Add(new SetPort
            {
                Node = own.Node,
                Port = free.Id,
                Props = new System.Text.Json.Nodes.JsonObject
                {
                    ["untagged"] = model.Untagged,
                    ["tagged"] = new System.Text.Json.Nodes.JsonArray([.. model.Tagged.Select(t => (System.Text.Json.Nodes.JsonNode?)t)]),
                },
            });
        return own with { Port = free.Id, Side = null, At = null };
    }

    /// <summary>
    /// "Remove from bond": the cable is a cable of its own again; when that leaves one cable in the bond, that one is too.
    /// One undo step (empty when the cable is in no bond).
    /// </summary>
    public static Batch Unbond(Project p, Link cable) =>
        new() { Commands = Leave(p, cable), Name = "Remove from bond" };

    /// <summary>
    /// What taking a cable out of its bond takes: its bond text goes (and the last other cable's, when it leaves one); when it
    /// was the first cable, which keeps the bond's route, the next one takes the route over.
    /// </summary>
    private static ImmutableList<Command> Leave(Project p, Link cable)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        if (cable.Bond is not null) cmds.Add(ClearBond(cable.Id));
        if (Bonds.For(p, cable.Id) is not { } bond) return cmds.ToImmutable();
        var rest = bond.Members.Where(m => m.Id != cable.Id).ToList();
        if (rest.Count == 1) cmds.Add(ClearBond(rest[0].Id));
        else if (bond.Members[0].Id == cable.Id && cable.Waypoints.Count > 0 && rest[0].A.Node == cable.A.Node)
            cmds.Add(new SetLinkRoute { Id = rest[0].Id, Waypoints = cable.Waypoints, SideA = rest[0].A.Side, AtA = rest[0].A.At, SideB = rest[0].B.Side, AtB = rest[0].B.At });
        return cmds.ToImmutable();
    }

    private static SetLink ClearBond(string id) => new() { Id = id, Props = new System.Text.Json.Nodes.JsonObject { ["bond"] = null } };

    /// <summary>"Split bond": every cable of the bond is a cable of its own again. One undo step.</summary>
    public static Batch SplitBond(Project p, Link cable) => new()
    {
        Commands = [.. (Bonds.For(p, cable.Id)?.Members ?? [cable]).Where(m => m.Bond is not null).Select(m => (Command)ClearBond(m.Id))],
        Name = "Split bond",
    };

    /// <summary>"Delete bond": all its cables. One undo step.</summary>
    public static Batch DeleteBond(Project p, Link cable) => new()
    {
        Commands = [.. (Bonds.For(p, cable.Id)?.Members ?? [cable]).Select(m => (Command)new Disconnect { Id = m.Id })],
        Name = "Delete bond",
    };

    /// <summary>The links of a selection, a bond's cable standing for all its cables.</summary>
    private static List<Link> WithBonds(Project p, IReadOnlyList<string> ids) =>
        [.. ids.Select(p.FindLink).OfType<Link>().SelectMany(l => (IEnumerable<Link>?)Bonds.For(p, l.Id)?.Members ?? [l]).DistinctBy(l => l.Id)];

    /// <summary>"Delete {n} links": all of them, a bond with all its cables. One undo step.</summary>
    public static Batch DeleteLinks(Project p, IReadOnlyList<string> ids) => new()
    {
        Commands = [.. WithBonds(p, ids).Select(l => (Command)new Disconnect { Id = l.Id })],
        Name = N("Delete {0} links"),
        NameArgs = [ids.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)],
    };

    /// <summary>Links that can become one bond: two or more, all network cables between the same two cards.</summary>
    public static bool CanBond(Project p, IReadOnlyList<string> ids)
    {
        if (ids.Count < 2) return false;
        var links = WithBonds(p, ids);
        return links.Count > 1 && links.All(l => l.Kind == LinkKind.Cable && l.A.Node != l.B.Node && l.Touches(links[0].A.Node) && l.Touches(links[0].B.Node));
    }

    /// <summary>
    /// "Bond together": cables between the same two cards become one bond (LACP); a bond among them takes the others in. Its name
    /// is that bond's, else LACP, or "LACP 2" when other cables between the two cards have that one. Ports and speeds stay.
    /// One undo step.
    /// </summary>
    public static Batch BondTogether(Project p, IReadOnlyList<string> ids)
    {
        var links = WithBonds(p, ids);
        var (a, b) = (links[0].A.Node, links[0].B.Node);
        var taken = p.Links.Where(l => l.Kind == LinkKind.Cable && l.Touches(a) && l.Touches(b) && !links.Contains(l))
            .Select(l => l.Bond?.Trim()).ToHashSet();
        var name = links.Select(l => l.Bond?.Trim()).Where(n => !string.IsNullOrEmpty(n))
            .Concat(Enumerable.Range(1, taken.Count + 1).Select(i => i == 1 ? "LACP" : $"LACP {i}")).First(n => !taken.Contains(n))!;
        return new Batch
        {
            Commands = [.. links.Where(l => l.Bond != name).Select(l => (Command)new SetLink { Id = l.Id, Props = new System.Text.Json.Nodes.JsonObject { ["bond"] = name } })],
            Name = "Bond cables",
        };
    }

    /// <summary>
    /// "Delete port": ports of one card and the cables plugged into them. A bonded cable leaves its bond as with
    /// <see cref="DeleteFromBond"/>; other links that end on one of the ports (a console cable, a tunnel) end on the card. The
    /// other ports keep their labels and order. One undo step.
    /// </summary>
    public static Batch DeletePorts(Project p, string node, IReadOnlyList<string> ports)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        var work = p;
        foreach (var cable in p.Links.Where(l => l.Kind == LinkKind.Cable && ports.Any(port => l.A.Matches(node, port) || l.B.Matches(node, port))))
        {
            // one after the other: a bond that loses two of its cables is worked out on what the first one left
            if (work.FindLink(cable.Id) is not { } now) continue;
            List<Command> step = [.. Leave(work, now), new Disconnect { Id = cable.Id }];
            foreach (var c in step) work = c.Apply(work).Project ?? work;
            cmds.AddRange(step);
        }
        cmds.AddRange(ports.Select(port => (Command)new RemovePort { Node = node, Port = port }));
        var one = ports.Count == 1 && p.Find(node) is { } n && Command.PortsOf(n)?.Find(x => x.Id == ports[0]) is { } only ? only.Label ?? only.Id : null;
        return new Batch
        {
            Commands = cmds.ToImmutable(),
            Name = one is not null ? N("Delete port {0}") : N("Delete {0} ports"),
            NameArgs = [one ?? ports.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)],
        };
    }

    /// <summary>Marks an undo-step name for translation (the UI translates it).</summary>
    private static string N(string english) => english;

    /// <summary>Deletes one cable of a bond; the others stay bonded (a last one left alone is a plain cable). One undo step.</summary>
    public static Batch DeleteFromBond(Project p, Link cable) => new()
    {
        Commands = [.. Leave(p, cable), new Disconnect { Id = cable.Id }],
        Name = "Delete cable",
    };

    /// <summary>A bond's speed: every cable in it gets it (null or empty: not set). One undo step.</summary>
    public static Batch SetBondSpeed(Project p, Link cable, string? speed)
    {
        var value = string.IsNullOrWhiteSpace(speed) ? null : speed.Trim();
        ImmutableList<Command> set = [.. (Bonds.For(p, cable.Id)?.Members ?? [cable])
            .Select(m => new SetLink { Id = m.Id, Props = new System.Text.Json.Nodes.JsonObject { ["speed"] = value } })];
        return new Batch { Commands = set, Name = "Set bond speed" };
    }

    /// <summary>A new name for a bond: every cable in it gets it (an empty name takes them all out of it). One undo step.</summary>
    public static Batch RenameBond(Project p, Link cable, string? name)
    {
        var members = Bonds.For(p, cable.Id)?.Members ?? [cable];
        var value = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        ImmutableList<Command> set = [.. members.Select(m => new SetLink { Id = m.Id, Props = new System.Text.Json.Nodes.JsonObject { ["bond"] = value } })];
        return new Batch { Commands = set, Name = "Rename bond" };
    }

    /// <summary>The link's route was made by hand (for a bond: any of its cables), so it can go back to the automatic one.</summary>
    public static bool HasHandRoute(Project p, Link link) => (Bonds.For(p, link.Id)?.Members ?? [link]).Any(m => m.Manual);

    /// <summary>Back to the automatic route (for a bond: all its cables). One undo step.</summary>
    public static Command ResetRoute(Project p, Link link)
    {
        var members = Bonds.For(p, link.Id)?.Members ?? [link];
        return members.Count == 1
            ? new SetLinkRoute { Id = link.Id }
            : new Batch { Commands = [.. members.Where(m => m.Manual).Select(m => (Command)new SetLinkRoute { Id = m.Id })], Name = "Reset route" };
    }

    /// <summary>Link speed for a new cable: 10G when either end is an SFP port, else 1G.</summary>
    public static string DefaultSpeed(Port? a, Port? b) => a?.Type == PortType.Sfp || b?.Type == PortType.Sfp ? "10G" : "1G";

    /// <summary>
    /// A cable from <paramref name="from"/> to the card <paramref name="node"/>: into its first free port,
    /// or into a new port when every port is taken. One undo step.
    /// </summary>
    public static Batch ConnectToNode(Project p, PortRef from, string node, string? speed = null)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        // from an HDMI port (a port type that makes console links): into a free port of that type, else onto the card itself
        if (p.LinkFrom(p.PortTypeOf(Command.PortOf(p, from))) is { } console)
        {
            var same = FirstFreePort(p, node, from);
            cmds.Add(new Connect { Link = new Link { Id = "", Kind = console.Kind, Type = console.Type, A = from, B = new PortRef(node, same?.Id) } });
            return new Batch { Commands = cmds.ToImmutable(), Name = "Connect" };
        }
        var card = p.Find(node);
        var ports = card is not null ? Command.PortsOf(card) : null;
        var port = FirstFreePort(p, node, from);
        speed ??= DefaultSpeed(Command.PortOf(p, from), port);
        if (ports is not null && port is null)
        {
            port = PortFor(card!, ports, speed);
            cmds.Add(new AddPort { Node = node, Port = port });
        }
        // without ports the Connect step fails with a readable error
        cmds.Add(new Connect { Link = new Link { Id = "", A = from, B = new PortRef(node, port?.Id ?? "port"), Speed = speed }, ShareNetworks = true });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Connect" };
    }

    /// <summary>
    /// Plugs one end ("a" or "b") of a link into <paramref name="node"/>. A cable needs a port: <paramref name="port"/>, else the
    /// node's first free port, else a new one. Other kinds take the node itself, or <paramref name="port"/> when one is given.
    /// One undo step.
    /// </summary>
    public static Batch Replug(Project p, Link link, string end, string node, string? port = null, int? outlet = null)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        if (link.Kind == LinkKind.Cable && port is null && p.Find(node) is { } n && Command.PortsOf(n) is { } ports)
        {
            var mine = end is "a" or "A" ? link.A : link.B;
            port = (mine.Node == node && mine.Port is not null ? mine.Port : null)
                ?? ports.FirstOrDefault(x => p.LinkAt(node, x.Id) is not { } used || used.Id == link.Id)?.Id;
            if (port is null)
            {
                var added = PortFor(n, ports, link.Speed);
                cmds.Add(new AddPort { Node = node, Port = added });
                port = added.Id;
            }
        }
        // a cable of a bond plugged into another card leaves the bond (into another port of the same card it stays)
        var mineNode = (end is "a" or "A" ? link.A : link.B).Node;
        if (mineNode != node && Bonds.For(p, link.Id) is not null) cmds.AddRange(Leave(p, link));
        cmds.Add(new MoveLinkEnd { Id = link.Id, End = end, To = new PortRef(node, port) { Outlet = outlet } });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Re-plug" };
    }

    /// <summary>
    /// A new link of <paramref name="kind"/> from one box to another, without ports (any card, zone or item). Power always runs
    /// from the UPS or PDU to what it feeds, whichever end it was drawn from.
    /// </summary>
    public static Connect NewLink(Project p, LinkKind kind, string from, string to, string? label = null)
    {
        static bool Feeds(Node? n) => n is DeviceNode { Role: "ups" or "pdu" };
        if (kind == LinkKind.Power && Feeds(p.Find(to)) && !Feeds(p.Find(from))) (from, to) = (to, from);
        var vlan = kind switch
        {
            LinkKind.Wireless => WifiNetwork(p, from, to),
            LinkKind.Powerline => SharedNetwork(p, from, to),
            _ => null,
        };
        return new Connect { Link = new Link { Id = "", Kind = kind, A = new PortRef(from), B = new PortRef(to), Label = label, Vlan = vlan } };
    }

    /// <summary>What a powerline link carries, when the editor can tell: the network both devices are in. Null otherwise.</summary>
    public static string? SharedNetwork(Project p, string a, string b) =>
        p.Find<DeviceNode>(a)?.Vlan is { } v && p.Find<DeviceNode>(b)?.Vlan == v && p.FindVlan(v) is not null ? v : null;

    /// <summary>
    /// The network a new Wi-Fi link is coloured with: that of the end that sends it (one with SSIDs, else an access point, else a
    /// router): its SSID's network when all its SSIDs are on one, else the device's own network. Null when there is none.
    /// </summary>
    public static string? WifiNetwork(Project p, string from, string to)
    {
        var ends = new[] { from, to }.Select(p.Find).OfType<DeviceNode>().ToList();
        var sender = ends.FirstOrDefault(d => d.Ssids.Count > 0) ?? ends.FirstOrDefault(d => d.Role == "ap")
                     ?? ends.FirstOrDefault(d => d.Role is "isp" or "firewall");
        if (sender is null) return null;
        var ssidNets = sender.Ssids.Select(s => s.Vlan).OfType<string>().Distinct().ToList();
        var vlan = ssidNets.Count == 1 ? ssidNets[0] : sender.Vlan;
        return vlan is not null && p.FindVlan(vlan) is not null ? vlan : null;
    }
}
