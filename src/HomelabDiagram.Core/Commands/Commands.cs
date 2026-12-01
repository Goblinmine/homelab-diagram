using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// The only way to change a project. UI gestures, file import and (later) MCP tools all produce commands.
/// A command is a pure function Project → Project; it validates and returns an error instead of throwing.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(AddNode), "addNode")]
[JsonDerivedType(typeof(RemoveNode), "removeNode")]
[JsonDerivedType(typeof(MoveNode), "moveNode")]
[JsonDerivedType(typeof(SetNodeProps), "setNodeProps")]
[JsonDerivedType(typeof(ReparentNode), "reparentNode")]
[JsonDerivedType(typeof(ReorderNode), "reorderNode")]
[JsonDerivedType(typeof(ApplyTemplate), "applyTemplate")]
[JsonDerivedType(typeof(AddPort), "addPort")]
[JsonDerivedType(typeof(SetPort), "setPort")]
[JsonDerivedType(typeof(RemovePort), "removePort")]
[JsonDerivedType(typeof(Connect), "connect")]
[JsonDerivedType(typeof(Disconnect), "disconnect")]
[JsonDerivedType(typeof(SetCable), "setCable")]
[JsonDerivedType(typeof(SetCableWaypoints), "setCableWaypoints")]
[JsonDerivedType(typeof(AddVlan), "addVlan")]
[JsonDerivedType(typeof(SetVlan), "setVlan")]
[JsonDerivedType(typeof(RemoveVlan), "removeVlan")]
[JsonDerivedType(typeof(SetMeta), "setMeta")]
[JsonDerivedType(typeof(SetRedaction), "setRedaction")]
[JsonDerivedType(typeof(AddIcon), "addIcon")]
[JsonDerivedType(typeof(SetThemeColors), "setThemeColors")]
[JsonDerivedType(typeof(Batch), "batch")]
public abstract record Command
{
    /// <summary>Short text for the undo menu: a fixed English text, translated by the UI (no values in it).</summary>
    [JsonIgnore] public string Label => Describe();
    protected abstract string Describe();

    public CommandResult Apply(Project p)
    {
        try { return Run(p); }
        catch (CommandException e) { return CommandResult.Fail(e.Message); }
        catch (JsonException e) { return CommandResult.Fail($"invalid properties: {e.Message}"); }
        catch (InvalidOperationException e) { return CommandResult.Fail($"invalid properties: {e.Message}"); }
    }

    protected abstract CommandResult Run(Project p);

    // ---- helpers shared by the commands
    protected static CommandException Err(string msg) => new(msg);

    protected static Node Need(Project p, string id) => p.Find(id) ?? throw Err($"no node '{id}'");

    protected static Project Replace(Project p, Node old, Node updated) =>
        p with { Nodes = p.Nodes.Replace(old, updated) };

    protected static Vlan NeedVlan(Project p, string id) => p.FindVlan(id) ?? throw Err($"no VLAN '{id}'");

    internal static ImmutableList<Port>? PortsOf(Node n) => n switch
    {
        DeviceNode d => d.Ports,
        InternetNode i => i.Ports,
        _ => null,
    };

    internal static Port? PortOf(Project p, PortRef r) =>
        p.Find(r.Node) is { } n ? PortsOf(n)?.Find(x => x.Id == r.Port) : null;

    internal static Node WithPorts(Node n, ImmutableList<Port> ports) => n switch
    {
        DeviceNode d => d with { Ports = ports },
        InternetNode i => i with { Ports = ports },
        _ => throw Err($"'{n.Id}' ({n.Kind}) has no ports"),
    };

    /// <summary>Which child kinds a parent kind accepts (null = top level).</summary>
    public static bool Accepts(string? parentKind, string childKind) => (parentKind, childKind) switch
    {
        (null, "internet" or "device" or "title" or "vlanTable" or "legend" or "note" or "area") => true,
        ("device", "zone" or "item") => true,
        ("zone", "group" or "item") => true,
        ("group", "item") => true,
        _ => false,
    };

    protected static void CheckVlanRefs(Project p, IEnumerable<string?> ids)
    {
        foreach (var id in ids)
            if (id is not null && p.FindVlan(id) is null)
                throw Err($"no VLAN '{id}'");
    }

    /// <summary>Most fields a node may carry (they are for a few facts, not a database).</summary>
    public const int MaxFields = 30;

