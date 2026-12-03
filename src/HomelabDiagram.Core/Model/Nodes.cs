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
[JsonDerivedType(typeof(ItemNode), "item")]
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
    /// <summary>
    /// Locked on the canvas (top-level nodes only): it can't be dragged, resized, nudged or box-selected, and arranging or
    /// making room leaves it where it is. Its name (a card's tab, an area's or a note's name, the lock badge of a panel) still
    /// selects it; what is inside it stays editable. Never drawn in an export.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Locked { get; init; }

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
        ItemNode => "item",
        TitleNode => "title",
        VlanTableNode => "vlanTable",
        LegendNode => "legend",
        NoteNode => "note",
        AreaNode => "area",
        _ => "unknown",
    };

    /// <summary>The overlay networks a device or an item is a member of (ids; empty for other nodes).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> OverlayIds => this switch
    {
        DeviceNode { Overlays: { } o } => o,
        ItemNode { Overlays: { } o } => o,
        _ => [],
    };

    /// <summary>Name shown in the UI (falls back to the id).</summary>
    [JsonIgnore]
    public string DisplayName => this switch
    {
        InternetNode i => i.Name,
        DeviceNode d => d.Name,
        ZoneNode z => z.Name,
        GroupNode g => g.Name,
        ItemNode i => i.Name,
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
    /// <summary>
    /// How the editor arranges and links it ("Arranged as" in the panel): isp, firewall, switch, ap, workstation, kvm, server,
    /// nas, iot, cloud, cluster, ups, pdu, other, or a text of your own (arranged as other). It decides the row it is placed in,
    /// which links it suggests (power from a UPS or PDU, Wi-Fi from an access point, a tunnel to a cloud host) and a few looks.
    /// </summary>
    public string Role { get; init; } = "other";
    /// <summary>
    /// The id of the template the card was made from or last changed to ("switch", "sbc", "ups"…): what the panel's Type
    /// shows. Missing: the editor tells it from the role and the tab text. Set by the editor when a type is picked.
    /// </summary>
    public string? Template { get; init; }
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
    /// <summary>Overlay networks (Tailscale, ZeroTier…) the device is a member of: network ids. A dot each, at the end of the tab.</summary>
    public ImmutableList<string>? Overlays { get; init; }
    /// <summary>A cluster's nodes (role <c>cluster</c>): ids of the devices or items it runs on, e.g. the Proxmox hosts or the
    /// k3s VMs. Drawn as a NODES line on the card; the cluster holds the workloads that aren't tied to one node.</summary>
    public ImmutableList<string>? Members { get; init; }
    /// <summary>
    /// Sections of the panel this kind of device doesn't need, hidden until "Show all options" (set by its template; a section
    /// that holds something always shows): model, address, ports, wifi, hardware, services, members, items (what runs inside it).
    /// Missing: the template's list. Nothing is forbidden: the card can still hold all of it.
    /// </summary>
    public ImmutableList<string>? Hide { get; init; }

    /// <summary>A cluster card (Proxmox, k3s, Swarm, Ceph): dashed border, a NODES line, workloads inside.</summary>
    [JsonIgnore]
    public bool IsCluster => Role == "cluster";
}

/// <summary>Bordered area inside a device, e.g. the DMZ or "Docker". Holds groups and items laid out in columns.</summary>
public sealed record ZoneNode : Node
{
    public string Name { get; init; } = "Zone";
    public string? Vlan { get; init; }
    public string? Note { get; init; }
    public int Columns { get; init; } = 4;
}

/// <summary>Heading with item chips below it, inside a zone.</summary>
public sealed record GroupNode : Node
{
    public string Name { get; init; } = "Group";
    /// <summary>Zone column (0-based) the group sits in.</summary>
    public int Column { get; init; }
}

/// <summary>
/// Anything with its own name, address or ID that runs on or lives in a device: a VM, a container, an app, a pod, a storage
/// pool, a share, a Zigbee device. A chip inside a zone or group, a wider card directly inside a device.
/// </summary>
public sealed record ItemNode : Node
{
    public string Name { get; init; } = "Item";
    /// <summary>Short kind text shown before the ref: "CT", "VM", "DOCKER", "APP", "POD", "POOL", "SHARE", "ZB"… (up to 16 characters; may be empty).</summary>
    public string Type { get; init; } = "";
    /// <summary>The item's ID where it runs: a Proxmox VMID ("200"), a pod or container name. Shown after the type, e.g. "CT 200".</summary>
    public string? Ref { get; init; }
    /// <summary>Full IP, or ".49" style host part inside a zone.</summary>
    public string? Ip { get; init; }
    public string? Vlan { get; init; }
    public ImmutableList<string> Icons { get; init; } = [];
    public string? Note { get; init; }
    public string? Host { get; init; }
    public string? Internal { get; init; }
    /// <summary>"public" (reverse proxy, open), "local" (reverse proxy, LAN/VPN only) or null.</summary>
    public string? Exposure { get; init; }
    /// <summary>Runs its apps as Docker containers (draws the Docker badge).</summary>
    public bool Docker { get; init; }
    /// <summary>Cluster member the item runs on.</summary>
    public string? ClusterNode { get; init; }
    /// <summary>One row per app, dataset or share inside the item.</summary>
    public ImmutableList<ItemRow> Rows { get; init; } = [];
    /// <summary>Zone column (0-based) when the item sits directly in a zone, without a group.</summary>
    public int Column { get; init; }
    /// <summary>Overlay networks (Tailscale, ZeroTier…) the item is a member of: network ids. A dot each, after the name.</summary>
    public ImmutableList<string>? Overlays { get; init; }

    /// <summary>"CT 200", "POD web-0"; null without a ref.</summary>
    [JsonIgnore]
    public string? TypeAndRef => string.IsNullOrWhiteSpace(Ref) ? null : string.IsNullOrWhiteSpace(Type) ? Ref : $"{Type} {Ref}";

    /// <summary>What a card shows for the item's kind: "CT 200", or the type alone without a ref ("DOCKER"); null with neither.</summary>
    [JsonIgnore]
    public string? TypeLabel => TypeAndRef ?? (string.IsNullOrWhiteSpace(Type) ? null : Type);

    /// <summary>The ref when it is a number ("149"): a chip in a zone without an IP shows it as the last part of its address.</summary>
    [JsonIgnore]
    public string? NumericRef => Ref is { Length: > 0 and <= 9 } r && r.All(char.IsAsciiDigit)
        ? int.Parse(r, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture)
        : null;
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
    /// <summary>Rows to show, in order (trunk, access, console, logical (tunnels), wireless, power, flow, speed, public, internal, lan, ticks).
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
    /// <summary>
    /// What kind of place it is: room, rack, site, provider (a cloud provider) or other. The panel's Type, the kind shown for it
    /// and in the inventory's Location column. Missing: the editor tells it from the name ("Rack 2") or the solid border (a rack).
    /// </summary>
    public string? Place { get; init; }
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

/// <summary>A row inside an item: an app in a container, a dataset or share in a pool.</summary>
public sealed record ItemRow
{
    public string? Icon { get; init; }
    public string Name { get; init; } = "";
    public string? Host { get; init; }
    public string? Note { get; init; }
}
