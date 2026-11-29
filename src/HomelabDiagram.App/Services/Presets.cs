using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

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
        new("internet", "Internet", "Edge", "glyph-cloud", "The cloud your ISP connects you to",
            () => new InternetNode { Id = "", Ports = [new Port { Id = "wan", Label = "WAN" }] }),
        new("isp", "ISP router", "Edge", "glyph-router", "Modem / ONT / ISP router with a port row",
            () => new DeviceNode
            {
                Id = "", Role = "isp", Name = "ISP router", Type = "ISP router", Icons = ["glyph-router"], ShowPortRow = true,
                Ports = [new Port { Id = "wan", Label = "WAN" }, .. Rj45(4, "lan")],
            }),
        new("firewall", "Firewall", "Edge", "glyph-shield", "Router / firewall with WAN and LAN ports",
            () => new DeviceNode
            {
                Id = "", Role = "firewall", Name = "Firewall", Type = "router/firewall", Icons = ["glyph-shield"], Trunk = true, ShowPortRow = true,
                Ports = [new Port { Id = "wan", Label = "WAN" }, new Port { Id = "lan", Label = "LAN" }],
            }),
        new("switch", "Switch", "Network", "glyph-switch", "8 RJ45 + 2 SFP+ ports in a row",
            () => new DeviceNode
            {
                Id = "", Role = "switch", Name = "Switch", Type = "switch", Icons = ["glyph-switch"], Trunk = true, ShowPortRow = true,
                Ports = [.. Rj45(8), new Port { Id = "sfpp1", Label = "SFP+1", Type = PortType.Sfp }, new Port { Id = "sfpp2", Label = "SFP+2", Type = PortType.Sfp }],
            }),
        new("ap", "Access point", "Network", "glyph-antenna", "Wi-Fi access point with SSIDs",
            () => new DeviceNode
            {
                Id = "", Role = "ap", Name = "Access point", Type = "access point", Icons = ["glyph-antenna"], Trunk = true,
                Ports = [new Port { Id = "eth0" }], Ssids = [new Ssid { Name = "Home", RedactedName = "Home" }],
            }),
        new("server", "Server", "Compute", "glyph-server", "Hypervisor host; holds VMs, containers and zones",
            () => new DeviceNode
            {
                Id = "", Role = "server", Name = "Server", Type = "server", Icons = ["glyph-server"], Trunk = true,
                Ports = [new Port { Id = "nic" }],
            }),
        new("nas", "NAS", "Compute", "glyph-hdd", "Storage box",
            () => new DeviceNode { Id = "", Role = "nas", Name = "NAS", Type = "NAS", Icons = ["glyph-hdd"], Ports = [new Port { Id = "eth0" }] }),
        new("workstation", "Workstation", "Compute", "glyph-desktop", "Desktop or laptop",
            () => new DeviceNode { Id = "", Role = "workstation", Name = "Workstation", Type = "workstation", Icons = ["glyph-desktop"], Ports = [new Port { Id = "eth0" }] }),
        new("device", "Other device", "Compute", "glyph-nic", "KVM, IoT coordinator, printer, …",
            () => new DeviceNode { Id = "", Role = "other", Name = "Device", Type = "device", Icons = ["glyph-nic"], Ports = [new Port { Id = "eth0" }] }),
        new("zone", "Zone", "Inside a server", "glyph-zone", "Bordered area such as a DMZ; drop it on a server",
            () => new ZoneNode { Id = "", Name = "DMZ", Columns = 2 }),
        new("group", "Group", "Inside a server", "glyph-folder", "Optional heading for chips inside a zone",
            () => new GroupNode { Id = "", Name = "Services" }),
        new("guest", "VM / container", "Inside a server", "glyph-container", "Drop it on a server, a zone or a group",
            () => new GuestNode { Id = "", Name = "Container", GuestKind = "CT" }),
        new("vlanTable", "Network table", "Panels", "glyph-table", "Lists every network with subnet and policy",
            () => new VlanTableNode { Id = "" }),
        new("legend", "Legend", "Panels", "glyph-legend", "Explains line styles and colours",
            () => new LegendNode { Id = "" }),
        new("title", "Title", "Panels", "glyph-title", "Project title, author and date",
            () => new TitleNode { Id = "" }),
    ];

    public static Preset? Find(string key) => All.FirstOrDefault(p => p.Key == key);
}