    /// <summary>Longest item type ("CT", "DOCKER", "POOL"…): it is a short tag before the ref.</summary>
    public const int MaxTypeLength = 16;

    /// <summary>Longest item ref (a VMID, a pod or container name).</summary>
    public const int MaxRefLength = 64;

    /// <summary>An absolute http:// or https:// address.</summary>
    public static bool IsWebUrl(string? s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    /// <summary>Notes, link, tags and fields: the same rules for every kind of node.</summary>
    private static void CheckInfo(Node n)
    {
        if (n.Url is not null && !IsWebUrl(n.Url)) throw Err("url must start with http:// or https://");
        if (n.Tags?.Any(string.IsNullOrWhiteSpace) == true) throw Err("a tag can't be empty");
        if (n.Fields is { } fields)
        {
            if (fields.Count > MaxFields) throw Err($"at most {MaxFields} fields per node");
            if (fields.Any(f => string.IsNullOrWhiteSpace(f.Name))) throw Err("every field needs a name");
        }
    }

    protected static void CheckNode(Project p, Node n)
    {
        CheckInfo(n);
        switch (n)
        {
            case DeviceNode d:
                CheckVlanRefs(p, [d.Vlan]);
                CheckPorts(p, d.Ports);
                CheckVlanRefs(p, d.Ssids.SelectMany(s => s.Vlans.Prepend(s.Vlan)));
                break;
            case InternetNode i: CheckPorts(p, i.Ports); break;
            case ZoneNode z:
                CheckVlanRefs(p, [z.Vlan]);
                if (z.Columns is < 1 or > 12) throw Err("zone columns must be 1–12");
                break;
            case GroupNode g when g.Column < 0: throw Err("group column must be ≥ 0");
            case AreaNode a:
                CheckVlanRefs(p, [a.Vlan]);
                if (a.H is < 40 or > 20000) throw Err("area height must be 40–20000");
                break;
            case ItemNode i:
                CheckVlanRefs(p, [i.Vlan]);
                if (i.Type.Length > MaxTypeLength) throw Err($"type must be at most {MaxTypeLength} characters (CT, VM, DOCKER, POOL…)");
                if (i.Ref?.Length > MaxRefLength) throw Err($"ref must be at most {MaxRefLength} characters");
                if (i.Exposure is not (null or "public" or "local")) throw Err("exposure must be public, local or null");
                if (i.Column < 0) throw Err("item column must be ≥ 0");
                break;
        }
    }

    protected static void CheckPorts(Project p, IReadOnlyList<Port> ports)
    {
        var seen = new HashSet<string>();
        foreach (var port in ports)
        {
            if (!Ids.IsValid(port.Id)) throw Err($"invalid port id '{port.Id}'");
            if (!seen.Add(port.Id)) throw Err($"duplicate port id '{port.Id}'");
            CheckVlanRefs(p, port.Tagged.Prepend(port.Untagged));
        }
    }

    protected static Node Patched(Node n, JsonObject props)
    {
        foreach (var k in props.Select(kv => kv.Key))
            if (k is "id" or "kind" or "parent")
                throw Err($"'{k}' can't be set here (use reparentNode to move a node into another container)");
        return ProjectJson.NodeFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(n), props));
    }

    /// <summary>Insert <paramref name="n"/> into the flat list so it becomes child number <paramref name="index"/> of its parent.</summary>
    protected static ImmutableList<Node> InsertAt(ImmutableList<Node> nodes, Node n, int? index)
    {
        var siblings = nodes.Where(x => x.Parent == n.Parent).ToList();
        if (index is null || index >= siblings.Count)
        {
            if (siblings.Count == 0) return nodes.Add(n);
            // after the last sibling's subtree end is irrelevant for order; place right after the last sibling
            return nodes.Insert(nodes.IndexOf(siblings[^1]) + 1, n);
        }
        var at = Math.Max(0, index.Value);
        return nodes.Insert(nodes.IndexOf(siblings[at]), n);
    }
}

public sealed record AddNode : Command
{
    /// <summary>The new node. Empty <c>id</c> = generated from its name.</summary>
    public required Node Node { get; init; }
    /// <summary>Position among the parent's children; null = last.</summary>
    public int? Index { get; init; }
    protected override string Describe() => "Add";

