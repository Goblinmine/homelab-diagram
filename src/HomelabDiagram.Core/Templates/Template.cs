using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Templates;

/// <summary>
/// What a thing is: a key, a label, a palette group and default properties. The palette adds templates, <b>Change type</b>
/// applies one to an existing node (<see cref="Commands.ApplyTemplate"/>), and the planned MCP tools use the same list.
/// Project files never store the template key: a device's role and type, or an item's type, already say what it is.
/// Labels, groups and descriptions are English texts, translated where they are shown.
/// </summary>
public sealed record Template(string Key, string Label, string Group, string Icon, string Description, Func<Node> Create)
{
    /// <summary>Shown in the palette. Some templates are only offered by Change type.</summary>
    public bool InPalette { get; init; } = true;

    /// <summary>Other tab texts that mean the same device template (older names), for <see cref="Matches"/>.</summary>
    public IReadOnlyList<string> AlsoTypes { get; init; } = [];

    /// <summary>Node kind the template creates ("device", "item", "zone"…).</summary>
    public string Kind => Prototype.Kind;

    /// <summary>One node made by the template, kept to compare nodes with (nodes are immutable, so it can be shared).</summary>
    private Node Prototype => _prototype ??= Create();
    private Node? _prototype;

    /// <summary>Marks an English text for translation (the strings test collects these).</summary>
    private static string N(string english) => english;

    private static ImmutableList<Port> Rj45(int n, string prefix = "ether") =>
        [.. Enumerable.Range(1, n).Select(i => new Port { Id = $"{prefix}{i}", Label = i.ToString() })];

    private static ImmutableList<Port> OnePort => [new Port { Id = "eth0" }];

