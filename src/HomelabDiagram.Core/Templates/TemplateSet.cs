using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Templates;

/// <summary>
/// The templates the editor offers, in palette order (grouped by <see cref="Template.Group"/>), and what follows from them:
/// which template a node matches, what the editor calls it, what goes into a container. Immutable. Code without the editor
/// (imports, tests, later the MCP tools) uses <see cref="BuiltIn"/>.
/// </summary>
public sealed class TemplateSet
{
    /// <summary>Embedded resource holding the built-in templates (<c>Templates/builtin.templates.json</c>).</summary>
    private const string BuiltInResource = "HomelabDiagram.Core.Templates.builtin.templates.json";

    private static readonly Lazy<TemplateSet> _builtIn = new(LoadBuiltIn);

    /// <summary>The templates that come with the editor.</summary>
    public static TemplateSet BuiltIn => _builtIn.Value;

    /// <summary>Every template, in palette order.</summary>
    public ImmutableList<Template> All { get; }

    private readonly Dictionary<string, Template> _byId;

    /// <param name="templates">In palette order; ids must be unique.</param>
    public TemplateSet(IEnumerable<Template> templates)
    {
        All = [.. templates];
        _byId = All.ToDictionary(t => t.Id, StringComparer.Ordinal);
    }

    private static TemplateSet LoadBuiltIn()
    {
        using var s = typeof(TemplateSet).Assembly.GetManifestResourceStream(BuiltInResource)
                      ?? throw new InvalidOperationException($"missing embedded resource {BuiltInResource}");
        using var reader = new StreamReader(s);
        var read = TemplateFile.Read(reader.ReadToEnd(), kinds: null);
        if (!read.Ok) throw new InvalidOperationException("builtin.templates.json: " + string.Join("; ", read.Problems));
        return new TemplateSet(read.File!.Templates);
    }

    /// <summary>Marks an English text for translation (the strings test collects these).</summary>
    private static string N(string english) => english;

    public Template? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The place of an area picked as a plain area ("Area" in Type): neither room, rack, site nor provider.</summary>
    public const string OtherPlace = "other";

    /// <summary>Templates a node can change to with <see cref="Commands.ApplyTemplate"/>: those of its own kind, for devices,
    /// items and areas (places).</summary>
    public IReadOnlyList<Template> For(Node n) =>
        n is DeviceNode or ItemNode or AreaNode ? [.. All.Where(t => t.Kind == n.Kind)] : [];

    /// <summary>
    /// The template a node is now. A device: the one it stores; else (a file from before templates were stored) the one with
    /// its role and tab text, else the one for its role. An item: the one with its type. An area: the one for its place; else
    /// the one its name starts with ("Rack 2"), else a rack for a solid border, else a plain area. Null when none fits.
    /// </summary>
    public Template? Current(Node n)
    {
        var options = For(n);
        return n switch
        {
            DeviceNode d => (d.Template is { } id && Find(id) is { Kind: "device" } own ? own : null)
                            ?? options.FirstOrDefault(t => t.Matches(d))
                            ?? ForRole(d.Role),
            ItemNode i => options.FirstOrDefault(t => t.Node is ItemNode f && f.Type.Equals(i.Type, StringComparison.OrdinalIgnoreCase)),
            AreaNode a => a.Place is { } place
                ? options.FirstOrDefault(t => t.Node is AreaNode { Place: { } p } && p == place) ?? Find("area")
                : options.FirstOrDefault(t => t.Node is AreaNode f && NamedAfter(a.Name, f.Name)) ?? Find(a.Dashed ? "area" : "rack"),
            _ => null,
        };
    }

    /// <summary>The device template for a role: the one with the role's name ("nas", "ups"), "Other device" for other; null for a role of the user's own.</summary>
    private Template? ForRole(string role) =>
        Find(role) is { Node: DeviceNode { Role: var r } } t && r == role ? t : role == "other" ? Find("device") : null;

    /// <summary>A name that starts with a place's name as a word ("Rack 2", "room: basement"; not "Roomba").</summary>
    private static bool NamedAfter(string name, string place)
    {
        name = name.Trim();
        return name.StartsWith(place, StringComparison.OrdinalIgnoreCase) && (name.Length == place.Length || !char.IsLetter(name[place.Length]));
    }

