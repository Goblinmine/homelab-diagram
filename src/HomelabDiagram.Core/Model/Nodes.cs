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
[JsonDerivedType(typeof(CardNode), "card")]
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
        CardNode => "card",
        _ => "unknown",
    };

    /// <summary>The interfaces of a device or an item besides its main address (empty for other nodes).</summary>
    [JsonIgnore]
    public ImmutableList<NetInterface> Nics => this switch
    {
        DeviceNode { Interfaces: { } i } => i,
        ItemNode { Interfaces: { } i } => i,
        _ => [],
    };

    /// <summary>The device or item with each interface changed; other nodes as they are.</summary>
    public Node WithNics(Func<NetInterface, NetInterface> change) => Nics.IsEmpty ? this : this switch
    {
        DeviceNode d => d with { Interfaces = [.. Nics.Select(change)] },
        ItemNode i => i with { Interfaces = [.. Nics.Select(change)] },
        _ => this,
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
        CardNode c => c.Name,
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
    /// <summary>Optional shortcuts to services on this device, in display order.</summary>
    public ImmutableList<DeviceConnection>? Connections { get; init; }
    /// <summary>The address alone ("192.168.1.10"); with dhcp a reserved or known one, or missing.</summary>
    public string? Ip { get; init; }
    /// <summary>More network interfaces than the main address (ip), each with its own address: one line each on the card.</summary>
    public ImmutableList<NetInterface>? Interfaces { get; init; }
    /// <summary>Gets its address by DHCP: the card shows "DHCP", after the IP when there is one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dhcp { get; init; }
    /// <summary>Public hostname part, shown as host.domain in blue. With a dot at the end it is a full name, shown as it is ("router.dyndns.org.").</summary>
    public string? Host { get; init; }
    /// <summary>Local DNS name, shown as name.internal, or the project's meta.localDomain instead of internal.</summary>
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
    /// <summary>Only combine complete, adjacent switch/device pairs. Never hide a loose port.</summary>
    [JsonIgnore]
    public bool HasPatchPairs => Template == "patch-panel" && Ports.Count > 0 && Ports.Count % 2 == 0 &&
        Enumerable.Range(0, Ports.Count / 2).All(i => Ports[i * 2].Id is ['s', _, ..] &&
            Ports[i * 2 + 1].Id == "d" + Ports[i * 2].Id[1..]);
    /// <summary>Draw separate numbered outlets for outgoing power links on a UPS or PDU.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowPowerRow { get; init; }
    /// <summary>Number of power outlets, including unused ones (1–48). Defaults to eight.</summary>
    public int? OutletCount { get; init; }
    /// <summary>Titled, non-overlapping ranges of power outlets. Both endpoints are inclusive.</summary>
    public ImmutableList<OutletGroup>? OutletGroups { get; init; }
    [JsonIgnore] public bool HasPowerRow => ShowPowerRow && Role is "ups" or "pdu";
    [JsonIgnore] public int Outlets => Math.Clamp(OutletCount ?? 8, 1, Commands.Command.MaxOutlets);
    /// <summary>How many rows the port row has: 2 = two rows of jacks, as on a 24- or 48-port switch. Missing: one.</summary>
    public int? PortRows { get; init; }
    /// <summary>With two rows, how the ports fill them, each run of one port type by itself. Missing: down the columns.</summary>
    public PortOrder? PortOrder { get; init; }
    /// <summary>With two rows: links from the upper row leave the card at the top, links from the lower row at the bottom, so
    /// each link shows which row its port is in (a link to a card on the other side goes around the card). Routes made by hand
    /// stay as they are.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PortRowSides { get; init; }
    /// <summary>Patch panel jack colours only. Missing means VLAN. Cable styling is independent.</summary>
    public JackColorMode? JackColors { get; init; }
    public ImmutableList<HardwareItem> Hardware { get; init; } = [];
    public ImmutableList<Service> Services { get; init; } = [];
    /// <summary>How many columns the services are drawn in, side by side in list order (1–4; 1 = one below the other).
    /// Missing: up to 3.</summary>
    public int? ServiceColumns { get; init; }
    /// <summary>
    /// Where what runs inside (the items: VMs, containers, apps, pools, and the zones) goes: beside the services (missing), under
    /// the services with the hardware a column on the left (belowServices), or under the hardware and the services (below).
    /// </summary>
    public ItemsAt? ItemsAt { get; init; }
    public ImmutableList<Ssid> Ssids { get; init; } = [];
    /// <summary>Overlay networks (Tailscale, ZeroTier…) the device is a member of: network ids. A dot each, at the end of the tab.</summary>
    public ImmutableList<string>? Overlays { get; init; }
    /// <summary>A cluster's nodes (role <c>cluster</c>): ids of the devices or items it runs on, e.g. the Proxmox hosts or the
    /// k3s VMs. Drawn as a NODES line on the card; the cluster holds the workloads that aren't tied to one node.</summary>
    public ImmutableList<string>? Members { get; init; }
    /// <summary>
    /// Sections of the panel this kind of device doesn't need, hidden until "Show all options" (set by its template; a section
    /// that holds something always shows): model, address, connections, ports, wifi, hardware, services, members, items (what runs inside it).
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
/// pool, a share, a Zigbee device. A chip inside a zone or group, a wider card directly inside a device. An item may hold
/// items, one level deep (a TrueNAS VM its pools, a Docker VM its containers): it is then drawn as a guest card with them inside.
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
    /// <summary>Gets its address by DHCP: the card shows "DHCP", after the IP when there is one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dhcp { get; init; }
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
    /// <summary>How many columns the items inside it are laid out in, on a wide card directly in a device (1–4; missing: one).
    /// As a chip in a zone column they are always one below the other.</summary>
    public int? Columns { get; init; }
    /// <summary>Overlay networks (Tailscale, ZeroTier…) the item is a member of: network ids. A dot each, after the name.</summary>
    public ImmutableList<string>? Overlays { get; init; }
    /// <summary>A storage pool's disks and how full it is (on a POOL item): drawn as a box with a usage bar and a drawing per
    /// disk, grouped by vdev, above the rows (datasets, shares). Missing: a plain item card.</summary>
    public PoolInfo? Pool { get; init; }
    /// <summary>In a card: the box's cell in the card's grid (0-based column and row). Missing: the editor places it, along the
    /// arrows between the boxes.</summary>
    public GridCell? Cell { get; init; }
    /// <summary>More network interfaces than the main address (ip), each with its own address: one line each on the card.</summary>
    public ImmutableList<NetInterface>? Interfaces { get; init; }
    /// <summary>In a card: the box's border, dashed or dotted (something outside the lab: users, the indexer sites). Missing: solid.</summary>
    public BoxBorder? Border { get; init; }
    /// <summary>
    /// In a card: the device or item the box stands for (its id). What the box leaves out (name, icons, type, ref, note, host,
    /// rows) comes from it, so the box stays as that card is when it is renamed or changed.
    /// </summary>
    public string? Of { get; init; }

    /// <summary>The item has pool details to draw (disks or usage).</summary>
    [JsonIgnore]
    public bool HasPool => Pool is { } p && p.HasContent;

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
    /// <summary>Rows to show, in order (trunk, access, bond, console, logical (tunnels), wireless, powerline, power, flow, speed, public, internal, lan, ticks, overlay).
    /// Null = automatic: a row for everything the diagram uses.</summary>
    public ImmutableList<string>? Rows { get; init; }
    /// <summary>Own text per row key, replacing the default.</summary>
    public ImmutableDictionary<string, string> Labels { get; init; } = ImmutableDictionary<string, string>.Empty;
}

