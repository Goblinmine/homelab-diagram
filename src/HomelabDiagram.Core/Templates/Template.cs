using System.Collections.Immutable;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Templates;

/// <summary>
/// What a thing is: an id, a name, a palette group and the node it makes. The palette adds templates, <b>Change type</b>
/// applies one to an existing node (<see cref="Commands.ApplyTemplate"/>), and the planned MCP tools use the same ones.
/// Templates are data: the built-in ones come from <c>builtin.templates.json</c> (<see cref="TemplateSet.BuiltIn"/>), in the
/// format of a template file (<see cref="TemplateFile"/>). Built-in names, groups and descriptions are English texts,
/// translated where they are shown.
/// </summary>
public sealed record Template
{
    /// <summary>Unique key ("switch", "sbc", "docker"…): letters, digits, - _ . The device list's kind column and the
    /// applyTemplate command name templates by it.</summary>
    public required string Id { get; init; }

    /// <summary>What the editor calls what the template makes ("Single-board PC"): the palette entry, Change type, the inventory's Type column.</summary>
    public required string Name { get; init; }

    /// <summary>Palette heading the template is listed under ("Network", "Compute", "Inside a device").</summary>
    public string Group { get; init; } = "";

    /// <summary>One line on what it is, shown under the name in Change type and as the palette entry's tooltip.</summary>
    public string Description { get; init; } = "";

    /// <summary>Icon of the palette entry: a built-in glyph ("glyph-switch") or a dashboard-icons name.</summary>
    public string Icon { get; init; } = "";

    /// <summary>Listed in the palette (the default). False: only offered by Change type and the device list.</summary>
    public bool InPalette { get; init; } = true;

    /// <summary>Other tab texts that mean the same device template (older names): a device with one of them matches it too.</summary>
    public ImmutableList<string> AlsoTypes { get; init; } = [];

    /// <summary>The node the template makes: a project-file node without id, parent and position (x, y).</summary>
    public required Node Node { get; init; }

    /// <summary>Node kind the template creates ("device", "item", "zone"…).</summary>
    [JsonIgnore]
    public string Kind => Node.Kind;

    /// <summary>A new node made by the template, with an empty id: a device remembers the template it was made from
    /// (<see cref="DeviceNode.Template"/>). Nodes are immutable, so the rest is the template's own.</summary>
    public Node Create() => Node is DeviceNode d ? d with { Template = Id } : Node;

    /// <summary>
    /// True when a device was made from this template or changed to it: its stored template is this one, or, without one
    /// (a file from before templates were stored), it has the role and the tab text this template gives.
    /// </summary>
    public bool Matches(DeviceNode d) => d.Template is { } id ? id == Id : Node is DeviceNode f && f.Role == d.Role && HasTabText(d);

    /// <summary>The device's tab text is the one this template gives, or one of its older names (<see cref="AlsoTypes"/>).</summary>
    public bool HasTabText(DeviceNode d) => Node is DeviceNode f
        && (f.Type.Equals(d.Type.Trim(), StringComparison.OrdinalIgnoreCase) || AlsoTypes.Contains(d.Type.Trim(), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The node turned into what this template makes. A device gets the template's role, type and port row, its hidden
    /// sections, and remembers the template; an item its type; an area (a place) its place and border, never its size or
    /// name. Icons change too, unless the node shows icons the user picked (anything that isn't a built-in glyph). Name,
    /// addresses, ports, networks, hardware, children and notes stay. Null when the template makes another kind of node.
    /// </summary>
    public Node? Apply(Node n) => (n, Node) switch
    {
        (DeviceNode d, DeviceNode f) => d with
        {
            Role = f.Role,
            Type = f.Type,
            Icons = IconsAfter(d.Icons, f.Icons),
            ShowPortRow = f.ShowPortRow,
            PortRows = f.PortRows ?? d.PortRows,
            PortOrder = f.PortOrder ?? d.PortOrder,
            Template = Id,
            Hide = f.Hide,
        },
        (ItemNode i, ItemNode f) => i with { Type = f.Type, Icons = IconsAfter(i.Icons, f.Icons) },
        // a plain area picked on purpose is "other": its name no longer says what it is ("Rack 2" stays an area)
        (AreaNode a, AreaNode f) => a with { Place = f.Place ?? TemplateSet.OtherPlace, Dashed = f.Dashed },
        _ => null,
    };

    private static ImmutableList<string> IconsAfter(ImmutableList<string> own, ImmutableList<string> template) =>
        template.Count > 0 && own.All(i => i.StartsWith("glyph-", StringComparison.Ordinal)) ? template : own;

    // ---- defaults for new things that don't depend on which templates there are

    /// <summary>
    /// The kind a new link from <paramref name="from"/> to <paramref name="to"/> starts as (the link handle's menu offers it
    /// first). From or to a zone, an item or a cluster: a flow, data between apps. Between two boxes, the first that fits: powerline
    /// between two powerline adapters; power when one is a UPS or PDU; a tunnel when one is a cloud host; Wi-Fi when one is an access point, or a router (ISP box, firewall)
    /// and the other device has no free port; else a network cable (it takes free ports, or new ones).
    /// </summary>
    public static LinkKind DefaultLink(Project p, Node from, Node? to = null)
    {
        if (from is ItemNode or ZoneNode || to is ItemNode or ZoneNode) return LinkKind.Flow;
        Node[] ends = to is null ? [from] : [from, to];
        bool Any(Func<Node, bool> test) => ends.Any(test);
        // a cluster has no cable of its own (its nodes do): what goes to it is data, as to the workloads in it
        if (Any(n => n is DeviceNode { IsCluster: true })) return LinkKind.Flow;
        if (ends.Length == 2 && TemplateSet.BuiltIn.Find("plc") is { } plc && ends.All(n => n is DeviceNode d && plc.Matches(d)))
            return LinkKind.Powerline;
        if (Any(n => n is DeviceNode { Role: "ups" or "pdu" }) && ends.All(n => n is DeviceNode)) return LinkKind.Power;
        if (Any(n => n is DeviceNode { Role: "cloud" })) return LinkKind.Tunnel;
        if (Any(n => n is DeviceNode { Role: "ap" })) return LinkKind.Wireless;
        static bool Router(Node? n) => n is DeviceNode { Role: "isp" or "firewall" };
        bool NoFreePort(Node? n) => n is DeviceNode d && Connections.FirstFreePort(p, d.Id) is null;
        if ((Router(from) && NoFreePort(to)) || (Router(to) && NoFreePort(from))) return LinkKind.Wireless;
        return ends.All(n => Command.CanEnd(LinkKind.Cable, n)) ? LinkKind.Cable : LinkKind.Flow;
    }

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

    private static readonly string[] NetworkColors = ["#58a6ff", "#f0883e", "#bc8cff", "#3fb950", "#e3b341", "#39c5cf", "#f85149", "#f778ba", "#a5d6ff", "#7ee787"];

    /// <summary>The next network to add: "LAN" first, then "Network 2", "Network 3"… (<paramref name="numbered"/> words it) with the next colour.</summary>
    public static Vlan NewNetwork(Project p, Func<int, string> numbered)
    {
        var vlans = p.Vlans;
        var name = vlans.Any(v => v.Name.Equals("LAN", StringComparison.OrdinalIgnoreCase))
            ? Enumerable.Range(2, 999).Select(numbered).First(n => vlans.All(v => v.Name != n))
            : "LAN";
        return new Vlan { Id = Ids.Unique(name, p.HasId), Name = name, Color = NetworkColors[vlans.Count % NetworkColors.Length] };
    }
}