    protected override CommandResult Run(Project p)
    {
        var n = Node;
        if (string.IsNullOrEmpty(n.Id)) n = n with { Id = Ids.NewNodeId(p, n.DisplayName == "" ? n.Kind : n.DisplayName) };
        if (!Ids.IsValid(n.Id)) throw Err($"invalid id '{n.Id}' (letters, digits, - _ .)");
        if (p.HasId(n.Id)) throw Err($"id '{n.Id}' is already used");
        var parent = n.Parent is null ? null : Need(p, n.Parent);
        if (!Accepts(parent?.Kind, n.Kind))
            throw Err(parent is null ? $"a {n.Kind} can't be top-level" : $"a {parent.Kind} can't hold a {n.Kind}");
        if (parent is not null) n = n with { X = null, Y = null, W = null };
        CheckNode(p, n);
        return CommandResult.Success(p with { Nodes = InsertAt(p.Nodes, n, Index) }, n.Id);
    }
}

public sealed record RemoveNode : Command
{
    public required string Id { get; init; }
    protected override string Describe() => "Delete";

    protected override CommandResult Run(Project p)
    {
        Need(p, Id);
        var gone = p.Descendants(Id).Select(d => d.Id).Append(Id).ToHashSet();
        return CommandResult.Success(p with
        {
            Nodes = p.Nodes.RemoveAll(n => gone.Contains(n.Id)),
            Cables = p.Cables.RemoveAll(c => gone.Contains(c.A.Node) || gone.Contains(c.B.Node)),
        });
    }
}

public sealed record MoveNode : Command
{
    public required string Id { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    protected override string Describe() => "Move";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Id);
        if (n.Parent is not null) throw Err($"'{Id}' is inside '{n.Parent}'; only top-level nodes have positions");
        if (!double.IsFinite(X) || !double.IsFinite(Y)) throw Err("position must be finite");
        return CommandResult.Success(Replace(p, n, n with { X = X, Y = Y }));
    }
}

public sealed record SetNodeProps : Command
{
    public required string Id { get; init; }
    /// <summary>Properties to change (JSON names). null removes an optional property.</summary>
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit properties";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Id);
        var updated = Patched(n, Props);
        if (n.Parent is not null && (updated.X is not null || updated.Y is not null))
            updated = updated with { X = null, Y = null };
        CheckNode(p, updated);
        // ports removed by the patch take their cables with them
        var p2 = Replace(p, n, updated);
        if (PortsOf(n) is { } before && PortsOf(updated) is { } after)
        {
            var removed = before.Select(x => x.Id).Except(after.Select(x => x.Id)).ToHashSet();
            p2 = p2 with
            {
                Cables = p2.Cables.RemoveAll(c =>
                (c.A.Node == Id && removed.Contains(c.A.Port)) || (c.B.Node == Id && removed.Contains(c.B.Port)))
            };
        }
        return CommandResult.Success(p2);
    }
}

public sealed record ReparentNode : Command
{
    public required string Id { get; init; }
    /// <summary>New container, or null for top level (needs X/Y).</summary>
    public string? Parent { get; init; }
    public int? Index { get; init; }
    public double? X { get; init; }
    public double? Y { get; init; }
    protected override string Describe() => "Move into";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Id);
        var parent = Parent is null ? null : Need(p, Parent);
        if (Parent is not null && (Parent == Id || p.Descendants(Id).Any(d => d.Id == Parent)))
            throw Err("can't move a node into itself");
        if (!Accepts(parent?.Kind, n.Kind))
            throw Err(parent is null ? $"a {n.Kind} can't be top-level" : $"a {parent.Kind} can't hold a {n.Kind}");
        var moved = parent is null ? n with { Parent = null, X = X ?? n.X ?? 0, Y = Y ?? n.Y ?? 0 }
                                   : n with { Parent = Parent, X = null, Y = null, W = null };
        return CommandResult.Success(p with { Nodes = InsertAt(p.Nodes.Remove(n), moved, Index) });
    }
}

public sealed record ReorderNode : Command
{
    public required string Id { get; init; }
    public required int Index { get; init; }
    protected override string Describe() => "Reorder";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Id);
        return CommandResult.Success(p with { Nodes = InsertAt(p.Nodes.Remove(n), n, Index) });
    }
}