/// <summary>Where a device card puts what runs inside it (items and zones), next to its hardware and services.</summary>
public enum ItemsAt
{
    /// <summary>Side by side with the hardware and the services (the default).</summary>
    [JsonStringEnumMemberName("side")] Side,
    /// <summary>Under the services; the hardware stays a column on the left.</summary>
    [JsonStringEnumMemberName("belowServices")] BelowServices,
    /// <summary>In a row under the hardware and the services.</summary>
    [JsonStringEnumMemberName("below")] Below,
}

/// <summary>Which edge of a device card a jack of its port row sits at.</summary>
public enum JackSide
{
    /// <summary>In the port row at the top, beside the model and address lines (the default).</summary>
    [JsonStringEnumMemberName("top")] Top,
    /// <summary>In a port row at the bottom, under the hardware, the services and what runs inside.</summary>
    [JsonStringEnumMemberName("bottom")] Bottom,
}

/// <summary>How a device's ports fill a port row of two rows.</summary>
public enum PortOrder
{
    /// <summary>Down the columns: 1 above 2, 3 above 4 (odd ports on top).</summary>
    [JsonStringEnumMemberName("columns")] Columns,
    /// <summary>Along the rows: the first half on top, the second half below (1–24 above 25–48).</summary>
    [JsonStringEnumMemberName("rows")] Rows,
}

