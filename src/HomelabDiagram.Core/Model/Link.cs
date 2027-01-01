using System.Text.Json.Serialization;
using System.Collections.Immutable;

namespace HomelabDiagram.Core.Model;

/// <summary>What a link is. Only <see cref="Cable"/> needs a port at both ends.</summary>
public enum LinkKind
{
    /// <summary>A network cable between two ports (width = speed, trunk or network colour).</summary>
    [JsonStringEnumMemberName("cable")] Cable,
    /// <summary>KVM / serial console (dashed grey).</summary>
    [JsonStringEnumMemberName("console")] Console,
    /// <summary>VPN or other tunnel, a link over the internet (dotted).</summary>
    [JsonStringEnumMemberName("tunnel")] Tunnel,
    /// <summary>A Wi-Fi client or wireless uplink (round dots).</summary>
    [JsonStringEnumMemberName("wireless")] Wireless,
    /// <summary>Power: a feeds b (UPS, PDU outlet).</summary>
    [JsonStringEnumMemberName("power")] Power,
    /// <summary>Data flow or dependency, a → b: a port forward, a backup job, an app using a database (arrow at b).</summary>
    [JsonStringEnumMemberName("flow")] Flow,
    /// <summary>Network over the mains wiring, between two powerline (PLC) adapters or the devices behind them (dash-dot, in its
    /// network's colour). No speed: its rate goes into the label.</summary>
    [JsonStringEnumMemberName("powerline")] Powerline,
}

/// <summary>The card edge a link end touches.</summary>
public enum PortSide
{
    [JsonStringEnumMemberName("top")] Top,
    [JsonStringEnumMemberName("bottom")] Bottom,
    /// <summary>Links without a port only (the second router): the left edge.</summary>
    [JsonStringEnumMemberName("left")] Left,
    /// <summary>Links without a port only: the right edge.</summary>
    [JsonStringEnumMemberName("right")] Right,
}

/// <summary>One end of a link: a node and, for a cable, the port on it.</summary>
public sealed record PortRef(string Node, string? Port = null)
{
    /// <summary>Numbered power output on the feeding device, separate from its network ports.</summary>
    public int? Outlet { get; init; }
    /// <summary>Card edge the link leaves from, set when the route was edited by hand. Null = automatic.</summary>
    public PortSide? Side { get; init; }
    /// <summary>Distance along that edge (from the card's left or top edge) where the link touches it; ports without a port
    /// row and ends without a port. Null = automatic.</summary>
    public double? At { get; init; }
    [JsonIgnore] public bool Placed => Side is not null || At is not null;

    public bool Matches(string node, string port) => Node == node && Port == port;
    public override string ToString() => Port is null ? Node : $"{Node}:{Port}";
}

/// <summary>
/// A connection between two nodes: a network cable from port to port, or a console, tunnel, Wi-Fi, power or flow link whose
/// ends may be any box (device, internet, zone, item), with or without a port. Direction is a → b (only a flow draws an arrow;
/// power reads "a feeds b"). A cable's colour and trunk look come from its ports' networks, its width from <see cref="Speed"/>.
/// </summary>
public sealed record Link
{
    public required string Id { get; init; }
    public LinkKind Kind { get; init; } = LinkKind.Cable;
    public required PortRef A { get; init; }
    public required PortRef B { get; init; }

    /// <summary>The speed as written in the file (null = not set). Read <see cref="Speed"/> instead.</summary>
    [JsonPropertyName("speed")]
    public string? SpeedSet { get; init; }

    /// <summary>"10G", "2.5G", "1G", "100M"… (theme maps it to a width); cables only. Missing = 1G for a cable. Empty = not known
    /// (drawn at the 1G width, without a speed tag).</summary>
    [JsonIgnore]
    public string Speed
    {
        get => SpeedSet ?? (Kind == LinkKind.Cable ? "1G" : "");
        init => SpeedSet = value;
    }

    public string? Label { get; init; }
    /// <summary>Network that gives the line its colour (tunnel and Wi-Fi links, where no port does).</summary>
    public string? Vlan { get; init; }
    /// <summary>
    /// Console links only: the key of one of the project's link types (<see cref="Project.LinkTypes"/>), which gives the line
    /// its look, its legend row and its Layers switch. Not set = a plain console link (dashed grey). A key the project doesn't
    /// define is drawn as a plain console link and listed under Problems.
    /// </summary>
    public string? Type { get; init; }
    /// <summary>
    /// Link aggregation (LACP, a LAG, a bond): cables with the same text here between the same two cards form one bond, drawn
    /// as one bundle with a ring across it and one label ("LACP · 2 × 10G"). Each keeps its own ports. The bond's hand-made route
    /// (waypoints) is kept on its first cable in the file; the others' waypoints are not used. Cables only.
    /// </summary>
    public string? Bond { get; init; }
    /// <summary>
    /// Where the label sits along the line, moved there by hand: the share of the drawn route's length from end a (0–1); it
    /// keeps that share when the route changes. Not set = placed automatically. A bond's ring and label: on its first cable;
    /// links drawn as one line that fans out: on the first of them.
    /// </summary>
    public double? LabelAt { get; init; }
    /// <summary>Manual route corners. Empty = routed automatically.</summary>
    public ImmutableList<Pt> Waypoints { get; init; } = [];

    /// <summary>The route was edited by hand (waypoints or end placement): the router keeps it.</summary>
    [JsonIgnore] public bool Manual => !Waypoints.IsEmpty || A.Placed || B.Placed;

    /// <summary>Drawn by the cable router (under the cards, with lanes): cables, and console, tunnel or powerline links from port to port.</summary>
    [JsonIgnore]
    public bool PortToPort => Kind == LinkKind.Cable
        || (Kind is LinkKind.Console or LinkKind.Tunnel or LinkKind.Powerline && A.Port is not null && B.Port is not null);

    public PortRef? Other(string node) => A.Node == node ? B : B.Node == node ? A : null;
    /// <summary>The other end of the link at this port (also right for a link between two ports of one card).</summary>
    public PortRef? Other(string node, string port) => A.Matches(node, port) ? B : B.Matches(node, port) ? A : null;
    /// <summary>Does either end name this node (not its children)?</summary>
    public bool Touches(string node) => A.Node == node || B.Node == node;
}
