using System.Text.Json.Serialization;
using System.Collections.Immutable;

namespace HomelabDiagram.Core.Model;

public enum CableStyle
{
    [JsonStringEnumMemberName("physical")] Physical,
    [JsonStringEnumMemberName("logical")] Logical,
    [JsonStringEnumMemberName("console")] Console,
}

/// <summary>The card edge a cable end leaves from.</summary>
public enum PortSide
{
    [JsonStringEnumMemberName("top")] Top,
    [JsonStringEnumMemberName("bottom")] Bottom,
}

public sealed record PortRef(string Node, string Port)
{
    /// <summary>Card edge the cable leaves from, set when the route was edited by hand. Null = automatic.</summary>
    public PortSide? Side { get; init; }
    /// <summary>Ports without a port row: distance from the card's left edge where the cable touches it. Null = automatic.</summary>
    public double? At { get; init; }
    [JsonIgnore] public bool Placed => Side is not null || At is not null;

    public bool Matches(string node, string port) => Node == node && Port == port;
    public override string ToString() => $"{Node}:{Port}";
}

/// <summary>
/// Port-to-port connection. Colour and trunk look are derived from the end ports' VLANs;
/// line width from <see cref="Speed"/>.
/// </summary>
public sealed record Cable
{
    public required string Id { get; init; }
    public required PortRef A { get; init; }
    public required PortRef B { get; init; }
    /// <summary>"10G", "2.5G", "1G", "100M"… (theme maps it to a width). Empty = not known (drawn at the 1G width, without a speed tag).</summary>
    public string Speed { get; init; } = "1G";
    public CableStyle Style { get; init; } = CableStyle.Physical;
    public string? Label { get; init; }
    /// <summary>Manual route corners. Empty = routed automatically.</summary>
    public ImmutableList<Pt> Waypoints { get; init; } = [];

    /// <summary>The route was edited by hand (waypoints or end placement): the router keeps it.</summary>
    [JsonIgnore] public bool Manual => !Waypoints.IsEmpty || A.Placed || B.Placed;

    public PortRef? Other(string node) => A.Node == node ? B : B.Node == node ? A : null;
    /// <summary>The other end of the cable at this port (also right for a cable between two ports of one card).</summary>
    public PortRef? Other(string node, string port) => A.Matches(node, port) ? B : B.Matches(node, port) ? A : null;
}