public enum JackColorMode
{
    [JsonStringEnumMemberName("vlan")] Vlan,
    [JsonStringEnumMemberName("custom")] Custom,
    [JsonStringEnumMemberName("split")] Split,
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

/// <summary>
/// A card of your own, for what the network's cards don't show: a title, a line under it, free text, a table of rows (the port
/// forwards: port, where to, protocols) and boxes with arrows between them (who connects to whom, where the backups go). Its
/// boxes are the items inside it, in a grid; the links between them are drawn inside the card.
/// </summary>
public sealed record CardNode : Node
{
    public string Name { get; init; } = "Card";
    /// <summary>The line under the title, e.g. "who connects to whom · arrow = who opens the connection".</summary>
    public string? Note { get; init; }
    /// <summary>Free text under the title; line breaks are kept.</summary>
    public string? Text { get; init; }
    /// <summary>A table under the text, one row each (a port forward, a rule, a job): key, icon, name, note and badges.</summary>
    public ImmutableList<CardRow> Rows { get; init; } = [];
    /// <summary>The last line, under everything (a footnote).</summary>
    public string? Footer { get; init; }
    /// <summary>Which way the editor lays out boxes that have no cell yet, along the arrows between them: down (missing) or right.</summary>
    public FlowDirection? Direction { get; init; }
}

/// <summary>Which way a card's boxes are laid out along their arrows.</summary>
public enum FlowDirection
{
    /// <summary>From the top down: a box below the boxes its arrows come from.</summary>
    [JsonStringEnumMemberName("down")] Down,
    /// <summary>From left to right: a box right of the boxes its arrows come from.</summary>
    [JsonStringEnumMemberName("right")] Right,
}

/// <summary>A box's border in a card.</summary>
public enum BoxBorder
{
    [JsonStringEnumMemberName("solid")] Solid,
    [JsonStringEnumMemberName("dashed")] Dashed,
    /// <summary>Round dots: something outside the lab (users, a website).</summary>
    [JsonStringEnumMemberName("dotted")] Dotted,
}

/// <summary>A cell of a card's grid, 0-based from the top left.</summary>
public sealed record GridCell
{
    public int Column { get; init; }
    public int Row { get; init; }
}

/// <summary>A row of a card's table: "80, 443 · Traefik · every *.example.com site · TCP UDP".</summary>
public sealed record CardRow
{
    /// <summary>The first column, in monospace: a port ("80, 443"), a time, a number.</summary>
    public string? Key { get; init; }
    public string? Icon { get; init; }
    public string Name { get; init; } = "";
    public string? Note { get; init; }
    /// <summary>Short words in pills at the end of the row: TCP, UDP, LAN…</summary>
    public ImmutableList<string> Badges { get; init; } = [];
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
    /// <summary>Saved #RRGGBB jack colour on the switch side. Used for custom and split views only.</summary>
    public string? FrontColor { get; init; }
    [JsonIgnore]
    public string? PatchColor => Id.StartsWith('s') && FrontColor is { Length: 7 } && Themes.Theme.IsColor(FrontColor) ? FrontColor : null;
    /// <summary>Label above the jack ("1", "SFP+1", "2.5G").</summary>
    public string? Label { get; init; }
    /// <summary>Label below the jack instead of the connected device's name.</summary>
    public string? Short { get; init; }
    public PortType Type { get; init; } = PortType.Rj45;
    /// <summary>
    /// Key of one of the project's port types (<see cref="Project.PortTypes"/>): the jack is drawn with its picture and width, and a
    /// drag from it makes its link. <see cref="Type"/> stays for older versions ("other" as the editor sets it).
    /// </summary>
    [JsonPropertyName("portType")]
    public string? CustomType { get; init; }
    public string? Untagged { get; init; }
    public ImmutableList<string> Tagged { get; init; } = [];
    /// <summary>
    /// Where the jack sits on a device that shows its ports as a row: in the row at the top (missing) or in a row at the bottom
    /// of the card, as a firewall's LAN ports under its hardware and services, cabled down to the switch. Ports without a row
    /// ignore it.
    /// </summary>
    public JackSide? Side { get; init; }