    /// <summary>Every template in palette order, grouped by <see cref="Group"/>.</summary>
    public static IReadOnlyList<Template> All { get; } =
    [
        new("internet", N("Internet"), N("Edge"), "glyph-cloud", N("The cloud your ISP connects you to"),
            () => new InternetNode { Id = "", Ports = [new Port { Id = "wan", Label = "WAN" }] }),
        new("isp", N("ISP router"), N("Edge"), "glyph-router", N("Modem / ONT / ISP router with a port row"),
            () => new DeviceNode
            {
                Id = "", Role = "isp", Name = "ISP router", Type = "ISP router", Icons = ["glyph-router"], ShowPortRow = true,
                Ports = [new Port { Id = "wan", Label = "WAN" }, .. Rj45(4, "lan")],
            }),
        new("firewall", N("Firewall"), N("Edge"), "glyph-shield", N("Router / firewall with WAN and LAN ports"),
            () => new DeviceNode
            {
                Id = "", Role = "firewall", Name = "Firewall", Type = "router/firewall", Icons = ["glyph-shield"], Trunk = true, ShowPortRow = true,
                Ports = [new Port { Id = "wan", Label = "WAN" }, new Port { Id = "lan", Label = "LAN" }],
            }),
        new("cloud", N("Cloud host / service"), N("Edge"), "glyph-cloud", N("A VPS or an online service (DNS, VPN, backup), next to the internet"),
            () => new DeviceNode { Id = "", Role = "cloud", Name = "VPS", Type = "cloud", Icons = ["glyph-cloud"], Ports = OnePort }),
        new("switch", N("Switch"), N("Network"), "glyph-switch", N("8 RJ45 + 2 SFP+ ports in a row"),
            () => new DeviceNode
            {
                Id = "", Role = "switch", Name = "Switch", Type = "switch", Icons = ["glyph-switch"], Trunk = true, ShowPortRow = true,
                Ports = [.. Rj45(8), new Port { Id = "sfpp1", Label = "SFP+1", Type = PortType.Sfp }, new Port { Id = "sfpp2", Label = "SFP+2", Type = PortType.Sfp }],
            }),
        new("ap", N("Access point"), N("Network"), "glyph-antenna", N("Wi-Fi access point with SSIDs"),
            () => new DeviceNode
            {
                Id = "", Role = "ap", Name = "Access point", Type = "access point", Icons = ["glyph-antenna"], Trunk = true,
                Ports = OnePort, Ssids = [new Ssid { Name = "Home", RedactedName = "Home" }],
            }),
        new("server", N("Server"), N("Compute"), "glyph-server", N("Hypervisor host; holds VMs, containers and zones"),
            () => new DeviceNode
            {
                Id = "", Role = "server", Name = "Server", Type = "server", Icons = ["glyph-server"], Trunk = true,
                Ports = [new Port { Id = "nic" }],
            }),
        new("nas", N("NAS"), N("Compute"), "glyph-hdd", N("Storage box; holds pools, shares and containers"),
            () => new DeviceNode { Id = "", Role = "nas", Name = "NAS", Type = "NAS", Icons = ["glyph-hdd"], Ports = OnePort }),
        new("sbc", N("Single-board PC"), N("Compute"), "glyph-sbc", N("Raspberry Pi and the like; holds apps and containers"),
            () => new DeviceNode { Id = "", Role = "server", Name = "Pi", Type = "single-board PC", Icons = ["glyph-sbc"], Ports = OnePort })
        { AlsoTypes = ["single-board computer", "SBC"] },
        new("cluster", N("Cluster"), N("Compute"), "glyph-cluster", N("Proxmox, k3s or Swarm cluster: pick its nodes, put its workloads inside"),
            () => new DeviceNode { Id = "", Role = "cluster", Name = "Cluster", Type = "cluster", Icons = ["glyph-cluster"] }),
        new("workstation", N("Workstation"), N("Compute"), "glyph-desktop", N("Desktop or laptop"),
            () => new DeviceNode { Id = "", Role = "workstation", Name = "Workstation", Type = "workstation", Icons = ["glyph-desktop"], Ports = OnePort }),
        new("client", N("Phone / client"), N("Compute"), "glyph-phone", N("Phone, tablet, TV or another end device"),
            () => new DeviceNode { Id = "", Role = "other", Name = "Phone", Type = "client", Icons = ["glyph-phone"], Ports = OnePort }),
        new("device", N("Other device"), N("Compute"), "glyph-nic", N("KVM, IoT coordinator, printer, …"),
            () => new DeviceNode { Id = "", Role = "other", Name = "Device", Type = "device", Icons = ["glyph-nic"], Ports = OnePort }),
        new("ups", N("UPS"), N("Power"), "glyph-ups", N("Battery backup for your gear"),
            () => new DeviceNode { Id = "", Role = "ups", Name = "UPS", Type = "UPS", Icons = ["glyph-ups"] }),
        new("pdu", N("PDU"), N("Power"), "glyph-pdu", N("Power strip with switched or metered outlets"),
            () => new DeviceNode { Id = "", Role = "pdu", Name = "PDU", Type = "PDU", Icons = ["glyph-pdu"] }),
        new("ct", N("Container (CT)"), N("Inside a device"), "glyph-container", N("LXC container; drop it on a device, a zone or a group"),
            () => new ItemNode { Id = "", Name = "Container", Type = "CT" }),
        new("vm", N("Virtual machine (VM)"), N("Inside a device"), "glyph-desktop", N("Drop it on a device, a zone or a group"),
            () => new ItemNode { Id = "", Name = "VM", Type = "VM" }),
        new("docker", N("Docker container"), N("Inside a device"), "glyph-docker", N("One container; drop it on a device, a zone or a group"),
            () => new ItemNode { Id = "", Name = "Container", Type = "DOCKER", Icons = ["glyph-docker"] }),
        new("app", N("App"), N("Inside a device"), "glyph-app", N("An app or package running on the device itself"),
            () => new ItemNode { Id = "", Name = "App", Type = "APP", Icons = ["glyph-app"] }),
        new("pod", N("Pod"), N("Inside a device"), "glyph-container", N("A Kubernetes pod or workload"),
            () => new ItemNode { Id = "", Name = "Pod", Type = "POD", Icons = ["glyph-container"] }) { InPalette = false },
        new("pool", N("Storage pool"), N("Inside a device"), "glyph-pool", N("Pool or volume; add its datasets or shares as rows"),
            () => new ItemNode { Id = "", Name = "Pool", Type = "POOL", Icons = ["glyph-pool"] }),
        new("zone", N("Zone"), N("Inside a device"), "glyph-zone", N("Bordered area such as a DMZ, Docker or Storage; drop it on a device"),
            () => new ZoneNode { Id = "", Name = "DMZ", Columns = 2 }),
        new("group", N("Group"), N("Inside a device"), "glyph-folder", N("Optional heading for chips inside a zone"),
            () => new GroupNode { Id = "", Name = "Services" }),
        new("note", N("Note"), N("Generic"), "glyph-note", N("Free text anywhere"),
            () => new NoteNode { Id = "", Text = "Note" }),
        // places: frames behind cards; what is inside moves with the frame and the inventory shows it as the location
        new("room", N("Room"), N("Places"), "glyph-area", N("A room or a floor: the cards inside move with it"),
            () => new AreaNode { Id = "", Name = "Room", W = 720, H = 480 }),
        new("rack", N("Rack"), N("Places"), "glyph-rack", N("A rack or a shelf, inside a room or on its own"),
            () => new AreaNode { Id = "", Name = "Rack", W = 640, H = 960, Dashed = false }),
        new("site", N("Site"), N("Places"), "glyph-site", N("Another place with its own internet: parents, office, holiday home"),
            () => new AreaNode { Id = "", Name = "Site", W = 1200, H = 800 }),
        new("provider", N("Cloud provider"), N("Places"), "glyph-cloud", N("Hosts rented from one provider, e.g. Hetzner or AWS"),
            () => new AreaNode { Id = "", Name = "Cloud provider", W = 720, H = 400 }),
        new("area", N("Area"), N("Places"), "glyph-area", N("Labelled frame behind cards, e.g. a rack or a room"),
            () => new AreaNode { Id = "", Name = "Area", W = 600, H = 400 }) { InPalette = false },
        new("vlanTable", N("Network table"), N("Panels"), "glyph-table", N("Lists every network with subnet and policy"),
            () => new VlanTableNode { Id = "" }),
        new("legend", N("Legend"), N("Panels"), "glyph-legend", N("Explains line styles and colours"),
            () => new LegendNode { Id = "" }),
        new("title", N("Title"), N("Panels"), "glyph-title", N("Project title, author and date"),
            () => new TitleNode { Id = "" }),
    ];

