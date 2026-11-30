using System.Collections.Immutable;

namespace HomelabDiagram.Core.Model;

/// <summary>The whole diagram. Immutable: every edit goes through a <see cref="Commands.Command"/>.</summary>
public sealed record Project
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public Meta Meta { get; init; } = new();
    public Redaction Redaction { get; init; } = new();
    public string Theme { get; init; } = "dark";
    /// <summary>Colours that replace the theme's, by theme key ("background", "panel", "link", …).</summary>
    public ImmutableDictionary<string, string> ThemeColors { get; init; } = ImmutableDictionary<string, string>.Empty;
    public ImmutableList<Vlan> Vlans { get; init; } = [];
    /// <summary>All nodes, flat. Order among siblings (same <see cref="Node.Parent"/>) is the child order.</summary>
    public ImmutableList<Node> Nodes { get; init; } = [];
    public ImmutableList<Cable> Cables { get; init; } = [];
    /// <summary>Embedded icon SVGs by name (downloaded icons), so a project file is self-contained.</summary>
    public ImmutableDictionary<string, string> Icons { get; init; } = ImmutableDictionary<string, string>.Empty;

    public Node? Find(string id) => Nodes.Find(n => n.Id == id);
    public T? Find<T>(string id) where T : Node => Find(id) as T;
    public Vlan? FindVlan(string id) => Vlans.Find(v => v.Id == id);
    public Cable? FindCable(string id) => Cables.Find(c => c.Id == id);

    public IEnumerable<Node> Children(string? parentId) => Nodes.Where(n => n.Parent == parentId);
    public IEnumerable<Node> TopLevel => Children(null);

    public IEnumerable<Node> Descendants(string id)
    {
        foreach (var c in Children(id))
        {
            yield return c;
            foreach (var d in Descendants(c.Id)) yield return d;
        }
    }

    /// <summary>The cable plugged into a port, if any.</summary>
    public Cable? CableAt(string nodeId, string portId) =>
        Cables.Find(c => c.A.Matches(nodeId, portId) || c.B.Matches(nodeId, portId));

    public bool HasId(string id) =>
        Nodes.Any(n => n.Id == id) || Cables.Any(c => c.Id == id) || Vlans.Any(v => v.Id == id);
}

public sealed record Meta
{
    public string Title { get; init; } = "My Homelab";
    /// <summary>Optional short texts shown under the title, e.g. "Home network", "Rack 1", "v2".</summary>
    public ImmutableList<string> Labels { get; init; } = [];
    /// <summary>Old files only: read, moved into <see cref="Labels"/>, never written.</summary>
    public string? Date { get; init; }
    /// <summary>Old files only: read, moved into <see cref="Labels"/>, never written.</summary>
    public string? Watermark { get; init; }

    /// <summary>Moves the old watermark/date fields into <see cref="Labels"/>.</summary>
    public Meta Migrated() => Watermark is null && Date is null ? this : this with
    {
        Labels = [.. Labels, .. new[] { Watermark, Date }.Where(s => !string.IsNullOrWhiteSpace(s))!],
        Watermark = null,
        Date = null,
    };
    /// <summary>The real domain. Replaced by <see cref="Redaction.DomainPlaceholder"/> in redacted output.</summary>
    public string? Domain { get; init; }
}

public sealed record Redaction
{
    public bool Domain { get; init; } = true;
    public string DomainPlaceholder { get; init; } = "redacted.com";
    public bool SsidNames { get; init; } = true;
    /// <summary>Leave the fields shown on cards (serials, warranty dates…) out of redacted output.</summary>
    public bool Fields { get; init; } = true;
}

/// <summary>
/// A network: a VLAN ("VLAN 10") or a plain network without VLAN tagging (LAN, WAN, a VPN).
/// The JSON key stays "vlans" for compatibility.
/// </summary>
public sealed record Vlan
{
    /// <summary>Key used by ports, devices and guests ("10", "lan", "wan", "vpn").</summary>
    public required string Id { get; init; }
    /// <summary>Shown left of the name: "VLAN 10" for a VLAN, any label (e.g. "WireGuard") or nothing for a plain network.</summary>
    public string? Tag { get; init; }
    public required string Name { get; init; }
    public string? Subnet { get; init; }
    public string Color { get; init; } = "#58a6ff";
    public string? Note { get; init; }

    /// <summary>The 802.1Q VLAN ID when <see cref="Tag"/> is "VLAN n"; null for a plain network.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? VlanId => Tag is { } t && t.StartsWith("VLAN ", StringComparison.Ordinal) && int.TryParse(t[5..], out var n) ? n : null;
}

public readonly record struct Pt(double X, double Y);
