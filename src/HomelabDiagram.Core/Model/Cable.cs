using System.Text.Json.Serialization;
using System.Collections.Immutable;

namespace HomelabDiagram.Core.Model;

public enum CableStyle
{
    [JsonStringEnumMemberName("physical")] Physical,
    [JsonStringEnumMemberName("logical")] Logical,
    [JsonStringEnumMemberName("console")] Console,
}

public sealed record PortRef(string Node, string Port)
{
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
    /// <summary>"10G", "2.5G", "1G", "100M"… (theme maps it to a width).</summary>
    public string Speed { get; init; } = "1G";
    public CableStyle Style { get; init; } = CableStyle.Physical;
    public string? Label { get; init; }
    /// <summary>Manual route corners. Empty = routed automatically.</summary>
    public ImmutableList<Pt> Waypoints { get; init; } = [];

    public PortRef? Other(string node) => A.Node == node ? B : B.Node == node ? A : null;
}
