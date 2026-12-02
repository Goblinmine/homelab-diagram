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

    /// <summary>Templates a node can change to with <see cref="Commands.ApplyTemplate"/>: those of its own kind, for devices and items.</summary>
    public IReadOnlyList<Template> For(Node n) =>
        n is DeviceNode or ItemNode ? [.. All.Where(t => t.Kind == n.Kind)] : [];

    /// <summary>The template a node matches now: same role and type (device) or type (item); else same role. Null when none fits.</summary>
    public Template? Current(Node n)
    {
        var options = For(n);
        return n switch
        {
            DeviceNode d => options.FirstOrDefault(t => t.Matches(d))
                            ?? options.FirstOrDefault(t => t.Node is DeviceNode f && f.Role == d.Role),
            ItemNode i => options.FirstOrDefault(t => t.Node is ItemNode f && f.Type.Equals(i.Type, StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
    }

    /// <summary>
    /// What "Add container or app" puts into a device, zone or group: a container (CT) on a server (a hypervisor), a Docker
    /// container anywhere else (a NAS, a Pi, a router).
    /// </summary>
    public Template ContainerFor(Project p, string containerId)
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
        return Find(n is DeviceNode { Role: "server" } && !Find("sbc")!.Matches((DeviceNode)n) ? "ct" : "docker")!;
    }

    /// <summary>
    /// What the editor calls a node, for headings, tooltips and the inventory's Type column: "NAS", "Single-board PC", "VM",
    /// "Docker container", "Zone"… (English; translated where it is shown). A device made from a template (same role and tab
    /// text) is called what the template is called; an item of its own type shows that type.
    /// </summary>
    public string KindName(Node n) => n switch
    {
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
        AreaNode a => AreaKind(a),
        _ => n.Kind,
    };

    /// <summary>
    /// What an area is called: the place it was made as, where that can be told. Its name starts with the place's name
    /// ("Rack 2", "Site parents"), or it has the rack's solid border; else "Area".
    /// </summary>
    private string AreaKind(AreaNode a)
    {
        var name = a.Name.Trim();
        foreach (var t in All)
            if (t.Node is AreaNode { Name: var place } && name.StartsWith(place, StringComparison.OrdinalIgnoreCase)
                && (name.Length == place.Length || !char.IsLetter(name[place.Length])))
                return t.Name;
        return a.Dashed ? N("Area") : N("Rack");
    }
}