    public static Template? Find(string key) => All.FirstOrDefault(t => t.Key == key);

    /// <summary>
    /// The kind a new link from <paramref name="from"/> to <paramref name="to"/> starts as (the link handle's menu offers it
    /// first). From or to a zone, an item or a cluster: a flow, data between apps. Between two boxes, the first that fits: power when one
    /// is a UPS or PDU; a tunnel when one is a cloud host; Wi-Fi when one is an access point, or a router (ISP box, firewall)
    /// and the other device has no free port; else a network cable (it takes free ports, or new ones).
    /// </summary>
    public static LinkKind DefaultLink(Project p, Node from, Node? to = null)
    {
        if (from is ItemNode or ZoneNode || to is ItemNode or ZoneNode) return LinkKind.Flow;
        Node[] ends = to is null ? [from] : [from, to];
        bool Any(Func<Node, bool> test) => ends.Any(test);
        // a cluster has no cable of its own (its nodes do): what goes to it is data, as to the workloads in it
        if (Any(n => n is DeviceNode { IsCluster: true })) return LinkKind.Flow;
        if (Any(n => n is DeviceNode { Role: "ups" or "pdu" }) && ends.All(n => n is DeviceNode)) return LinkKind.Power;
        if (Any(n => n is DeviceNode { Role: "cloud" })) return LinkKind.Tunnel;
        if (Any(n => n is DeviceNode { Role: "ap" })) return LinkKind.Wireless;
        static bool Router(Node? n) => n is DeviceNode { Role: "isp" or "firewall" };
        bool NoFreePort(Node? n) => n is DeviceNode d && Connections.FirstFreePort(p, d.Id) is null;
        if ((Router(from) && NoFreePort(to)) || (Router(to) && NoFreePort(from))) return LinkKind.Wireless;
        return ends.All(n => Commands.Command.CanEnd(LinkKind.Cable, n)) ? LinkKind.Cable : LinkKind.Flow;
    }