    /// <summary>
    /// The panel sections a device hides until "Show all options" (<see cref="DeviceNode.Hide"/>; without one of its own, its
    /// template's). The panel still shows a hidden section that holds something.
    /// </summary>
    public IReadOnlyList<string> Hidden(DeviceNode d) => d.Hide ?? (Current(d)?.Node as DeviceNode)?.Hide ?? [];

    /// <summary>
    /// The item with another type, from the item's type list: a known type also brings its icon when the item has none of
    /// its own, or the old type's (Docker → VM drops the Docker logo; an icon the user picked stays).
    /// </summary>
    public ItemNode WithType(ItemNode i, string type)
    {
        ImmutableList<string> IconsOf(string t) =>
            (All.FirstOrDefault(x => x.Node is ItemNode f && f.Type.Equals(t.Trim(), StringComparison.OrdinalIgnoreCase))?.Node as ItemNode)?.Icons ?? [];
        var icons = i.Icons.IsEmpty || i.Icons.SequenceEqual(IconsOf(i.Type)) ? IconsOf(type) : i.Icons;
        return i with { Type = type, Icons = icons.SequenceEqual(i.Icons) ? i.Icons : icons };
    }

    /// <summary>
    /// An area's name as the inventory's Location shows it: with what kind of place it is, unless the name says so already
    /// ("Garage (Rack)", but "Rack 1"). Only for a place picked as a type: an area without one shows its name as before.
    /// </summary>
    /// <param name="localize">Translates the place's name (the editor's language); null: English.</param>
    public string PlaceName(AreaNode a, Func<string, string>? localize = null)
    {
        var name = string.IsNullOrWhiteSpace(a.Name) ? a.Id : a.Name.Trim();
        if (a.Place is null || Current(a) is not { Id: not "area" } t) return name;
        var kind = localize?.Invoke(t.Name) ?? t.Name;
        return NamedAfter(name, kind) || NamedAfter(name, t.Name) ? name : $"{name} ({kind})";
    }

    /// <summary>
    /// What "Add container or app" puts into a device, zone or group: a container (CT) on a server (a hypervisor), a Docker
    /// container anywhere else (a NAS, a Pi, a router) and in an item (a VM).
    /// </summary>
    public Template ContainerFor(Project p, string containerId)
    {
        var n = p.Find(containerId);
        if (n is ItemNode) return Find("docker")!;
        while (n is not null and not DeviceNode) n = n.Parent is { } up ? p.Find(up) : null;
        // a cluster runs pods (k3s), unless it is a Proxmox cluster (containers) or Docker Swarm
        if (n is DeviceNode { IsCluster: true } c)
        {
            var what = $"{c.Name} {c.Type} {c.Os}";
            bool Says(string w) => what.Contains(w, StringComparison.OrdinalIgnoreCase);
            return Find(Says("proxmox") || Says("pve") ? "ct" : Says("swarm") || Says("docker") ? "docker" : "pod")!;
        }
        return Find(n is DeviceNode { Role: "server" } && !Find("sbc")!.Matches((DeviceNode)n) ? "ct" : "docker")!;
    }

    /// <summary>
    /// What the editor calls a node, for headings, tooltips and the inventory's Type column: "NAS", "Single-board PC", "VM",
    /// "Docker container", "Rack", "Zone"… (English; translated where it is shown). A device made from a template or changed
    /// to one (in an older file: with its role and tab text) is called what the template is called; an item of its own type
    /// shows that type; an area is called the place it is (<see cref="Current"/>).
    /// </summary>
    public string KindName(Node n) => n switch
    {
        // a device made from a template, or changed to one, is called what the template is called
        DeviceNode d when Current(d) is { Id: not "device" } t && t.Matches(d) => t.Name,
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
        CardNode => N("Card"),
        // the place it was picked as; else what its name or its solid border (a rack) says
        AreaNode a => Current(a)?.Name ?? N("Area"),
        _ => n.Kind,
    };
}