    [JsonIgnore] public bool IsTrunk => Tagged.Count > 0;
    /// <summary>The jack sits in the port row at the bottom of its card.</summary>
    [JsonIgnore] public bool AtBottom => Side == JackSide.Bottom;
}

/// <summary>
/// A network interface of a device or item with an address of its own: a second network card, a VLAN interface on a firewall's
/// trunk, a management port. The card's main address (ip) is where the device is reached; these are the others.
/// </summary>
public sealed record NetInterface
{
    /// <summary>Its name on the host: "eth1", "igc1.20", "vmbr1".</summary>
    public string Name { get; init; } = "";
    /// <summary>The address alone ("10.0.20.5"); with dhcp a reserved or known one, or missing.</summary>
    public string? Ip { get; init; }
    /// <summary>Gets its address by DHCP.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dhcp { get; init; }
    /// <summary>Local name on this interface, shown as name.internal like a card's.</summary>
    public string? Internal { get; init; }
    /// <summary>The network it is in: its key.</summary>
    public string? Vlan { get; init; }
}

public sealed record OutletGroup(string Title, int First, int Last);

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
    /// <summary>
    /// Key of the project's SSID (<see cref="Project.Ssids"/>) this device broadcasts. Name, redacted name and networks are that
    /// one's, copied here so everything that reads a device's SSIDs (older versions too) finds them. An entry without a key
    /// (an older file, an import) gets one, and its SSID a place in the project's list (<c>ProjectSsids.Sync</c>).
    /// </summary>
    public string? Id { get; init; }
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

/// <summary>
/// A storage pool's details: how full it is and its disks, one entry per vdev or disk group ("data · RAIDZ1, 7 × HDD").
/// The header shows the name, the layout summary and "48 % used · 44.2 TiB free · 85.6 TiB usable".
/// </summary>
public sealed record PoolInfo
{
    /// <summary>From this share used the bar turns orange, unless the pool sets its own (<see cref="WarnPercent"/>).</summary>
    public const double DefaultWarnPercent = 85;

    /// <summary>How full the pool is, in percent (0–100): the usage bar, orange from 85 % or from warnPercent.</summary>
    public double? UsedPercent { get; init; }
    /// <summary>From this percent used (0–100) the usage bar turns orange. Missing: 85.</summary>
    public double? WarnPercent { get; init; }
    /// <summary>Free space as text, e.g. "44.2 TiB".</summary>
    public string? Free { get; init; }
    /// <summary>Usable size as text, e.g. "85.6 TiB".</summary>
    public string? Usable { get; init; }
    /// <summary>Short summary after the name, e.g. "7 HDD + 2 SSD". Missing: counted from the vdevs.</summary>
    public string? Layout { get; init; }
    /// <summary>The disks, one entry per vdev or disk group (data, special, log, cache, spare…), in order.</summary>
    public ImmutableList<PoolVdev> Vdevs { get; init; } = [];

    /// <summary>Anything to draw: a vdev, the use in percent, the free or usable space.</summary>
    [JsonIgnore]
    public bool HasContent => Vdevs.Count > 0 || UsedPercent is not null || !string.IsNullOrWhiteSpace(Free) || !string.IsNullOrWhiteSpace(Usable);

