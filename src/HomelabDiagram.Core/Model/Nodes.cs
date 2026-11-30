using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// A box on the canvas. Top-level nodes (no <see cref="Parent"/>) have stored positions;
/// children inside containers are placed by the flow layout, in list order.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(InternetNode), "internet")]
[JsonDerivedType(typeof(DeviceNode), "device")]
[JsonDerivedType(typeof(ZoneNode), "zone")]
[JsonDerivedType(typeof(GroupNode), "group")]
[JsonDerivedType(typeof(GuestNode), "guest")]
[JsonDerivedType(typeof(TitleNode), "title")]
[JsonDerivedType(typeof(VlanTableNode), "vlanTable")]
[JsonDerivedType(typeof(LegendNode), "legend")]
[JsonDerivedType(typeof(NoteNode), "note")]
[JsonDerivedType(typeof(AreaNode), "area")]
public abstract record Node
{
    public required string Id { get; init; }
    public string? Parent { get; init; }
    /// <summary>Top-left corner of a top-level node. Missing = placed automatically on load.</summary>
    public double? X { get; init; }
    public double? Y { get; init; }
    /// <summary>Width override for top-level nodes; null = the kind's default width.</summary>
    public double? W { get; init; }

    /// <summary>Your own notes (where the credentials are, what to replace next…). Never drawn on the diagram.</summary>
    [JsonPropertyOrder(100)]
    public string? Notes { get; init; }
    /// <summary>Web UI or documentation link (http:// or https://). Not drawn; an unredacted SVG export links the card title to it.</summary>
    [JsonPropertyOrder(101)]
    public string? Url { get; init; }
    /// <summary>Short words to find things by ("backup", "critical"). Not drawn.</summary>
    [JsonPropertyOrder(102)]
    public ImmutableList<string>? Tags { get; init; }
    /// <summary>Named values such as Serial, MAC, Warranty until (at most 30). A device card draws the fields marked show.</summary>
    [JsonPropertyOrder(103)]
    public ImmutableList<NodeField>? Fields { get; init; }

    [JsonIgnore]
    public string Kind => this switch
    {
        InternetNode => "internet",
        DeviceNode => "device",
        ZoneNode => "zone",
        GroupNode => "group",
        GuestNode => "guest",
        TitleNode => "title",
        VlanTableNode => "vlanTable",
        LegendNode => "legend",
        NoteNode => "note",
        AreaNode => "area",
        _ => "unknown",
    };

    /// <summary>Name shown in the UI (falls back to the id).</summary>
    [JsonIgnore]
    public string DisplayName => this switch
    {
        InternetNode i => i.Name,
        DeviceNode d => d.Name,
        ZoneNode z => z.Name,
        GroupNode g => g.Name,
        GuestNode g => g.Name,
        AreaNode a => a.Name,
        NoteNode t => t.Text.Split('\n')[0],
        _ => Id,
    };
}

public sealed record InternetNode : Node
{
    public string Name { get; init; } = "Internet";
    public string? Note { get; init; }
    public string? Down { get; init; }
    public string? Up { get; init; }
    public ImmutableList<Port> Ports { get; init; } = [];
}

/// <summary>
/// Every physical box: ISP router, firewall, switch, AP, workstation, server, NAS…
/// The palette presets only differ in <see cref="Role"/> and defaults.
/// </summary>
public sealed record DeviceNode : Node
{
    /// <summary>isp, firewall, switch, ap, workstation, kvm, server, nas, iot, other. Used by auto-place.</summary>
    public string Role { get; init; } = "other";
    public string Name { get; init; } = "Device";
    public string Type { get; init; } = "device";
    /// <summary>Full model name; null = custom build.</summary>
    public string? Model { get; init; }
    public string? Ip { get; init; }
    /// <summary>Public hostname part, shown as host.domain in blue.</summary>
    public string? Host { get; init; }
    /// <summary>Local DNS name, shown as name.internal.</summary>
    public string? Internal { get; init; }
    public string? Os { get; init; }
    /// <summary>Optional fourth line, e.g. "configured as pure L2 switch".</summary>
    public string? Config { get; init; }
    public ImmutableList<string> Icons { get; init; } = [];
    /// <summary>VLAN the device lives in (border + address color).</summary>
    public string? Vlan { get; init; }
    /// <summary>Device sits on a tagged trunk: neutral border.</summary>
    public bool Trunk { get; init; }
    public ImmutableList<Port> Ports { get; init; } = [];
    /// <summary>Draw the jacks as a row on the card (switch, router). Otherwise cables attach to the card edge.</summary>
    public bool ShowPortRow { get; init; }
    public ImmutableList<HardwareItem> Hardware { get; init; } = [];
    public ImmutableList<Service> Services { get; init; } = [];
    public ImmutableList<Ssid> Ssids { get; init; } = [];
}

/// <summary>Bordered area inside a device, e.g. the DMZ. Holds groups and guests laid out in columns.</summary>
public sealed record ZoneNode : Node
{
    public string Name { get; init; } = "Zone";
    public string? Vlan { get; init; }
    public string? Note { get; init; }
    public int Columns { get; init; } = 4;
}