    /// <summary>
    /// What "Add container or app" puts into a device, zone or group: a container (CT) on a server (a hypervisor), a Docker
    /// container anywhere else (a NAS, a Pi, a router).
    /// </summary>
    public static Template ContainerFor(Project p, string containerId)
    {
        var n = p.Find(containerId);
        while (n is not null and not DeviceNode) n = n.Parent is { } up ? p.Find(up) : null;
        // a cluster runs pods (k3s), unless it is a Proxmox cluster (containers) or Docker Swarm
        if (n is DeviceNode { IsCluster: true } c)
        {
            var what = $"{c.Name} {c.Type} {c.Os}";
            bool Says(string w) => what.Contains(w, StringComparison.OrdinalIgnoreCase);
            return Find(Says("proxmox") || Says("pve") ? "ct" : Says("swarm") || Says("docker") ? "docker" : "pod")!;
        }
        return Find(n is DeviceNode { Role: "server" } && !(Find("sbc")!.Matches((DeviceNode)n)) ? "ct" : "docker")!;
    }

    /// <summary>Templates a node can change to with <see cref="Commands.ApplyTemplate"/>: those of its own kind, for devices and items.</summary>
    public static IReadOnlyList<Template> For(Node n) =>
        n is DeviceNode or ItemNode ? [.. All.Where(t => t.Kind == n.Kind)] : [];

