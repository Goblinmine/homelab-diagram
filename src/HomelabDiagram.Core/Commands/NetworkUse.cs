using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Most labs have one plain LAN: these give a network to every port and card that has none yet,
/// leaving out the internet side (the internet node, the ISP box and WAN ports).
/// </summary>
public static class NetworkUse
{
    /// <summary>Ports with no network (untagged or tagged), internet side left out.</summary>
    public static IEnumerable<(DeviceNode Device, Port Port)> UnsetPorts(Project p) =>
        p.Nodes.OfType<DeviceNode>().Where(d => !IsEdge(d)).SelectMany(d => UnsetPorts(p, d).Select(x => (d, x)));

    /// <summary>The ports of <paramref name="d"/> with no network, WAN side left out. An ISP box's count too: its own port table asks.</summary>
    public static IEnumerable<Port> UnsetPorts(Project p, DeviceNode d) =>
        d.Ports.Where(x => x.Untagged is null && x.Tagged.IsEmpty && !IsWanSide(p, d, x));

    /// <summary>Cards that aren't on a trunk and have no network, ISP box left out.</summary>
    public static IEnumerable<DeviceNode> UnsetCards(Project p) =>
        p.Nodes.OfType<DeviceNode>().Where(d => !IsEdge(d) && !d.Trunk && d.Vlan is null);

    /// <summary>Gives <paramref name="vlan"/> to every port and card from <see cref="UnsetPorts(Project)"/> and <see cref="UnsetCards"/>. One undo step.</summary>
    public static Batch UseEverywhere(Project p, string vlan)
    {
        var cmds = ImmutableList.CreateBuilder<Command>();
        foreach (var (d, port) in UnsetPorts(p))
            cmds.Add(new SetPort { Node = d.Id, Port = port.Id, Props = new JsonObject { ["untagged"] = vlan } });
        foreach (var d in UnsetCards(p))
            cmds.Add(new SetNodeProps { Id = d.Id, Props = new JsonObject { ["vlan"] = vlan } });
        return new Batch { Commands = cmds.ToImmutable(), Name = "Use network" };
    }

    private static bool IsEdge(DeviceNode d) => d.Role == "isp";

    private static bool IsWan(Port x) =>
        x.Id.StartsWith("wan", StringComparison.OrdinalIgnoreCase) || (x.Label?.StartsWith("wan", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>A WAN port, or a port cabled to the internet node, an ISP box or a WAN port.</summary>
    private static bool IsWanSide(Project p, DeviceNode d, Port x)
    {
        if (IsWan(x)) return true;
        if (p.LinkAt(d.Id, x.Id)?.Other(d.Id, x.Id) is not { } peer) return false;
        return p.Find(peer.Node) switch
        {
            InternetNode => true,
            DeviceNode pd => IsEdge(pd) || pd.Ports.Find(q => q.Id == peer.Port) is { } pp && IsWan(pp),
            _ => false,
        };
    }
}
