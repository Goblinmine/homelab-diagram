using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;
using static HomelabDiagram.App.Resources.Text;

namespace HomelabDiagram.App.Services;

/// <summary>What the editor calls things: device roles, item types and node kinds (English, translated where shown).</summary>
public static class NodeKinds
{
    /// <summary>Device roles for the role list (any other text is a custom role).</summary>
    public static readonly (string Value, string Text)[] Roles =
    [
        ("isp", N("ISP router / modem")), ("firewall", N("Firewall / router")), ("switch", N("Switch")), ("ap", N("Access point")),
        ("server", N("Server / hypervisor")), ("nas", N("NAS")), ("workstation", N("Workstation")), ("kvm", N("KVM")), ("iot", N("IoT")),
        ("cloud", N("Cloud host / service")), ("cluster", N("Cluster")), ("ups", N("UPS")), ("pdu", N("PDU")), ("other", N("Other")),
    ];

    /// <summary>Item types for the type list (any other text up to 16 characters is a custom type).</summary>
    public static readonly (string Value, string Text)[] ItemTypes =
    [
        ("CT", N("Container (CT)")), ("VM", N("Virtual machine (VM)")), ("DOCKER", N("Docker container")), ("APP", N("App")),
        ("POD", N("Pod")), ("POOL", N("Storage pool")), ("SHARE", N("Share")), ("ZB", N("Zigbee device")),
    ];

    /// <summary>Short name of a node for headings and tooltips: "NAS", "Single-board PC", "VM", "Storage pool", "Zone"…</summary>
    public static string Of(Node n) => TemplateSet.BuiltIn.KindName(n);

    /// <summary>Built-in glyph for a node without an icon of its own (outline rows, dialogs).</summary>
    public static string Glyph(Node n) => n switch
    {
        InternetNode => "glyph-cloud",
        DeviceNode d => d.Role switch
        {
            "isp" => "glyph-router",
            "firewall" => "glyph-shield",
            "switch" => "glyph-switch",
            "ap" => "glyph-antenna",
            "server" => "glyph-server",
            "nas" => "glyph-hdd",
            "workstation" => "glyph-desktop",
            "cloud" => "glyph-cloud",
            "cluster" => "glyph-cluster",
            "ups" => "glyph-ups",
            "pdu" => "glyph-pdu",
            _ => "glyph-nic",
        },
        ZoneNode => "glyph-zone",
        GroupNode => "glyph-folder",
        ItemNode i => Template.ItemGlyph(i.Type),   // the same glyph the canvas draws for an item without an icon
        NoteNode => "glyph-note",
        AreaNode => "glyph-area",
        VlanTableNode => "glyph-table",
        LegendNode => "glyph-legend",
        _ => "glyph-title",
    };
}
