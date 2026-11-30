using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Building blocks for cables: free ports, new ports, and a cable from a port to a whole card.</summary>
public static class Connections
{
    /// <summary>The node's first port without a cable (never <paramref name="except"/>), or null.</summary>
    public static Port? FirstFreePort(Project p, string node, PortRef? except = null) =>
        p.Find(node) is { } n && Command.PortsOf(n) is { } ports
            ? ports.FirstOrDefault(x => p.CableAt(node, x.Id) is null && !(except?.Matches(node, x.Id) ?? false))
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
        cmds.Add(new Connect { Cable = new Cable { Id = "", A = from, B = new PortRef(node, port?.Id ?? "port"), Speed = speed }, ShareNetworks = true });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Connect" };
    }
}
