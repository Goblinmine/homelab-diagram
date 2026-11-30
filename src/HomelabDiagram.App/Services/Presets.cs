using System.Collections.Immutable;
using HomelabDiagram.Core.Model;
using static HomelabDiagram.App.Resources.Text;

namespace HomelabDiagram.App.Services;

/// <summary>A palette entry: what it creates and where it may go.</summary>
public sealed record Preset(string Key, string Label, string Group, string Icon, string Description, Func<Node> Create)
{
    public string Kind => Create().Kind;
}

public static class Presets
{
    private static ImmutableList<Port> Rj45(int n, string prefix = "ether") =>
        [.. Enumerable.Range(1, n).Select(i => new Port { Id = $"{prefix}{i}", Label = i.ToString() })];

    public static readonly IReadOnlyList<Preset> All =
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
                Ports = [new Port { Id = "eth0" }], Ssids = [new Ssid { Name = "Home", RedactedName = "Home" }],
            }),
        new("server", N("Server"), N("Compute"), "glyph-server", N("Hypervisor host; holds VMs, containers and zones"),
            () => new DeviceNode
            {
                Id = "", Role = "server", Name = "Server", Type = "server", Icons = ["glyph-server"], Trunk = true,
                Ports = [new Port { Id = "nic" }],
            }),
        new("nas", N("NAS"), N("Compute"), "glyph-hdd", N("Storage box"),
            () => new DeviceNode { Id = "", Role = "nas", Name = "NAS", Type = "NAS", Icons = ["glyph-hdd"], Ports = [new Port { Id = "eth0" }] }),
        new("workstation", N("Workstation"), N("Compute"), "glyph-desktop", N("Desktop or laptop"),
            () => new DeviceNode { Id = "", Role = "workstation", Name = "Workstation", Type = "workstation", Icons = ["glyph-desktop"], Ports = [new Port { Id = "eth0" }] }),
        new("device", N("Other device"), N("Compute"), "glyph-nic", N("KVM, IoT coordinator, printer, …"),
            () => new DeviceNode { Id = "", Role = "other", Name = "Device", Type = "device", Icons = ["glyph-nic"], Ports = [new Port { Id = "eth0" }] }),
        new("zone", N("Zone"), N("Inside a server"), "glyph-zone", N("Bordered area such as a DMZ; drop it on a server"),
            () => new ZoneNode { Id = "", Name = "DMZ", Columns = 2 }),
        new("group", N("Group"), N("Inside a server"), "glyph-folder", N("Optional heading for chips inside a zone"),
            () => new GroupNode { Id = "", Name = "Services" }),
        new("guest", N("VM / container"), N("Inside a server"), "glyph-container", N("Drop it on a server, a zone or a group"),
            () => new GuestNode { Id = "", Name = "Container", GuestKind = "CT" }),
        new("note", N("Note"), N("Generic"), "glyph-note", N("Free text anywhere"),
            () => new NoteNode { Id = "", Text = "Note" }),
        new("area", N("Area"), N("Generic"), "glyph-area", N("Labelled frame behind cards, e.g. a rack or a room"),
            () => new AreaNode { Id = "", Name = "Area", W = 600, H = 400 }),
        new("vlanTable", N("Network table"), N("Panels"), "glyph-table", N("Lists every network with subnet and policy"),
            () => new VlanTableNode { Id = "" }),
        new("legend", N("Legend"), N("Panels"), "glyph-legend", N("Explains line styles and colours"),
            () => new LegendNode { Id = "" }),
        new("title", N("Title"), N("Panels"), "glyph-title", N("Project title, author and date"),
            () => new TitleNode { Id = "" }),
    ];

    public static Preset? Find(string key) => All.FirstOrDefault(p => p.Key == key);

    private static readonly string[] NetworkColors = ["#58a6ff", "#f0883e", "#bc8cff", "#3fb950", "#e3b341", "#39c5cf", "#f85149", "#f778ba", "#a5d6ff", "#7ee787"];

    /// <summary>The next network to add: "LAN" first, then "Network 2", "Network 3"… with the next colour.</summary>
    public static Vlan NewNetwork(Project p, Func<int, string> numbered)
    {
        var vlans = p.Vlans;
        var name = vlans.Any(v => v.Name.Equals("LAN", StringComparison.OrdinalIgnoreCase))
            ? Enumerable.Range(2, 999).Select(numbered).First(n => vlans.All(v => v.Name != n))
            : "LAN";
        return new Vlan { Id = HomelabDiagram.Core.Commands.Ids.Unique(name, p.HasId), Name = name, Color = NetworkColors[vlans.Count % NetworkColors.Length] };
    }
}