/// <summary>
/// Change what a device or item is, with a template from <see cref="Templates.Template.All"/>: a device takes the template's
/// role, type, port row and (unless the user picked their own) icons; an item its type and icons. Name, addresses, ports and
/// their cables, children and notes stay. Refuses a template of another node kind.
/// </summary>
public sealed record ApplyTemplate : Command
{
    public required string Id { get; init; }
    /// <summary>Template key ("sbc", "nas", "docker", "pool"…).</summary>
    public required string Template { get; init; }
    protected override string Describe() => "Change type";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Id);
        var t = Templates.Template.Find(Template) ?? throw Err($"no template '{Template}'");
        if (n is not (DeviceNode or ItemNode)) throw Err($"a {n.Kind} has no type to change");
        var updated = Templates.Template.Apply(n, t) ?? throw Err($"the template '{Template}' makes another kind of node ({t.Kind}) than '{Id}' ({n.Kind})");
        CheckNode(p, updated);
        return CommandResult.Success(Replace(p, n, updated));
    }
}

public sealed record AddPort : Command
{
    public required string Node { get; init; }
    /// <summary>Empty id = generated from the label.</summary>
    public required Port Port { get; init; }
    public int? Index { get; init; }
    protected override string Describe() => "Add port";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Node);
        var ports = PortsOf(n) ?? throw Err($"'{Node}' ({n.Kind}) has no ports");
        var port = string.IsNullOrEmpty(Port.Id) ? Port with { Id = Ids.NewPortId(ports, Port.Label ?? "port") } : Port;
        if (ports.Any(x => x.Id == port.Id)) throw Err($"'{Node}' already has a port '{port.Id}'");
        var list = Index is { } i && i >= 0 && i < ports.Count ? ports.Insert(i, port) : ports.Add(port);
        CheckPorts(p, list);
        return CommandResult.Success(Replace(p, n, WithPorts(n, list)), port.Id);
    }
}

public sealed record SetPort : Command
{
    public required string Node { get; init; }
    public required string Port { get; init; }
    public required JsonObject Props { get; init; }
    /// <summary>When the networks change, give the port at the other end of its cable the same ones.</summary>
    public bool SyncPeer { get; init; }
    protected override string Describe() => "Edit port";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Node);
        var ports = PortsOf(n) ?? throw Err($"'{Node}' has no ports");
        var old = ports.Find(x => x.Id == Port) ?? throw Err($"'{Node}' has no port '{Port}'");
        if (Props.ContainsKey("id")) throw Err("a port's id can't be changed");
        var updated = ProjectJson.PortFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(old), Props));
        var list = ports.Replace(old, updated);
        CheckPorts(p, list);
        p = Replace(p, n, WithPorts(n, list));
        if (SyncPeer && (Props.ContainsKey("untagged") || Props.ContainsKey("tagged")))
            p = CopyNetworks(p, updated, p.CableAt(Node, Port)?.Other(Node, Port));
        return CommandResult.Success(p);
    }

    /// <summary>Gives the port <paramref name="to"/> the networks of <paramref name="from"/>.</summary>
    internal static Project CopyNetworks(Project p, Port from, PortRef? to)
    {
        if (to is null || p.Find(to.Node) is not { } peer || PortsOf(peer) is not { } peerPorts) return p;
        if (peerPorts.Find(x => x.Id == to.Port) is not { } pp) return p;
        if (pp.Untagged == from.Untagged && pp.Tagged.SequenceEqual(from.Tagged)) return p;
        return Replace(p, peer, WithPorts(peer, peerPorts.Replace(pp, pp with { Untagged = from.Untagged, Tagged = from.Tagged })));
    }
}

public sealed record RemovePort : Command
{
    public required string Node { get; init; }
    public required string Port { get; init; }
    protected override string Describe() => "Delete port";

    protected override CommandResult Run(Project p)
    {
        var n = Need(p, Node);
        var ports = PortsOf(n) ?? throw Err($"'{Node}' has no ports");
        var old = ports.Find(x => x.Id == Port) ?? throw Err($"'{Node}' has no port '{Port}'");
        var p2 = Replace(p, n, WithPorts(n, ports.Remove(old)));
        return CommandResult.Success(p2 with { Cables = p2.Cables.RemoveAll(c => c.A.Matches(Node, Port) || c.B.Matches(Node, Port)) });
    }
}

public sealed record Connect : Command
{
    /// <summary>Empty id = generated.</summary>
    public required Cable Cable { get; init; }
    /// <summary>When only one end has networks set, give the other end the same ones.</summary>
    public bool ShareNetworks { get; init; }
    protected override string Describe() => "Connect";