    /// <summary>True when a device has the role and the tab text this template gives (it was made from it, or changed to it).</summary>
    public bool Matches(DeviceNode d) => Prototype is DeviceNode f && f.Role == d.Role
        && (f.Type.Equals(d.Type, StringComparison.OrdinalIgnoreCase) || AlsoTypes.Contains(d.Type, StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Built-in glyph for an item without an icon of its own, by type: CT container, VM desktop, DOCKER docker, APP app,
    /// POOL and SHARE pool, ZB antenna, anything else container. The canvas and the editor's lists use the same one.
    /// </summary>
    public static string ItemGlyph(string? type) => type?.Trim().ToUpperInvariant() switch
    {
        "VM" => "glyph-desktop",
        "DOCKER" => "glyph-docker",
        "APP" => "glyph-app",
        "POOL" or "SHARE" => "glyph-pool",
        "ZB" => "glyph-antenna",
        _ => "glyph-container",
    };

    /// <summary>
    /// What the editor calls a node, for headings, tooltips and the inventory's Type column: "NAS", "Single-board PC", "VM",
    /// "Docker container", "Zone"… (English; translated where it is shown). A device made from a template (same role and tab
    /// text) is called what the template is called; an item of its own type shows that type.
    /// </summary>
    public static string KindName(Node n) => n switch
    {
        DeviceNode d when Current(d) is { Key: not "device" } t && t.Matches(d) => t.Label,
        DeviceNode d => d.Role switch
        {
            "isp" => N("ISP router"),
            "firewall" => N("Firewall"),
            "switch" => N("Switch"),
            "ap" => N("Access point"),
            "server" => N("Server"),
            "nas" => N("NAS"),
            "workstation" => N("Workstation"),
            "kvm" => N("KVM"),
            "iot" => N("IoT device"),
            "cloud" => N("Cloud host / service"),
            "cluster" => N("Cluster"),
            "ups" => N("UPS"),
            "pdu" => N("PDU"),
            _ => N("Device"),
        },
        ItemNode i => i.Type.ToUpperInvariant() switch
        {
            "VM" => N("VM"),
            "CT" => N("Container"),
            "DOCKER" => N("Docker container"),
            "APP" => N("App"),
            "POD" => N("Pod"),
            "POOL" => N("Storage pool"),
            "SHARE" => N("Share"),
            "ZB" => N("Zigbee device"),
            "" => N("Item"),
            _ => i.Type,
        },
        ZoneNode => N("Zone"),
        GroupNode => N("Group"),
        InternetNode => N("Internet"),
        VlanTableNode => N("Network table"),
        LegendNode => N("Legend"),
        TitleNode => N("Title"),
        NoteNode => N("Note"),
        AreaNode a => AreaKind(a),
        _ => n.Kind,
    };

    /// <summary>
    /// What an area is called: the place it was made as, where that can be told. Its name starts with the place's name
    /// ("Rack 2", "Site parents"), or it has the rack's solid border; else "Area".
    /// </summary>
    private static string AreaKind(AreaNode a)
    {
        var name = a.Name.Trim();
        foreach (var t in All)
            if (t.Prototype is AreaNode { Name: var place } && name.StartsWith(place, StringComparison.OrdinalIgnoreCase)
                && (name.Length == place.Length || !char.IsLetter(name[place.Length])))
                return t.Label;
        return a.Dashed ? N("Area") : N("Rack");
    }

    /// <summary>The template a node matches now: same role and type (device) or type (item); else same role. Null when none fits.</summary>
    public static Template? Current(Node n)
    {
        var options = For(n);
        return n switch
        {
            DeviceNode d => options.FirstOrDefault(t => t.Matches(d))
                            ?? options.FirstOrDefault(t => t.Prototype is DeviceNode f && f.Role == d.Role),
            ItemNode i => options.FirstOrDefault(t => t.Prototype is ItemNode f && f.Type.Equals(i.Type, StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
    }

    /// <summary>
    /// The node turned into what <paramref name="t"/> makes: a device gets the template's role, type and port row, an item its
    /// type. Icons change too, unless the node shows icons the user picked (anything that isn't a built-in glyph). Name,
    /// addresses, ports, networks, hardware, children and notes stay. Null when the template makes another kind of node.
    /// </summary>
    public static Node? Apply(Node n, Template t) => (n, t.Prototype) switch
    {
        (DeviceNode d, DeviceNode f) => d with { Role = f.Role, Type = f.Type, Icons = IconsAfter(d.Icons, f.Icons), ShowPortRow = f.ShowPortRow },
        (ItemNode i, ItemNode f) => i with { Type = f.Type, Icons = IconsAfter(i.Icons, f.Icons) },
        _ => null,
    };

    private static ImmutableList<string> IconsAfter(ImmutableList<string> own, ImmutableList<string> template) =>
        template.Count > 0 && own.All(i => i.StartsWith("glyph-", StringComparison.Ordinal)) ? template : own;

    private static readonly string[] NetworkColors = ["#58a6ff", "#f0883e", "#bc8cff", "#3fb950", "#e3b341", "#39c5cf", "#f85149", "#f778ba", "#a5d6ff", "#7ee787"];

    /// <summary>The next network to add: "LAN" first, then "Network 2", "Network 3"… (<paramref name="numbered"/> words it) with the next colour.</summary>
    public static Vlan NewNetwork(Project p, Func<int, string> numbered)
    {
        var vlans = p.Vlans;
        var name = vlans.Any(v => v.Name.Equals("LAN", StringComparison.OrdinalIgnoreCase))
            ? Enumerable.Range(2, 999).Select(numbered).First(n => vlans.All(v => v.Name != n))
            : "LAN";
        return new Vlan { Id = Commands.Ids.Unique(name, p.HasId), Name = name, Color = NetworkColors[vlans.Count % NetworkColors.Length] };
    }
}
