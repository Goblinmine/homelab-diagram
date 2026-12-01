using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Building blocks for links: free ports, new ports, a cable from a port to a whole card, re-plugging, new links.</summary>
public static class Connections
{
    /// <summary>The node's first port without a cable (never <paramref name="except"/>), or null.</summary>
    public static Port? FirstFreePort(Project p, string node, PortRef? except = null) =>
        p.Find(node) is { } n && Command.PortsOf(n) is { } ports
            ? ports.FirstOrDefault(x => p.LinkAt(node, x.Id) is null && !(except?.Matches(node, x.Id) ?? false))
            : null;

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

    /// <summary>Link speed for a new cable: 10G when either end is an SFP port, else 1G.</summary>
    public static string DefaultSpeed(Port? a, Port? b) => a?.Type == PortType.Sfp || b?.Type == PortType.Sfp ? "10G" : "1G";

    /// <summary>
    /// A cable from <paramref name="from"/> to the card <paramref name="node"/>: into its first free port,
    /// or into a new port when every port is taken. One undo step.
    /// </summary>
    public static Batch ConnectToNode(Project p, PortRef from, string node, string? speed = null)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        var ports = p.Find(node) is { } n ? Command.PortsOf(n) : null;
        var port = FirstFreePort(p, node, from);
        speed ??= DefaultSpeed(Command.PortOf(p, from), port);
        if (ports is not null && port is null)
        {
            port = NewPort(ports, speed);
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
    public static Batch Replug(Project p, Link link, string end, string node, string? port = null)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        if (link.Kind == LinkKind.Cable && port is null && p.Find(node) is { } n && Command.PortsOf(n) is { } ports)
        {
            var mine = end is "a" or "A" ? link.A : link.B;
            port = (mine.Node == node && mine.Port is not null ? mine.Port : null)
                ?? ports.FirstOrDefault(x => p.LinkAt(node, x.Id) is not { } used || used.Id == link.Id)?.Id;
            if (port is null)
            {
                var added = NewPort(ports, link.Speed);
                cmds.Add(new AddPort { Node = node, Port = added });
                port = added.Id;
            }
        }
        cmds.Add(new MoveLinkEnd { Id = link.Id, End = end, To = new PortRef(node, port) });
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
        return new Connect { Link = new Link { Id = "", Kind = kind, A = new PortRef(from), B = new PortRef(to), Label = label } };
    }
}