    protected override CommandResult Run(Project p)
    {
        var c = string.IsNullOrEmpty(Cable.Id) ? Cable with { Id = Ids.NewNodeId(p, $"{Cable.A.Node}-{Cable.B.Node}") } : Cable;
        if (!Ids.IsValid(c.Id)) throw Err($"invalid cable id '{c.Id}'");
        if (p.HasId(c.Id)) throw Err($"id '{c.Id}' is already used");
        if (c.A == c.B) throw Err("a cable needs two different ports");
        foreach (var end in new[] { c.A, c.B })
        {
            var n = Need(p, end.Node);
            var ports = PortsOf(n) ?? throw Err($"'{end.Node}' ({n.Kind}) has no ports");
            if (!ports.Any(x => x.Id == end.Port)) throw Err($"'{end.Node}' has no port '{end.Port}'");
            if (p.CableAt(end.Node, end.Port) is { } used) throw Err($"port {end} is already used by cable '{used.Id}'");
        }
        p = p with { Cables = p.Cables.Add(c) };
        if (ShareNetworks && PortOf(p, c.A) is { } pa && PortOf(p, c.B) is { } pb)
        {
            static bool Set(Port x) => x.Untagged is not null || x.Tagged.Count > 0;
            if (Set(pa) && !Set(pb)) p = SetPort.CopyNetworks(p, pa, c.B);
            else if (Set(pb) && !Set(pa)) p = SetPort.CopyNetworks(p, pb, c.A);
        }
        return CommandResult.Success(p, c.Id);
    }
}

public sealed record Disconnect : Command
{
    public required string Id { get; init; }
    protected override string Describe() => "Delete cable";

    protected override CommandResult Run(Project p)
    {
        var c = p.FindCable(Id) ?? throw Err($"no cable '{Id}'");
        return CommandResult.Success(p with { Cables = p.Cables.Remove(c) });
    }
}

public sealed record SetCable : Command
{
    public required string Id { get; init; }
    /// <summary>speed, style, label (ends can't be changed: disconnect and connect again).</summary>
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit cable";

    protected override CommandResult Run(Project p)
    {
        var c = p.FindCable(Id) ?? throw Err($"no cable '{Id}'");
        foreach (var k in Props.Select(kv => kv.Key))
            if (k is "id" or "a" or "b") throw Err($"'{k}' can't be changed; disconnect and connect again");
        var updated = ProjectJson.CableFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(c), Props));
        return CommandResult.Success(p with { Cables = p.Cables.Replace(c, updated) });
    }
}

public sealed record SetCableWaypoints : Command
{
    public required string Id { get; init; }
    public ImmutableList<Pt> Waypoints { get; init; } = [];
    /// <summary>Where each end touches its card. Leave all out (and no waypoints) to reset the route.</summary>
    public PortSide? SideA { get; init; }
    public double? AtA { get; init; }
    public PortSide? SideB { get; init; }
    public double? AtB { get; init; }
    protected override string Describe() => Waypoints.IsEmpty && SideA is null && SideB is null && AtA is null && AtB is null ? "Reset route" : "Route cable";

    protected override CommandResult Run(Project p)
    {
        var c = p.FindCable(Id) ?? throw Err($"no cable '{Id}'");
        var updated = c with
        {
            Waypoints = Waypoints,
            A = c.A with { Side = SideA, At = AtA },
            B = c.B with { Side = SideB, At = AtB },
        };
        return CommandResult.Success(p with { Cables = p.Cables.Replace(c, updated) });
    }
}

public sealed record AddVlan : Command
{
    public required Vlan Vlan { get; init; }
    public int? Index { get; init; }
    protected override string Describe() => "Add network";

    protected override CommandResult Run(Project p)
    {
        if (!Ids.IsValid(Vlan.Id)) throw Err($"invalid VLAN key '{Vlan.Id}'");
        if (p.FindVlan(Vlan.Id) is not null) throw Err($"VLAN '{Vlan.Id}' exists");
        if (p.HasId(Vlan.Id)) throw Err($"id '{Vlan.Id}' is already used by a node or cable");
        var list = Index is { } i && i >= 0 && i < p.Vlans.Count ? p.Vlans.Insert(i, Vlan) : p.Vlans.Add(Vlan);
        return CommandResult.Success(p with { Vlans = list }, Vlan.Id);
    }
}

public sealed record SetVlan : Command
{
    public required string Id { get; init; }
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit network";