    /// <summary>The layout summary as shown: its own, else the disks counted by kind ("7 HDD + 2 SSD"); null without either.</summary>
    [JsonIgnore]
    public string? Summary => !string.IsNullOrWhiteSpace(Layout) ? Layout.Trim()
        : Vdevs.Count == 0 ? null
        : string.Join(" + ", Vdevs.GroupBy(v => v.Disk).Select(g => $"{g.Sum(v => Math.Max(0, v.Count))} {PoolVdev.DiskName(g.Key)}"));
}

/// <summary>What a disk is: drawn as a 3.5" drive, a 2.5" SSD or an M.2 stick.</summary>
public enum DiskKind
{
    [JsonStringEnumMemberName("hdd")] Hdd,
    [JsonStringEnumMemberName("ssd")] Ssd,
    [JsonStringEnumMemberName("nvme")] Nvme,
}

/// <summary>One vdev or disk group of a pool: its role, its layout and its disks (all of one kind and model).</summary>
public sealed partial record PoolVdev
{
    /// <summary>What it is for: data, special, log, cache, spare, dedup… (free text). Shown as "data · RAIDZ1".</summary>
    public string? Role { get; init; }
    /// <summary>How the disks are combined: RAIDZ1, RAIDZ2, RAIDZ3, mirror, stripe, single disk, SHR, RAID5… (free text).</summary>
    public string? Layout { get; init; }
    /// <summary>hdd, ssd or nvme: how each disk is drawn.</summary>
    public DiskKind Disk { get; init; } = DiskKind.Hdd;
    /// <summary>How many disks (1–100).</summary>
    public int Count { get; init; } = 1;
    /// <summary>The disk model, e.g. "Seagate Exos 16 TB" (shown as "7× Seagate Exos 16 TB"); mixed models joined with " + ".</summary>
    public string? Model { get; init; }
    /// <summary>The last line, e.g. "metadata · 22 / 118 GiB used". Missing: how many disks may fail, told from the layout
    /// ("1 disk may fail", "no redundancy").</summary>
    public string? Note { get; init; }

    /// <summary>"HDD", "SSD", "NVMe".</summary>
    public static string DiskName(DiskKind k) => k switch { DiskKind.Ssd => "SSD", DiskKind.Nvme => "NVMe", _ => "HDD" };

    /// <summary>"data · RAIDZ1": the role and the layout, either alone; null with neither.</summary>
    [JsonIgnore]
    public string? Title => string.Join(" · ", new[] { Role, Layout }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim())) is { Length: > 0 } t ? t : null;

    /// <summary>The model line: "7× Seagate Exos 16 TB" (the count only for more than one disk of one model).</summary>
    [JsonIgnore]
    public string? ModelLine
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model)) return null;
            var m = Model.Trim();
            return Count > 1 && !m.Contains(" + ", StringComparison.Ordinal) && !CountPrefix().IsMatch(m) ? $"{Count}× {m}" : m;
        }
    }

    /// <summary>
    /// How many disks may fail without losing data, told from the layout: RAIDZ1, RAID5, SHR → 1; RAIDZ2, RAID6, SHR-2 → 2;
    /// RAIDZ3 → 3; a mirror or RAID1 of n disks → n − 1; a stripe, RAID0 or a single disk → 0. Null for a layout it doesn't
    /// know, and for a cache or a spare, which holds no data of its own.
    /// </summary>
    [JsonIgnore]
    public int? DisksMayFail
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Layout)) return null;
            if (Role?.Trim().ToLowerInvariant() is "cache" or "l2arc" or "spare" or "hot spare") return null;
            return Layout.Trim().ToLowerInvariant().Replace("-", "").Replace(" ", "") switch
            {
                "raidz" or "raidz1" or "raid5" or "shr" or "shr1" => 1,
                "raidz2" or "raid6" or "shr2" => 2,
                "raidz3" => 3,
                "mirror" or "raid1" => Math.Max(1, Count) - 1,
                "stripe" or "raid0" or "single" or "singledisk" or "basic" or "jbod" => 0,
                _ => null,
            };
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d+\s*[×x]\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex CountPrefix();
}

/// <summary>A row inside an item: an app in a container, a dataset or share in a pool.</summary>
public sealed record ItemRow
{
    public string? Icon { get; init; }
    public string Name { get; init; } = "";
    public string? Host { get; init; }
    public string? Note { get; init; }
}
