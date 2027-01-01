using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

/// <summary>The whole diagram. Immutable: every edit goes through a <see cref="Commands.Command"/>.</summary>
public sealed record Project
{
    public const int CurrentSchemaVersion = 3;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public Meta Meta { get; init; } = new();
    public Redaction Redaction { get; init; } = new();
    public string Theme { get; init; } = "dark";
    /// <summary>Colours that replace the theme's, by theme key ("background", "panel", "link", …).</summary>
    public ImmutableDictionary<string, string> ThemeColors { get; init; } = ImmutableDictionary<string, string>.Empty;
    public ImmutableList<Vlan> Vlans { get; init; } = [];
    /// <summary>All nodes, flat. Order among siblings (same <see cref="Node.Parent"/>) is the child order.</summary>
    public ImmutableList<Node> Nodes { get; init; } = [];
    /// <summary>Cables, power, Wi-Fi, tunnel and flow links (the key was "cables" before file format 3).</summary>
    public ImmutableList<Link> Links { get; init; } = [];
    /// <summary>Link kinds that are not drawn, on the canvas and in exports (and get no legend row). Null = all are drawn.</summary>
    public ImmutableList<LinkKind>? HiddenLayers { get; init; }
    /// <summary>The link types as written in the file (null when there are none). Read <see cref="LinkTypes"/> instead.</summary>
    [JsonPropertyName("linkTypes")]
    public ImmutableList<LinkType>? LinkTypesSet { get; init; }
    /// <summary>
    /// Kinds of link the user defined (HDMI, USB, audio…): a console link with one of their keys in its <c>type</c> is drawn
    /// in its look. In the order the menus, the legend and Layers list them.
    /// </summary>
    [JsonIgnore]
    public ImmutableList<LinkType> LinkTypes
    {
        get => LinkTypesSet ?? [];
        init => LinkTypesSet = value.IsEmpty ? null : value;
    }
    /// <summary>The port types as written in the file (null when there are none). Read <see cref="PortTypes"/> instead.</summary>
    [JsonPropertyName("portTypes")]
    public ImmutableList<CustomPortType>? PortTypesSet { get; init; }
    /// <summary>Kinds of port the user defined (HDMI, USB-C, audio…): a port with one of their keys in its <c>portType</c> is drawn with its picture.</summary>
    [JsonIgnore]
    public ImmutableList<CustomPortType> PortTypes
    {
        get => PortTypesSet ?? [];
        init => PortTypesSet = value.IsEmpty ? null : value;
    }
    /// <summary>The project's SSIDs as written in the file (null when there are none). Read <see cref="Ssids"/> instead.</summary>
    [JsonPropertyName("ssids")]
    public ImmutableList<ProjectSsid>? SsidsSet { get; init; }
    /// <summary>The Wi-Fi names of the project, each with its network. A device broadcasts the ones whose keys are in its
    /// <c>ssids</c>, and takes everything about them from here.</summary>
    [JsonIgnore]
    public ImmutableList<ProjectSsid> Ssids
    {
        get => SsidsSet ?? [];
        init => SsidsSet = value.IsEmpty ? null : value;
    }
    /// <summary>Keys of link types that are not drawn, like <see cref="HiddenLayers"/> for kinds. Null = all are drawn.</summary>
    public ImmutableList<string>? HiddenLinkTypes { get; init; }
    /// <summary>Embedded icon SVGs by name: downloaded icons and the user's own images (custom-…), so a project file is self-contained.</summary>
    public ImmutableDictionary<string, string> Icons { get; init; } = ImmutableDictionary<string, string>.Empty;

    public Node? Find(string id) => Nodes.Find(n => n.Id == id);
    public T? Find<T>(string id) where T : Node => Find(id) as T;
    public Vlan? FindVlan(string id) => Vlans.Find(v => v.Id == id);
    public Link? FindLink(string id) => Links.Find(c => c.Id == id);

    public LinkType? FindLinkType(string? id) => id is null ? null : LinkTypes.Find(t => t.Id == id);

    /// <summary>The link type a link is drawn as: a console link's <see cref="Link.Type"/> when the project defines it, else null.</summary>
    public LinkType? TypeOf(Link l) => l.Kind == LinkKind.Console ? FindLinkType(l.Type) : null;

    public ProjectSsid? FindSsid(string? id) => id is null ? null : Ssids.Find(s => s.Id == id);

    public CustomPortType? FindPortType(string? id) => id is null ? null : PortTypes.Find(t => t.Id == id);

    /// <summary>The port type a port is drawn as, or null (also for a key the project doesn't define).</summary>
    public CustomPortType? PortTypeOf(Port? port) => FindPortType(port?.CustomType);

    /// <summary>Does a network cable go into this port? Not into one of a port type whose links are console links (HDMI, USB).</summary>
    public bool TakesCable(Port port) => PortTypeOf(port) is not { MakesConsole: true };