    protected override CommandResult Run(Project p)
    {
        var v = NeedVlan(p, Id);
        if (Props.ContainsKey("id")) throw Err("a VLAN's key can't be changed");
        var updated = ProjectJson.VlanFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(v), Props));
        return CommandResult.Success(p with { Vlans = p.Vlans.Replace(v, updated) });
    }
}

/// <summary>Removes a VLAN and every reference to it (ports, devices, items, zones, SSIDs).</summary>
public sealed record RemoveVlan : Command
{
    public required string Id { get; init; }
    protected override string Describe() => "Delete network";

    protected override CommandResult Run(Project p)
    {
        var v = NeedVlan(p, Id);
        string? Drop(string? x) => x == Id ? null : x;
        Port Clean(Port port) => port with { Untagged = Drop(port.Untagged), Tagged = port.Tagged.Remove(Id) };
        Node Strip(Node n) => n switch
        {
            DeviceNode d => d with
            {
                Vlan = Drop(d.Vlan),
                Ports = [.. d.Ports.Select(Clean)],
                Ssids = [.. d.Ssids.Select(s => s with { Vlan = Drop(s.Vlan), Vlans = s.Vlans.Remove(Id) })],
            },
            InternetNode i => i with { Ports = [.. i.Ports.Select(Clean)] },
            ZoneNode z => z with { Vlan = Drop(z.Vlan) },
            ItemNode i => i with { Vlan = Drop(i.Vlan) },
            _ => n,
        };
        return CommandResult.Success(p with { Vlans = p.Vlans.Remove(v), Nodes = [.. p.Nodes.Select(Strip)] });
    }
}

public sealed record SetMeta : Command
{
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit project";

    protected override CommandResult Run(Project p) =>
        CommandResult.Success(p with { Meta = ProjectJson.MetaFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(p.Meta), Props)).Migrated() });
}

public sealed record SetRedaction : Command
{
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit redaction";

    protected override CommandResult Run(Project p) =>
        CommandResult.Success(p with { Redaction = ProjectJson.RedactionFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(p.Redaction), Props)) });
}

public sealed record AddIcon : Command
{
    public required string Name { get; init; }
    public required string Svg { get; init; }
    protected override string Describe() => "Add icon";

    protected override CommandResult Run(Project p)
    {
        if (!Ids.IsValid(Name)) throw Err($"invalid icon name '{Name}'");
        if (!Svg.Contains("<svg", StringComparison.OrdinalIgnoreCase)) throw Err("icon is not an SVG");
        if (Svg.Length > 512 * 1024) throw Err("icon is larger than 512 KB");
        return CommandResult.Success(p with { Icons = p.Icons.SetItem(Name, Svg) });
    }
}

/// <summary>Replace theme colours ("#rrggbb"); a null value resets that colour to the theme's own.</summary>
public sealed record SetThemeColors : Command
{
    public required JsonObject Colors { get; init; }
    /// <summary>Remove every override first.</summary>
    public bool ResetAll { get; init; }
    protected override string Describe() => ResetAll ? "Reset colours" : "Change colours";

    protected override CommandResult Run(Project p)
    {
        var colors = ResetAll ? ImmutableDictionary<string, string>.Empty : p.ThemeColors;
        foreach (var (k, v) in Colors)
        {
            if (!Themes.Theme.ColorKeys.Contains(k)) throw Err($"unknown theme colour '{k}'");
            if (v is null) { colors = colors.Remove(k); continue; }
            var s = v.GetValue<string>();
            if (!Themes.Theme.IsColor(s)) throw Err($"'{s}' is not a colour (use #rrggbb)");
            colors = colors.SetItem(k, s.ToLowerInvariant());
        }
        return CommandResult.Success(p with { ThemeColors = colors });
    }
}

/// <summary>Several commands as one step: all apply or none.</summary>
public sealed record Batch : Command
{
    public ImmutableList<Command> Commands { get; init; } = [];
    public string? Name { get; init; }
    protected override string Describe() => Name ?? (Commands.Count == 1 ? Commands[0].Label : "Several changes");

    protected override CommandResult Run(Project p)
    {
        var created = new List<string>();
        for (var i = 0; i < Commands.Count; i++)
        {
            var r = Commands[i].Apply(p);
            if (!r.Ok) return CommandResult.Fail(Commands.Count == 1 ? r.Error! : $"step {i + 1} ({Commands[i].Label}): {r.Error}");
            p = r.Project!;
            created.AddRange(r.Created);
        }
        return CommandResult.Success(p, [.. created]);
    }
}