/// <summary>Heading with guest chips below it, inside a zone.</summary>
public sealed record GroupNode : Node
{
    public string Name { get; init; } = "Group";
    /// <summary>Zone column (0-based) the group sits in.</summary>
    public int Column { get; init; }
}

/// <summary>VM or container. A chip inside a zone or group, a wider card directly inside a device.</summary>
public sealed record GuestNode : Node
{
    public string Name { get; init; } = "Guest";
    /// <summary>"CT", "VM" or any short kind ("LXC", "Jail", "Pod"…), shown before the ID.</summary>
    public string GuestKind { get; init; } = "CT";
    public int? Vmid { get; init; }
    /// <summary>Full IP, or ".49" style host part inside a zone.</summary>
    public string? Ip { get; init; }
    public string? Vlan { get; init; }
    public ImmutableList<string> Icons { get; init; } = [];
    public string? Note { get; init; }
    public string? Host { get; init; }
    public string? Internal { get; init; }
    /// <summary>"public" (reverse proxy, open), "local" (reverse proxy, LAN/VPN only) or null.</summary>
    public string? Exposure { get; init; }
    public bool Docker { get; init; }
    /// <summary>Cluster member the guest runs on.</summary>
    public string? ClusterNode { get; init; }
    public ImmutableList<GuestApp> Apps { get; init; } = [];
    /// <summary>Zone column (0-based) when the guest sits directly in a zone, without a group.</summary>
    public int Column { get; init; }
}

public sealed record TitleNode : Node
{
}

public sealed record VlanTableNode : Node
{
    public string Title { get; init; } = "Networks";
}

public sealed record LegendNode : Node
{
    public string Title { get; init; } = "Legend";
    /// <summary>Rows to show, in order (trunk, access, console, logical, speed, public, internal, lan, ticks).
    /// Null = automatic: a row for everything the diagram uses.</summary>
    public ImmutableList<string>? Rows { get; init; }
    /// <summary>Own text per row key, replacing the default.</summary>
    public ImmutableDictionary<string, string> Labels { get; init; } = ImmutableDictionary<string, string>.Empty;
}

public enum PortType
{
    [JsonStringEnumMemberName("rj45")] Rj45,
    [JsonStringEnumMemberName("sfp")] Sfp,
    [JsonStringEnumMemberName("coax")] Coax,
    /// <summary>Any other connector (USB, serial, fiber…): a plain jack.</summary>
    [JsonStringEnumMemberName("other")] Other,
}

/// <summary>Free text anywhere on the canvas.</summary>
public sealed record NoteNode : Node
{
    public string Text { get; init; } = "Note";
    /// <summary>Font size: 12–48.</summary>
    public double Size { get; init; } = 16;
    /// <summary>Draw a card behind the text.</summary>
    public bool Boxed { get; init; } = true;
}

/// <summary>Labelled frame drawn behind other cards, e.g. "Rack 1", "Office", "Cloud". Size is set with W and H.</summary>
public sealed record AreaNode : Node
{
    public string Name { get; init; } = "Area";
    public string? Note { get; init; }
    /// <summary>Network whose colour the frame takes (optional).</summary>
    public string? Vlan { get; init; }
    public double H { get; init; } = 400;
    public bool Dashed { get; init; } = true;
}

public sealed record Port
{
    public required string Id { get; init; }
    /// <summary>Label above the jack ("1", "SFP+1", "2.5G").</summary>
    public string? Label { get; init; }
    /// <summary>Label below the jack instead of the connected device's name.</summary>
    public string? Short { get; init; }
    public PortType Type { get; init; } = PortType.Rj45;
    public string? Untagged { get; init; }
    public ImmutableList<string> Tagged { get; init; } = [];

    [JsonIgnore] public bool IsTrunk => Tagged.Count > 0;
}

public sealed record HardwareItem
{
    public string? Icon { get; init; }
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public string? Sub { get; init; }
}

public sealed record Service
{
    public string? Icon { get; init; }
    public string Name { get; init; } = "";
    public string? Note { get; init; }
}

public sealed record Ssid
{
    public string Name { get; init; } = "";
    /// <summary>Shown instead of <see cref="Name"/> in redacted output.</summary>
    public string? RedactedName { get; init; }
    public string? Vlan { get; init; }
    /// <summary>PPSK: one SSID, the password picks the VLAN.</summary>
    public ImmutableList<string> Vlans { get; init; } = [];
}

/// <summary>A named value on a node: "Serial: 2130QWR123", "Warranty until: 2027-03".</summary>
public sealed record NodeField
{
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    /// <summary>Draw "name: value" on the device card (left out of redacted output when redaction.fields is on).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Show { get; init; }
}

public sealed record GuestApp
{
    public string? Icon { get; init; }
    public string Name { get; init; } = "";
    public string? Host { get; init; }
    public string? Note { get; init; }
}