    /// <summary>The link a drag from a port of this type makes: a network cable (null), or a console link with the link type its
    /// <see cref="CustomPortType.Link"/> names when the project defines it.</summary>
    public (LinkKind Kind, string? Type)? LinkFrom(CustomPortType? t) =>
        t is { MakesConsole: true } ? (LinkKind.Console, FindLinkType(t.Link)?.Id) : null;

    /// <summary>Is this kind of link drawn (not in <see cref="HiddenLayers"/>)? Links of a link type: see <see cref="Shows(Link)"/>.</summary>
    public bool Shows(LinkKind kind) => HiddenLayers is null || !HiddenLayers.Contains(kind);

    /// <summary>Is this link type drawn (not in <see cref="HiddenLinkTypes"/>)?</summary>
    public bool ShowsType(string id) => HiddenLinkTypes is null || !HiddenLinkTypes.Contains(id);

    /// <summary>Is this link drawn: its link type's switch when it has one, else its kind's.</summary>
    public bool Shows(Link l) => TypeOf(l) is { } t ? ShowsType(t.Id) : Shows(l.Kind);

    public IEnumerable<Node> Children(string? parentId) => Nodes.Where(n => n.Parent == parentId);
    /// <summary>The nodes without a parent. Not saved: the file holds every node once, in <see cref="Nodes"/>.</summary>
    [JsonIgnore]
    public IEnumerable<Node> TopLevel => Children(null);

    public IEnumerable<Node> Descendants(string id)
    {
        foreach (var c in Children(id))
        {
            yield return c;
            foreach (var d in Descendants(c.Id)) yield return d;
        }
    }

    public Link? PowerAt(string nodeId, int outlet) =>
        Links.Find(l => l.Kind == LinkKind.Power && l.A.Node == nodeId && l.A.Outlet == outlet);

    /// <summary>The link plugged into a port, if any (a port takes one link).</summary>
    public Link? LinkAt(string nodeId, string portId) =>
        Links.Find(c => c.A.Matches(nodeId, portId) || c.B.Matches(nodeId, portId));

    public bool HasId(string id) =>
        Nodes.Any(n => n.Id == id) || Links.Any(c => c.Id == id) || Vlans.Any(v => v.Id == id);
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

    /// <summary>More public domains, for hosts that aren't under <see cref="Domain"/>, e.g. a DynDNS name. Hidden in redacted output too.</summary>
    public ImmutableList<string>? OtherDomains { get; init; }

    /// <summary>The main domain (when there is one), then the others.</summary>
    [JsonIgnore]
    public IEnumerable<string> AllDomains =>
        (OtherDomains ?? []).Prepend(Domain).Select(d => d?.Trim().Trim('.')).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase)!;

    public const string DefaultLocalDomain = "internal";
    /// <summary>What local names end with, e.g. "lan" or "home.example.com"; null = "internal".</summary>
    public string? LocalDomain { get; init; }

    /// <summary>What local names end with, without dots around it.</summary>
    [JsonIgnore]
    public string ShownLocalDomain => LocalDomain?.Trim().Trim('.') is { Length: > 0 } own ? own : DefaultLocalDomain;

    /// <summary>
    /// A local name with the local domain: "nas" → "nas.internal". A name that already ends with it stays as it is.
    /// The real text: redacted output still has to pass it through <see cref="Redactor.Sub"/>.
    /// </summary>
    public string LocalName(string name)
    {
        name = name.Trim();
        var domain = ShownLocalDomain;
        return name.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase) ? name : $"{name}.{domain}";
    }
}

public sealed record Redaction
{
    public bool Domain { get; init; } = true;
    public string DomainPlaceholder { get; init; } = "redacted.com";
    public bool SsidNames { get; init; } = true;
    /// <summary>Leave the fields shown on cards (serials, warranty dates…) out of redacted output.</summary>
    public bool Fields { get; init; } = true;
    /// <summary>Replace public IP addresses (a WAN address, a VPS) in redacted output; private, CGNAT and documentation
    /// addresses stay.</summary>
    public bool PublicIps { get; init; } = true;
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
    /// <summary>An overlay network (Tailscale, ZeroTier, another mesh VPN): devices and items are its members (their
    /// <c>overlays</c>) instead of reaching it by cable, and show a dot in its colour.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Overlay { get; init; }
    /// <summary>A DHCP server hands out addresses in this network; the network table says so. Missing: not stated.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dhcp { get; init; }

    /// <summary>The 802.1Q VLAN ID when <see cref="Tag"/> is "VLAN n"; null for a plain network.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? VlanId => Tag is { } t && t.StartsWith("VLAN ", StringComparison.Ordinal) && int.TryParse(t[5..], out var n) ? n : null;
}

public readonly record struct Pt(double X, double Y);
