using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Mcp;

/// <summary>
/// The changing tools (add_device … undo_last). Each builds the commands the editor's own gestures build (the device list's
/// planner, <see cref="Connections"/>, templates, <see cref="TreeMove"/>, <see cref="AutoPlace"/>), applies them one by one
/// to a copy of the project, so a later step sees what an earlier one made and the first refused step fails the whole call
/// with nothing changed, and returns them as one <see cref="Batch"/> named "Assistant: …": one undo step, whose name is an
/// English key the editor translates, with the names as <see cref="Batch.NameArgs"/>. Answers and errors are English, for
/// the model, and name cards with their ids.
/// </summary>
internal static partial class ChangeTools
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>
    {
        "add_device", "add_devices", "add_node", "update_node", "connect", "set_network", "move_node", "arrange", "place_cards", "route_link", "remove", "apply_commands",
        "undo_last",
    };

    /// <summary>Runs one of <see cref="Names"/>. Bad argument types throw <see cref="ArgumentException"/> (the caller answers
    /// "Invalid arguments"); a change the diagram refuses gives <see cref="ToolOutcome.Error"/>.</summary>
    public static ToolOutcome Run(string name, JsonObject args, ToolContext ctx)
    {
        CheckArgs(name, args);
        try
        {
            return name switch
            {
                "add_device" => AddDevice(args, ctx),
                "add_devices" => AddDevices(args, ctx),
                "add_node" => AddNode(args, ctx),
                "update_node" => UpdateNode(args, ctx),
                "connect" => Connect(args, ctx),
                "set_network" => SetNetwork(args, ctx),
                "move_node" => MoveNode(args, ctx),
                "arrange" => Arrange(args, ctx),
                "place_cards" => PlaceCards(args, ctx),
                "route_link" => RouteLink(args, ctx),
                "remove" => Remove(args, ctx),
                "apply_commands" => ApplyCommands(args, ctx),
                "undo_last" => UndoLast(ctx),
                _ => ToolOutcome.Fail($"{name} is not a changing tool."),
            };
        }
        catch (Refused e)
        {
            return ToolOutcome.Fail(e.Message);
        }
    }

    // Undo labels: English keys the editor translates (the strings test collects N("…")); {0}… are names as the user wrote them.
    private static string N(string english) => english;

    /// <summary>Why a call changes nothing: English, naming the cards.</summary>
    private sealed class Refused(string message) : Exception(message);

    // ------------------------------------------------------------------ add_device

    private static ToolOutcome AddDevice(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var name = Text(a, "name") ?? throw new ArgumentException("name is required");
        var template = Text(a, "template");
        var ip = Text(a, "ip");
        var network = Text(a, "network");
        var props = Props(a);
        var up = Text(a, "connected_to") is { } upId ? NodeArg(p, upId, "connected_to") : null;
        var medium = Text(a, "medium");
        if (medium is not null && Import.DeviceList.RunsInside(medium))
            throw new Refused($"medium {medium} means it runs inside a device: add it with add_node (an item: VM, container, app). add_device's medium says how a device reaches connected_to: ethernet, wifi, vpn, powerline, bluetooth, zigbee, usb.");
        if (template == "internet") return AddInternet(p, name, ip, network, up, props);
        var guessed = false;
        if (template is not null)
        {
            if (TemplateSet.BuiltIn.Find(template) is not { Kind: "device" })
                throw new Refused($"There is no device template '{template}'. Device templates: {TemplateIds("device")}; internet adds the internet cloud. Items, zones, groups, areas and notes are add_node.");
        }
        else if (Import.DeviceList.GuessTemplate(name) is { } guess) (template, guessed) = (guess, true);

        // links the device list doesn't make: the internet's line, power from a UPS or PDU
        LinkKind? own = null;
        switch (up)
        {
            case null or DeviceNode { IsCluster: false, Role: not ("ups" or "pdu") }: break;
            case InternetNode: own = LinkKind.Tunnel; break;
            case DeviceNode { IsCluster: true }:
                throw new Refused($"{Named(up)} is a cluster: it has no cables of its own, its nodes do. Connect the device to the switch of a node, or make it a node of the cluster (update_node members).");
            case DeviceNode: own = LinkKind.Power; break;
            default:
                throw new Refused($"connected_to is the device the new one hangs off (a switch, access point, router, the internet, a UPS); {Named(up)} is {A(up)}. What runs inside a device is add_node; a flow to an item is connect.");
        }
        var plan = Import.DeviceList.AddDevice(p, name, template, ip, network, own is null ? up?.Id : null, own is null ? medium : null);
        var line = plan.Lines.SingleOrDefault();
        if (plan.Command is null || line is not { Outcome: Import.DeviceListOutcome.Added })
            throw new Refused($"{name} can't be added: {string.Join("; ", line?.Details.Select(d => d.ToString()) ?? [])}");
        if (line.Details.FirstOrDefault(d => d.Text == "refused: {0}") is { } refused)
            throw new Refused($"{name} can't be added: {refused.Args[0]}");

        var w = new Work(p);
        // the device list places new cards last; that is done again below, once the card has all its parts
        w.DoAll(plan.Command.Commands.Where(c => c is not Commands.MoveNode));
        var id = w.Created.First(c => w.P.Find(c) is DeviceNode && p.Find(c) is null);
        var via = line.Via?.ToString();
        // what the device list noted beyond the summary's IP and network: Wi-Fi it found the access point for (a medium
        // without connected_to), or why it linked nothing
        var unlinked = false;
        foreach (var d in line.Details.Where(d => d.Text is not ("IP {0}" or "address by DHCP" or "in the network {0}" or "member of {0}" or "MAC {0}")))
            if (d.Text.StartsWith("Wi-Fi from", StringComparison.Ordinal)) via ??= d.ToString();
            else
            {
                w.Warnings.Add(d.ToString());
                unlinked = true;
            }
        if (medium is not null && own is not null)
            w.Warnings.Add(own == LinkKind.Tunnel
                ? $"medium {medium} was left out: the internet reaches {name} as its line, a tunnel into its WAN port."
                : $"medium {medium} was left out: {up!.DisplayName} powers {name}. A UPS's USB signal cable is connect with kind console and label USB.");
        if (own == LinkKind.Tunnel)
        {
            var l = InternetLine(w, up!.Id, id, null, null, null, null);
            via = $"the internet's line from {Port(w.P, l.A)} to {(l.B.Port is null ? "the card" : Port(w.P, l.B))} (tunnel {l.Id})";
        }
        else if (own == LinkKind.Power)
        {
            w.Do(Connections.NewLink(w.P, LinkKind.Power, up!.Id, id));
            via = $"powered by {up.DisplayName}";
        }
        // a cabled device on a network: its port is on that network, and so is the other end's when it has none (not WAN ports)
        if (w.P.Find(id) is DeviceNode { Vlan: { } vlan } && w.P.FindVlan(vlan) is { Overlay: false })
            foreach (var cable in w.P.Links.Where(l => l.Kind == LinkKind.Cable && l.Touches(id) && p.FindLink(l.Id) is null).ToList())
                if (Command.PortOf(w.P, cable.A) is { } pa && Command.PortOf(w.P, cable.B) is { } pb && !Connections.IsWan(pa) && !Connections.IsWan(pb))
                    foreach (var (end, port) in new[] { (cable.A, pa), (cable.B, pb) })
                        if (port.Untagged is null && port.Tagged.Count == 0)
                            w.Do(new SetPort { Node = end.Node, Port = port.Id, Props = new JsonObject { ["untagged"] = vlan } });
        if (props is { Count: > 0 })
        {
            w.Do(new SetNodeProps { Id = id, Props = props }, "props");
            CheckKnown(props, w.P.Find(id)!);
        }
        w.DoAll(AutoPlace.PlaceNew(w.P));

        foreach (var v in w.P.Vlans.Where(v => p.FindVlan(v.Id) is null))
            w.Warnings.Add($"The network “{v.Name}” didn't exist and was added (key {v.Id}): give it a subnet with set_network, or remove it if you meant one of these: {NetworkList(p)}.");
        if (p.Nodes.Where(n => n is DeviceNode && n.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(n => n.Id).ToList() is { Count: > 0 } twins)
            w.Warnings.Add($"Another card is called {name} already ({string.Join(", ", twins)}); this one is {id}. Remove one if they are the same device.");
        // Wi-Fi from a box that has no SSID yet (an ISP box from its template): the link has no name
        foreach (var wifi in w.P.Links.Where(l => l.Kind == LinkKind.Wireless && l.Label is null && l.Touches(id) && p.FindLink(l.Id) is null))
            if (w.P.Find(wifi.A.Node == id ? wifi.B.Node : wifi.A.Node) is DeviceNode { Ssids.Count: 0 } sender)
                w.Warnings.Add($"{Named(sender)} has no SSID yet, so the Wi-Fi link {wifi.Id} has no name: add its ssids with update_node (name, redactedName, vlan).");
        if (medium is not null && up is null && via is null && !unlinked && w.P.Find(id)!.OverlayIds.Count == 0)
            w.Warnings.Add($"medium {medium} without connected_to linked nothing: connect it to the device it reaches that way (connect, or add_device with connected_to).");

        var added = (DeviceNode)w.P.Find(id)!;
        var sb = new StringBuilder($"Added {Named(added)}: {KindName(added)}");
        if (guessed) sb.Append(" (guessed from the name; update_node with template changes it)");
        if (added.Ip is { } addedIp) sb.Append(", IP ").Append(addedIp);
        if (added.Dhcp) sb.Append(", address by DHCP");
        if (added.Vlan is { } net) sb.Append(", network ").Append(NetworkName(w.P, net));
        foreach (var o in added.Overlays ?? []) sb.Append(", member of ").Append(NetworkName(w.P, o));
        if (via is not null) sb.Append(", ").Append(via);
        return w.Done(sb.Append('.').ToString(), N("Assistant: add device {0}"), added.Name);
    }

    /// <summary>add_device with the template internet: the internet cloud (one per diagram).</summary>
    private static ToolOutcome AddInternet(Project p, string name, string? ip, string? network, Node? up, JsonObject? props)
    {
        if (p.Nodes.OfType<InternetNode>().FirstOrDefault() is { } there)
            throw new Refused($"The diagram has its internet node already: {Named(there)}. A second site's ISP box goes to another port of it.");
        if (ip is not null || network is not null || up is not null)
            throw new Refused("The internet node takes no ip, network or connected_to: add the ISP box with connected_to set to it. Its note, down and up (speeds) go into props.");
        var node = WithProps(TemplateSet.BuiltIn.Find("internet")!.Create() is InternetNode i ? i with { Name = name } : throw new InvalidOperationException("no internet template"), props);
        var w = new Work(p);
        var id = w.Do(new Commands.AddNode { Node = node }).Created[0];
        w.DoAll(AutoPlace.PlaceNew(w.P));
        return w.Done($"Added the internet node {Named(w.P.Find(id)!)}. Connect the ISP box to it with add_device connected_to {id}, or connect kind tunnel.",
            N("Assistant: add device {0}"), name);
    }

    // ------------------------------------------------------------------ add_devices

    private static ToolOutcome AddDevices(JsonObject a, ToolContext ctx)
    {
        if (a["rows"] is not JsonArray rows) throw new ArgumentException("rows must be a list of objects");
        if (rows.Count is 0 or > 500) throw new ArgumentException("rows takes 1 to 500 rows");
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JsonObject o) throw new ArgumentException($"row {i + 1} is not an object");
            foreach (var (k, v) in o)
                if (v is JsonObject || (v is JsonArray list && (k != "tags" || list.Any(x => x is not JsonValue))))
                    throw new ArgumentException($"row {i + 1}: {k} must be text (tags may be a list of words)");
        }
        var dry = Bool(a, "dry_run") ?? false;
        var plan = Import.DeviceList.Plan(ctx.Project, Import.DeviceList.Parse(rows.ToJsonString()));
        var report = new StringBuilder($"{plan.Added} added, {plan.Updated} updated, {plan.Unchanged} unchanged, {plan.Skipped} skipped.");
        // a row without name, IP or MAC is named by its number
        string Row(Import.DeviceListLine l) => l.Name == l.Row.ToString(CultureInfo.InvariantCulture) ? $"row {l.Row}" : $"row {l.Row} ({l.Name})";
        foreach (var l in plan.Lines)
        {
            report.Append('\n').Append(Row(l)).Append(": ").Append(l.Outcome switch
            {
                Import.DeviceListOutcome.Added => $"added as {l.NewKind}{(l.NewType is null ? "" : $" ({l.NewType})")}{(l.Place is null ? "" : $" in {l.Place}")}",
                Import.DeviceListOutcome.Updated => $"updated (found {l.Match})",
                Import.DeviceListOutcome.Unchanged => $"unchanged (found {l.Match})",
                _ => "skipped",
            });
            if (l.Via is not null) report.Append("; ").Append(l.Via);
            foreach (var d in l.Details) report.Append("; ").Append(d);
        }
        var warnings = plan.Warnings.Select(x => x.ToString())
            .Concat(plan.Lines.Where(l => l.Outcome == Import.DeviceListOutcome.Skipped).Select(l => $"{Cap(Row(l))} was skipped: {string.Join("; ", l.Details)}"))
            .ToList();
        if (dry) return ToolOutcome.Read($"Dry run, nothing changed. Without dry_run: {report}{Listed(warnings)}");
        if (plan.Rows == 0) return ToolOutcome.Fail($"No row could be added or matched, nothing changed. {report}");
        if (plan.Command is null) return ToolOutcome.Read($"Nothing changed: every row matches its card already. {report}");
        var batch = plan.Command with { Name = N("Assistant: add or update {0} devices"), NameArgs = [plan.Rows.ToString(CultureInfo.InvariantCulture)] };
        return ToolOutcome.Change(batch, report.ToString(), warnings);
    }

    private static string Listed(List<string> warnings) => warnings.Count == 0 ? "" : "\nWarnings:\n" + string.Join("\n", warnings);

    // ------------------------------------------------------------------ add_node

    private static ToolOutcome AddNode(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var kind = Text(a, "kind") ?? throw new ArgumentException("kind is required");
        if (kind is not ("item" or "zone" or "group" or "area" or "note" or "card"))
            throw new ArgumentException("kind must be item, zone, group, area, note or card (devices are add_device)");
        var parentId = Text(a, "parent");
        var inArea = Text(a, "in_area");
        var template = Text(a, "template");
        var props = Props(a);
        Node? parent = null;
        if (kind is "item" or "zone" or "group")
        {
            if (inArea is not null) throw new Refused($"in_area is for areas, notes and cards; {A(kind)} goes into its parent.");
            if (parentId is null)
                throw new Refused(kind switch
                {
                    "item" => "An item needs a parent: the device, zone or group it runs in, the item (a VM) it runs in, or the card it is a box of.",
                    "zone" => "A zone needs a parent: the device it is in.",
                    _ => "A group needs a parent: the zone it is in.",
                });
            parent = NodeArg(p, parentId, "parent");
            if (!Command.Accepts(parent.Kind, kind)) throw new Refused($"{Named(parent)} is {A(parent)} and can't hold {A(kind)}: {Holders(kind)}.");
            if (OneLevel(p, parent, null) is { } why) throw new Refused(why);
        }
        else if (parentId is not null) throw new Refused($"{A(kind)} is top-level (parent is for items, zones and groups); in_area puts it into an area.");
        if (parent is CardNode && Text(props ?? [], "of") is { } of && p.Find(of) is null)
            throw new Refused($"of must be the id of a device or item; there is no '{of}' (find gives ids).");

        var node = NewNode(kind, template, props, p, parent) with { Id = "", Parent = parent?.Id };
        node = WithProps(node, props);
        if (node is ItemNode { Name: "", Of: null } box && parent is CardNode) node = box with { Name = "Box" };
        if (parent is ZoneNode zone && props?.ContainsKey("column") != true)
            node = node switch
            {
                ItemNode i => i with { Column = Zones.FreeColumn(p, zone) },
                GroupNode g => g with { Column = Zones.FreeColumn(p, zone) },
                _ => node,
            };
        var w = new Work(p);
        string where;
        if (parent is not null)
        {
            w.Do(new Commands.AddNode { Node = node });
            where = $"in {PathOf(p, parent)}";
        }
        else if (inArea is not null)
        {
            if (NodeArg(p, inArea, "in_area") is not AreaNode { X: not null, Y: not null } area)
                throw new Refused($"in_area must be an area (a room, rack, site); {Named(p.Find(inArea)!)} is {A(p.Find(inArea)!)}.");
            w.DoAll(AutoPlace.AddInto(p, node, area.Id, ctx.CardBounds).Commands);
            where = $"in the area {Named(area)}";
        }
        else
        {
            var spot = Beside(p, node, ctx.CardBounds);
            w.Do(new Commands.AddNode { Node = node with { X = spot.X, Y = spot.Y } });
            where = "beside the diagram";
        }
        var made = w.P.Find(w.Created[0])!;
        var label = kind switch
        {
            "item" => N("Assistant: add item {0}"),
            "zone" => N("Assistant: add zone {0}"),
            "group" => N("Assistant: add group {0}"),
            "area" => N("Assistant: add area {0}"),
            "card" => N("Assistant: add card {0}"),
            _ => N("Assistant: add note"),
        };
        var extra = made switch
        {
            AreaNode => " Move cards into it with move_node.",
            CardNode => " Add its boxes with add_node (kind item, parent the card), then connect them with flows.",
            _ => "",
        };
        return w.Done($"Added {Named(made)}: {KindName(made)}, {where}.{extra}", label, made.DisplayName);
    }

    /// <summary>The template's node for add_node: one named, else for an item the one for its type (or the host's usual one).</summary>
    private static Node NewNode(string kind, string? template, JsonObject? props, Project p, Node? parent)
    {
        // a zone is named after what its device runs ("Docker" on a NAS); a name in props replaces it
        if (kind == "zone" && template is null or "zone")
            return (ZoneNode)TemplateSet.BuiltIn.Find("zone")!.Create() with { Name = Zones.NameFor(p, parent!.Id) };
        if (template is not null)
        {
            if (TemplateSet.BuiltIn.Find(template) is { } t && t.Kind == kind) return t.Create();
            throw new Refused($"'{template}' is not a template for {A(kind)}. Templates for it: {TemplateIds(kind)}.");
        }
        if (kind != "item") return TemplateSet.BuiltIn.Find(kind)!.Create();
        // a box in a card: plain, its type, icons and words come from props (or from the card or item it stands for, "of")
        if (parent is CardNode) return new ItemNode { Id = "", Name = "" };
        if (props?["type"] is JsonValue tv && tv.GetValueKind() == JsonValueKind.String && tv.GetValue<string>().Trim() is { Length: > 0 } type)
            return TemplateSet.BuiltIn.All.FirstOrDefault(t => t.Node is ItemNode f && f.Type.Equals(type, StringComparison.OrdinalIgnoreCase))?.Create()
                   ?? (ItemNode)TemplateSet.BuiltIn.Find("app")!.Create() with { Icons = [] };
        return TemplateSet.BuiltIn.ContainerFor(p, parent!.Id).Create();
    }

    /// <summary>A free spot right of everything placed, for an area or note added outside any area.</summary>
    private static Pt Beside(Project p, Node n, IReadOnlyDictionary<string, Rect>? bounds)
    {
        var rc = new RenderContext(p, new RenderOptions { Editor = true });
        var size = NodeRenderer.Render(rc, n with { Id = "\u0001new", X = 0, Y = 0 });
        var placed = p.TopLevel.Where(x => x.X is not null && x.Y is not null)
            .Select(x => bounds is not null && bounds.TryGetValue(x.Id, out var r) ? r : NodeRenderer.Render(rc, x).Bounds).ToList();
        var center = placed.Count == 0
            ? new Pt(40 + size.Width / 2, 40 + size.Height / 2)
            : new Pt(placed.Max(r => r.Right) + MakeRoom.Gap + size.Width / 2, placed.Min(r => r.Y) + size.Height / 2);
        return AutoPlace.SpotFor(p, n, center, bounds);
    }

    // ------------------------------------------------------------------ update_node

    private static ToolOutcome UpdateNode(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var n = NodeArg(p, Text(a, "id") ?? throw new ArgumentException("id is required"), "id");
        var props = Props(a);
        var template = Text(a, "template");
        if (props is not { Count: > 0 } && template is null) throw new ArgumentException("give props, template or both");
        var w = new Work(p);
        var changed = new List<string>();
        if (template is not null)
        {
            if (n is not (DeviceNode or ItemNode or AreaNode))
                throw new Refused($"{Named(n)} is {A(n)}: only devices, items and areas have a type (template).");
            if (TemplateSet.BuiltIn.Find(template) is not { } t || t.Kind != n.Kind)
                throw new Refused($"'{template}' is not a template for {A(n)}. Templates for {Named(n)}: {TemplateIds(n.Kind)}.");
            w.Do(new ApplyTemplate { Id = n.Id, Template = template });
            changed.Add($"now {KindName(w.P.Find(n.Id)!)}");
        }
        if (props is { Count: > 0 })
        {
            w.Do(new SetNodeProps { Id = n.Id, Props = props });
            CheckKnown(props, w.P.Find(n.Id)!);
            changed.Add(string.Join(", ", props.Select(kv => kv.Value is null ? $"{kv.Key} removed" : kv.Key)));
        }
        // ports that went took their cables with them
        foreach (var gone in p.Links.Where(l => w.P.FindLink(l.Id) is null))
            w.Warnings.Add($"The cable {gone.Id} ({Port(p, gone.A)} → {Port(p, gone.B)}) went with its port.");
        return w.Done($"Changed {Named(n)}: {string.Join("; ", changed)}.", N("Assistant: change {0}"), n.DisplayName);
    }

    // ------------------------------------------------------------------ connect

    private static ToolOutcome Connect(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var from = NodeArg(p, Text(a, "from") ?? throw new ArgumentException("from is required"), "from");
        var to = NodeArg(p, Text(a, "to") ?? throw new ArgumentException("to is required"), "to");
        if (from.Id == to.Id) throw new Refused($"from and to are both {Named(from)}: a link joins two cards.");
        foreach (var end in new[] { from, to })
            if (!Command.IsLinkEnd(end)) throw new Refused($"{Named(end)} is {A(end)}: links end on devices, the internet, zones and items.");
        var linkType = Text(a, "type") is { } typeKey
            ? p.FindLinkType(typeKey) ?? throw new Refused(p.LinkTypes.Count == 0
                ? $"The project has no link types yet; add one with apply_commands addLinkType, or leave type out."
                : $"There is no link type '{typeKey}'. Link types: {string.Join(", ", p.LinkTypes.Select(t => $"{t.Id} ({t.Name})"))}.")
            : null;
        var fromPort = Text(a, "from_port") is { } fp ? PortArg(p, from, fp, "from_port") : null;
        var toPort = Text(a, "to_port") is { } tp ? PortArg(p, to, tp, "to_port") : null;
        // from or to a port of a port type such as HDMI, without a kind: the link that port type makes
        var portLink = Text(a, "kind") is null && linkType is null
            ? p.LinkFrom(p.PortTypeOf(Command.PortsOf(from)?.Find(x => x.Id == fromPort)))
              ?? p.LinkFrom(p.PortTypeOf(Command.PortsOf(to)?.Find(x => x.Id == toPort)))
            : null;
        if (portLink is { Type: { } fromPortType }) linkType = p.FindLinkType(fromPortType);
        var kind = Text(a, "kind") is { } k ? ParseKind(k) : linkType is not null || portLink is not null ? LinkKind.Console : DefaultKind(p, from, to);
        if (linkType is not null && kind != LinkKind.Console) throw new Refused($"A link type goes on a console link: leave kind out, or use kind console.");
        var speed = Text(a, "speed");
        var label = Text(a, "label");
        var bond = Text(a, "bond");
        var vlan = Text(a, "network") is { } net ? p.FindVlan(net) ?? throw new Refused(NoNetwork(p, net)) : null;
        if (kind != LinkKind.Cable && (speed ?? bond) is not null) throw new Refused($"speed and bond are for cables; this is a {KindWord(kind)} link.");
        if (kind is LinkKind.Wireless or LinkKind.Power or LinkKind.Flow && (fromPort ?? toPort) is not null)
            throw new Refused($"{Cap(KindWord(kind))} links end on the card, not on a port: leave from_port and to_port out.");

        var w = new Work(p);
        Link link;
        if (kind == LinkKind.Cable)
        {
            foreach (var end in new[] { from, to })
                if (Command.PortsOf(end) is null)
                    throw new Refused($"A cable goes from port to port, between devices or the internet; {Named(end)} is {A(end)}. Data between apps is kind flow.");
            if (speed is not null && !Speed().IsMatch(speed)) throw new Refused($"speed '{speed}' is not a speed: 10G, 5G, 2.5G, 1G or 100M.");
            if (vlan is { Overlay: true }) throw new Refused($"{vlan.Name} is an overlay network: its members join it with overlays, not by cable.");
            w.DoAll(Connections.NewCable(p, from.Id, to.Id, downstream: true, fromPort, toPort, speed).Commands);
            link = w.P.FindLink(w.Created.Last(id => w.P.FindLink(id) is not null))!;
            var set = new JsonObject();
            if (label is not null) set["label"] = label;
            if (bond is not null) set["bond"] = bond;
            if (set.Count > 0) w.Do(new SetLink { Id = link.Id, Props = set });
            // the network: on both ports, where they have none
            if (vlan is not null)
            {
                foreach (var end in new[] { link.A, link.B })
                    if (Command.PortOf(w.P, end) is { Untagged: null, Tagged.Count: 0 } port)
                        w.Do(new SetPort { Node = end.Node, Port = port.Id, Props = new JsonObject { ["untagged"] = vlan.Id } });
                    else if (Command.PortOf(w.P, end) is { } other && other.Untagged != vlan.Id && !other.Tagged.Contains(vlan.Id))
                        w.Warnings.Add($"{Port(w.P, end)} keeps its networks; set them with apply_commands setPort if the cable should carry {vlan.Name}.");
            }
            link = w.P.FindLink(link.Id)!;
            if (bond is not null && Bonds.For(w.P, link.Id) is null)
                w.Warnings.Add($"The bond {bond} has one cable so far: connect the others between the same two cards with the same bond.");
        }
        else if (kind == LinkKind.Tunnel && (from is InternetNode || to is InternetNode))
        {
            var (inet, box, inetPort, boxPort) = from is InternetNode ? (from, to, fromPort, toPort) : (to, from, toPort, fromPort);
            link = InternetLine(w, inet.Id, box.Id, inetPort, boxPort, label, vlan?.Id);
        }
        else
        {
            var c = Connections.NewLink(p, kind, from.Id, to.Id, label);
            // power may have turned round: each card keeps the port named for it
            string? PortOn(string node) => node == from.Id ? fromPort : toPort;
            var l = c.Link with { A = c.Link.A with { Port = PortOn(c.Link.A.Node) }, B = c.Link.B with { Port = PortOn(c.Link.B.Node) } };
            if (vlan is not null) l = l with { Vlan = vlan.Id };
            if (linkType is not null) l = l with { Type = linkType.Id };
            if (kind == LinkKind.Wireless && label is null) l = l with { Label = Ssid(p, l) };
            if (kind == LinkKind.Power && !new[] { from, to }.Any(x => x is DeviceNode { Role: "ups" or "pdu" }))
                w.Warnings.Add($"Neither end is a UPS or PDU: power runs from what feeds ({from.Id}) to what it feeds ({to.Id}).");
            var made = w.Do(c with { Link = l }).Created[0];
            link = w.P.FindLink(made)!;
        }
        if (kind != LinkKind.Cable && p.Links.FirstOrDefault(l => l.Kind == kind && l.Type == linkType?.Id && l.Touches(from.Id) && l.Touches(to.Id)) is { } twin)
            w.Warnings.Add($"There was a {KindWord(kind)} link between them already ({twin.Id}{(twin.Label is null ? "" : $", {twin.Label}")}); remove one if they are the same.");
        return w.Done(Describe(w.P, link), N("Assistant: connect {0} to {1}"), from.DisplayName, to.DisplayName);
    }

    /// <summary>The kind the editor picks for two cards; the internet's line to a box is a tunnel (CLAUDE.md).</summary>
    private static LinkKind DefaultKind(Project p, Node from, Node to) =>
        (from, to) is (InternetNode, DeviceNode) or (DeviceNode, InternetNode) ? LinkKind.Tunnel : Template.DefaultLink(p, from, to);

    private static LinkKind ParseKind(string text) => text.ToLowerInvariant() switch
    {
        "cable" or "ethernet" => LinkKind.Cable,
        "wireless" or "wifi" or "wi-fi" => LinkKind.Wireless,
        "tunnel" or "vpn" => LinkKind.Tunnel,
        "power" => LinkKind.Power,
        "console" => LinkKind.Console,
        "flow" => LinkKind.Flow,
        "powerline" or "plc" => LinkKind.Powerline,
        _ => throw new ArgumentException("kind must be cable, wireless, tunnel, power, console, flow or powerline"),
    };

    private static string KindWord(LinkKind k) => k switch
    {
        LinkKind.Wireless => "Wi-Fi",
        _ => JsonSerializer.Serialize(k, McpJsonContext.Default.LinkKind).Trim('"'),
    };

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// The internet's line to a box (CLAUDE.md: a tunnel from the internet's port to the box's DSL, fibre or cable port): from
    /// the named port or the internet's first free one (a new one when every port is taken) to the named port or the box's
    /// first free WAN-side port, else to the card.
    /// </summary>
    private static Link InternetLine(Work w, string internet, string box, string? internetPort, string? boxPort, string? label, string? vlan)
    {
        if (internetPort is null && Connections.FirstFreePort(w.P, internet) is { } free) internetPort = free.Id;
        if (internetPort is null)
        {
            var net = w.P.Find(internet)!;
            var added = Connections.PortFor(net, Command.PortsOf(net)!);
            w.Do(new AddPort { Node = internet, Port = added });
            internetPort = added.Id;
        }
        boxPort ??= Command.PortsOf(w.P.Find(box)!)?.FirstOrDefault(x => IsUplink(x) && w.P.LinkAt(box, x.Id) is null)?.Id;
        var link = new Link { Id = "", Kind = LinkKind.Tunnel, A = new PortRef(internet, internetPort), B = new PortRef(box, boxPort), Label = label, Vlan = vlan };
        var id = w.Do(new Commands.Connect { Link = link }).Created[0];
        return w.P.FindLink(id)!;
    }

    private static readonly string[] UplinkWords = ["wan", "dsl", "vdsl", "adsl", "pon", "gpon", "xgs", "fiber", "fibre", "ftth", "ont", "coax", "docsis", "lte"];

    private static bool IsUplink(Port x) =>
        UplinkWords.Any(u => x.Id.StartsWith(u, StringComparison.OrdinalIgnoreCase) || x.Label?.StartsWith(u, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>A Wi-Fi link's SSID: the sender's SSID on the link's network, else its only SSID; null when that doesn't say.</summary>
    private static string? Ssid(Project p, Link l)
    {
        var sender = new[] { l.A.Node, l.B.Node }.Select(p.Find).OfType<DeviceNode>().FirstOrDefault(d => d.Ssids.Count > 0);
        if (sender is null) return null;
        var on = l.Vlan is { } v ? sender.Ssids.Where(s => s.Vlan == v || s.Vlans.Contains(v)).ToList() : [.. sender.Ssids];
        return on is [var one] && one.Name.Length > 0 ? one.Name : null;
    }

    /// <summary>A port named by id, or by its label when one port has it ("3" for ether3).</summary>
    private static string PortArg(Project p, Node n, string text, string arg)
    {
        var ports = Command.PortsOf(n) ?? throw new Refused($"{Named(n)} is {A(n)} and has no ports; {arg} is for devices and the internet.");
        if (ports.Any(x => x.Id == text)) return text;
        if (ports.Where(x => string.Equals(x.Label, text, StringComparison.OrdinalIgnoreCase)).ToList() is [var one]) return one.Id;
        var free = ports.Where(x => p.LinkAt(n.Id, x.Id) is null).Select(x => x.Label is { } l && l != x.Id ? $"{x.Id} ({l})" : x.Id).ToList();
        throw new Refused($"{Named(n)} has no port '{text}'. "
                          + (free.Count == 0 ? "All its ports are taken" : $"Free ports: {string.Join(", ", free.Take(24))}{(free.Count > 24 ? "…" : "")}")
                          + $"; leave {arg} out to take the first free port, or a new one.");
    }

    /// <summary>"Cable sw-nas: switch port 3 → nas port eth0, 1G."</summary>
    private static string Describe(Project p, Link l)
    {
        var sb = new StringBuilder(l.Kind == LinkKind.Cable ? "Cable " : $"{Cap(KindWord(l.Kind))} link ");
        sb.Append(l.Id).Append(": ").Append(Port(p, l.A)).Append(" → ").Append(Port(p, l.B));
        if (l.Kind == LinkKind.Cable) sb.Append(", ").Append(l.Speed);
        if (l.Bond is { } bond) sb.Append(", bond ").Append(bond);
        if (l.Label is { } label) sb.Append(", label ").Append(label);
        if (l.Vlan is { } v) sb.Append(", network ").Append(NetworkName(p, v));
        return sb.Append('.').ToString();
    }

    /// <summary>"switch port 3", "nas": a link's end as the canvas names it.</summary>
    private static string Port(Project p, PortRef end)
    {
        var name = p.Find(end.Node) is { } n ? Named(n) : end.Node;
        return Command.PortOf(p, end) is { } port ? $"{name} port {port.Label ?? port.Id}" : end.Port is null ? name : $"{name} port {end.Port}";
    }

    [GeneratedRegex(@"^\d+(\.\d+)?[MG]$")]
    private static partial Regex Speed();

    // ------------------------------------------------------------------ set_network

    private static ToolOutcome SetNetwork(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var id = Text(a, "id");
        var name = Text(a, "name");
        var subnet = Text(a, "subnet");
        var tag = Text(a, "tag");
        var color = Text(a, "color");
        var note = Text(a, "note");
        var overlay = Bool(a, "overlay");
        var dhcp = Bool(a, "dhcp");
        var vlanGiven = a.ContainsKey("vlan");
        var number = a["vlan"] switch
        {
            null => (int?)null,
            JsonValue v when v.TryGetValue<int>(out var i) => i,
            JsonValue v when v.TryGetValue<string>(out var s) && int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var i) => i,
            _ => throw new ArgumentException("vlan must be a whole number (1–4094) or null"),
        };
        if (number is < 1 or > 4094) throw new ArgumentException("vlan must be 1–4094");
        if (subnet is not null && Redactor.ParseSubnet(subnet) is null) throw new Refused($"subnet '{subnet}' is not a subnet: write it as CIDR, 192.168.1.0/24.");
        if (color is not null && !Color().IsMatch(color)) throw new Refused($"color '{color}' is not a colour: #rrggbb.");
        if (number is not null && tag is not null) throw new Refused($"A VLAN's tag is VLAN {number}: give vlan or tag, not both.");
        if (number is not null && (overlay == true || (id is not null && p.FindVlan(id) is { Overlay: true } && overlay != false)))
            throw new Refused("An overlay network (Tailscale, ZeroTier) has no VLAN number.");
        if (number is { } n && p.Vlans.FirstOrDefault(v => v.VlanId == n && v.Id != id) is { } taken)
            throw new Refused($"VLAN {n} is the network {taken.Name} (key {taken.Id}) already.");
        if (name is not null && p.Vlans.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && v.Id != id) is { } same)
            throw new Refused($"There is a network called {same.Name} already (key {same.Id}){(id is null ? "; pass id: " + same.Id + " to change it" : "")}.");
        var w = new Work(p);
        if (id is null)
        {
            if (name is null) throw new Refused("name is needed to add a network (LAN, IoT, Guest, Tailscale…); id changes one that exists.");
            var key = number is { } k && !p.HasId(k.ToString(CultureInfo.InvariantCulture)) ? k.ToString(CultureInfo.InvariantCulture) : Ids.Unique(name, p.HasId);
            var v = new Vlan
            {
                Id = key,
                Name = name,
                Tag = number is { } t ? $"VLAN {t.ToString(CultureInfo.InvariantCulture)}" : tag,
                Subnet = subnet,
                Color = color?.ToLowerInvariant() ?? Template.NewNetwork(p, i => $"Network {i}").Color,
                Note = note,
                Overlay = overlay ?? false,
                Dhcp = dhcp ?? false,
            };
            w.Do(new AddVlan { Vlan = v });
            var how = v.Overlay ? $"devices and items join it with overlays: [\"{key}\"]" : $"ports, devices, zones and items name it as {key}";
            return w.Done($"Added the network {v.Name} (key {key}{(v.Tag is null ? "" : $", {v.Tag}")}{(v.Subnet is null ? "" : $", {v.Subnet}")}, {v.Color}): {how}.",
                N("Assistant: add network {0}"), v.Name);
        }
        var old = p.FindVlan(id) ?? throw new Refused(NoNetwork(p, id) + " Leave id out to add a network.");
        var props = new JsonObject();
        if (name is not null) props["name"] = name;
        // an empty text removes the value
        if (a.ContainsKey("subnet")) props["subnet"] = subnet;
        if (a.ContainsKey("note")) props["note"] = note;
        if (color is not null) props["color"] = color.ToLowerInvariant();
        if (overlay is { } o) props["overlay"] = o;
        if (dhcp is { } byDhcp) props["dhcp"] = byDhcp;
        if (number is { } nr) props["tag"] = $"VLAN {nr.ToString(CultureInfo.InvariantCulture)}";
        else if (a.ContainsKey("tag")) props["tag"] = tag;
        else if (vlanGiven && old.VlanId is not null) props["tag"] = null;   // vlan: null makes it a plain network
        if (props.Count == 0) throw new ArgumentException("nothing to change: give name, subnet, vlan, tag, color, note, overlay or dhcp");
        if (old.Overlay && overlay == false)
        {
            var members = p.Nodes.Count(x => x.OverlayIds.Contains(id));
            if (members > 0) w.Warnings.Add($"{members} member{(members == 1 ? "" : "s")} left {old.Name}: it is no longer an overlay network.");
        }
        w.Do(new SetVlan { Id = id, Props = props });
        var now = w.P.FindVlan(id)!;
        return w.Done($"Changed the network {now.Name} (key {id}): {string.Join(", ", props.Select(kv => kv.Value is null ? $"{kv.Key} removed" : kv.Key))}.",
            N("Assistant: change network {0}"), now.Name);
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Color();

    // ------------------------------------------------------------------ move_node

    private static ToolOutcome MoveNode(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        var n = NodeArg(p, Text(a, "id") ?? throw new ArgumentException("id is required"), "id");
        var into = NodeArg(p, Text(a, "into") ?? throw new ArgumentException("into is required"), "into");
        var w = new Work(p);
        if (into is AreaNode area)
        {
            if (n.Parent is { } up)
                throw new Refused($"{Named(n)} is inside {Named(p.Find(up)!)}: only top-level cards go into areas, so move the device it is on.");
            if (n.Id == area.Id) throw new Refused("An area can't go into itself.");
            if (Locks.IsPinned(n)) throw new Refused($"{Named(n)} is locked in place by the user; ask them to unlock it first.");
            if (n.X is null || n.Y is null || area.X is null || area.Y is null)
                throw new Refused($"{Named(n.X is null ? n : area)} has no place in the diagram yet: the editor places it when the file is opened.");
            var map = ctx.CardBounds is { } drawn ? Layout.Areas.Of(p, drawn) : Layout.Areas.Of(p);
            if (map.AreaOf(n.Id) == area.Id) throw new Refused($"{Named(n)} is in {Named(area)} already.");
            if (n is AreaNode && map.Inside(n.Id).Contains(area.Id)) throw new Refused($"{Named(area)} is inside {Named(n)}: an area can't go into an area inside it.");
            w.DoAll(AutoPlace.MoveInto(p, map, n.Id, area.Id).Commands);
        }
        else
        {
            if (n.Parent is null)
                throw new Refused($"{Named(n)} is a top-level card: it moves only into an area (a room, rack, site). Items, zones and groups move into devices, zones and groups.");
            if (!Command.Accepts(into.Kind, n.Kind)) throw new Refused($"{Named(into)} is {A(into)} and can't hold {A(n)}: {Holders(n.Kind)}.");
            if (n.Parent == into.Id) throw new Refused($"{Named(n)} is in {Named(into)} already.");
            if (n.Id == into.Id || IsInside(p, into, n.Id)) throw new Refused($"{Named(into)} is inside {Named(n)}, so {Named(n)} can't go into it.");
            if (OneLevel(p, into, n) is { } why) throw new Refused(why);
            var move = TreeMove.MoveTo(p, n.Id, into.Id) ?? throw new Refused($"{Named(n)} can't go into {Named(into)}: it is inside it.");
            w.Do(move);
            if (into is ZoneNode zone && w.P.Find(n.Id) is ItemNode or GroupNode && Zones.FreeColumn(p, zone) is var col
                && (w.P.Find(n.Id) switch { ItemNode i => i.Column, GroupNode g => g.Column, _ => col }) != col)
                w.Do(new SetNodeProps { Id = n.Id, Props = new JsonObject { ["column"] = col } });
        }
        return w.Done($"Moved {Named(n)} into {Named(into)}.", N("Assistant: move {0} into {1}"), n.DisplayName, into.DisplayName);
    }

    // ------------------------------------------------------------------ remove

    private static ToolOutcome Remove(JsonObject a, ToolContext ctx)
    {
        var p = ctx.Project;
        if (a["ids"] is not JsonArray list || list.Count == 0) throw new ArgumentException("ids must be a list of ids of nodes and links, or keys of networks");
        var ids = list.Select(x => x is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>().Trim() : throw new ArgumentException("ids must be strings"))
            .Distinct().ToList();
        var unknown = ids.Where(id => p.Find(id) is null && p.FindLink(id) is null && p.FindVlan(id) is null).ToList();
        if (unknown.Count > 0) throw new Refused($"Nothing was deleted. {string.Join(" ", unknown.Select(u => NoNode(p, u, null)))}");
        var w = new Work(p);
        var gone = new List<string>();
        foreach (var id in ids.Where(id => p.FindLink(id) is not null))
        {
            if (w.P.FindLink(id) is not { } l) continue;
            // a bond's other cables stay bonded (a last one left alone is a plain cable)
            w.Do(Bonds.For(w.P, id) is not null ? Connections.DeleteFromBond(w.P, l) : new Disconnect { Id = id });
            gone.Add($"the {KindWord(l.Kind)}{(l.Kind == LinkKind.Cable ? "" : " link")} {id} ({Port(p, l.A)} → {Port(p, l.B)})");
        }
        foreach (var id in ids.Where(id => p.Find(id) is not null))
        {
            // what was inside a node deleted before it went with it
            if (w.P.Find(id) is not { } n) continue;
            var inside = w.P.Descendants(id).Select(d => d.Id).Append(id).ToHashSet();
            var links = w.P.Links.Count(l => inside.Contains(l.A.Node) || inside.Contains(l.B.Node));
            w.Do(new RemoveNode { Id = id });
            var with = new List<string>();
            if (inside.Count > 1) with.Add($"{inside.Count - 1} node{(inside.Count == 2 ? "" : "s")} inside it");
            if (links > 0) with.Add($"{links} link{(links == 1 ? "" : "s")}");
            gone.Add($"{Named(n)}{(with.Count == 0 ? "" : $" with {string.Join(" and ", with)}")}");
        }
        foreach (var id in ids.Where(id => p.FindVlan(id) is not null))
        {
            var v = w.P.FindVlan(id)!;
            var uses = Uses(w.P, id);
            w.Do(new RemoveVlan { Id = id });
            gone.Add($"the network {v.Name} ({id}){(uses == 0 ? "" : $"; {uses} reference{(uses == 1 ? "" : "s")} to it cleared")}");
        }
        var first = p.Find(ids[0])?.DisplayName ?? p.FindVlan(ids[0])?.Name ?? ids[0];
        return ids.Count == 1
            ? w.Done($"Deleted {string.Join("; ", gone)}.", N("Assistant: delete {0}"), first)
            : w.Done($"Deleted {string.Join("; ", gone)}.", N("Assistant: delete {0} and {1} more"), first, (ids.Count - 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>How many places name the network: cards, ports, SSIDs, overlay memberships and links.</summary>
    private static int Uses(Project p, string vlan) =>
        p.Nodes.Sum(n => n.Nics.Count(i => i.Vlan == vlan) + n switch
        {
            DeviceNode d => (d.Vlan == vlan ? 1 : 0) + d.Ports.Count(x => x.Untagged == vlan || x.Tagged.Contains(vlan))
                            + d.Ssids.Count(s => s.Vlan == vlan || s.Vlans.Contains(vlan)) + (d.Overlays?.Contains(vlan) == true ? 1 : 0),
            InternetNode i => i.Ports.Count(x => x.Untagged == vlan || x.Tagged.Contains(vlan)),
            ZoneNode z => z.Vlan == vlan ? 1 : 0,
            ItemNode i => (i.Vlan == vlan ? 1 : 0) + (i.Overlays?.Contains(vlan) == true ? 1 : 0),
            AreaNode ar => ar.Vlan == vlan ? 1 : 0,
            _ => 0,
        }) + p.Links.Count(l => l.Vlan == vlan);

    // ------------------------------------------------------------------ apply_commands

    private static ToolOutcome ApplyCommands(JsonObject a, ToolContext ctx)
    {
        if (a["commands"] is not JsonArray list) throw new ArgumentException("commands must be a list of command objects");
        if (list.Count is 0 or > 200) throw new ArgumentException("commands takes 1 to 200 commands");
        var label = Text(a, "label");
        var w = new Work(ctx.Project);
        var ops = new List<string>();
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"Nothing was changed. Command {i + 1}";
            if (list[i] is not JsonObject o) throw new Refused($"{at} is not an object.");
            var op = o["op"] is JsonValue ov && ov.GetValueKind() == JsonValueKind.String ? ov.GetValue<string>() : throw new Refused($"{at} has no op.");
            if (!McpTools.AllowedOps.Contains(op))
                throw new Refused($"{at}: {op} isn't allowed here. {NotHere(op)}The ops are: {string.Join(", ", McpTools.AllowedOps)}.");
            CheckIcons(o, $"{at} ({op})");
            var placing = new[] { o, o["node"] as JsonObject, op == "setNodeProps" ? o["props"] as JsonObject : null }
                .OfType<JsonObject>().SelectMany(x => x.Select(kv => kv.Key)).Where(Placing.Contains).Distinct().ToList();
            if (placing.Count > 0)
                throw new Refused($"{at} ({op}) sets {string.Join(", ", placing)}: the editor places and sizes cards, and the user drags them. Leave {(placing.Count == 1 ? "it" : "them")} out.");
            Command c;
            try { c = ProjectJson.DeserializeCommand(o.ToJsonString()); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
            {
                throw new Refused($"{at} ({op}) can't be read: {e.Message}");
            }
            try { w.Do(c); }
            catch (Refused e) { throw new Refused($"{at} ({op}): {e.Message}"); }
            ops.Add(op);
        }
        // a card added without a position goes where the editor puts new cards
        w.DoAll(AutoPlace.PlaceNew(w.P));
        var summary = $"Ran {ops.Count} command{(ops.Count == 1 ? "" : "s")}: {string.Join(", ", ops)}.";
        return label is not null ? w.Done(summary, N("Assistant: {0}"), label.Length > 80 ? label[..80] + "…" : label)
            : ops.Count == 1 ? w.Done(summary, N("Assistant: run a command"))
            : w.Done(summary, N("Assistant: run {0} commands"), ops.Count.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Properties that place or size a card, or lock it: the editor's and the user's, never a tool's.</summary>
    private static readonly HashSet<string> Placing = ["x", "y", "w", "h", "locked"];

    private static string NotHere(string op) => op switch
    {
        "moveNode" => "place_cards puts cards at a position; arrange lays them all out again. ",
        "setLinkRoute" => "The editor routes links; route_link sets a route by hand. ",
        "moveLinkLabel" => "The editor places link labels, and the user drags them. ",
        "addIcon" => "Icons are fetched by name: put the name into icons. ",
        "batch" => "The call is one step already: list the commands. ",
        _ => "",
    };

    // ------------------------------------------------------------------ undo_last

    private static ToolOutcome UndoLast(ToolContext ctx)
    {
        if (ctx.UndoLabel is not { } label) throw new Refused("There is nothing to undo in the editor.");
        var step = Fill(label, ctx.UndoArgs);
        if (!McpTools.IsAssistantStep(label))
            throw new Refused($"The last step in the editor is “{step}”, the user's own change, not an assistant step. undo_last only takes back assistant steps, so nothing was undone.");
        return new ToolOutcome { Undo = true, Text = $"Undid “{step}”." };
    }

    private static string Fill(string label, IReadOnlyList<string> args)
    {
        try { return args.Count == 0 ? label : string.Format(CultureInfo.InvariantCulture, label, [.. args]); }
        catch (FormatException) { return label; }
    }

    // ------------------------------------------------------------------ the work of one call

    /// <summary>
    /// The commands of one call, each applied to the project as the earlier ones left it. The first refused one ends the call
    /// (<see cref="Refused"/>), so the call changes nothing or all of it.
    /// </summary>
    private sealed class Work(Project start)
    {
        private readonly Project _start = start;
        private readonly List<Command> _cmds = [];
        public Project P { get; private set; } = start;
        public List<string> Created { get; } = [];
        public List<string> Warnings { get; } = [];

        /// <param name="what">What the command is for, before its error ("props").</param>
        public CommandResult Do(Command c, string? what = null)
        {
            var r = c.Apply(P);
            if (!r.Ok) throw new Refused(Explain(P, what is null ? r.Error! : $"{what}: {r.Error}"));
            P = r.Project!;
            _cmds.Add(c);
            Created.AddRange(r.Created);
            return r;
        }

        public void DoAll(IEnumerable<Command> cmds)
        {
            foreach (var c in cmds) Do(c);
        }

        /// <summary>The call's one step: a batch named <paramref name="label"/> (an undo label, "Assistant: …"); or, when the
        /// project would come out the same, no command and a text that says so.</summary>
        public ToolOutcome Done(string summary, string label, params string[] args)
        {
            if (_cmds.Count == 0 || ProjectJson.Serialize(P) == ProjectJson.Serialize(_start))
                return ToolOutcome.Read($"Nothing changed: that is how it is already. ({summary})");
            var batch = new Batch { Commands = [.. _cmds], Name = label, NameArgs = [.. args] };
            return ToolOutcome.Change(batch, summary, [.. Warnings]);
        }
    }

    /// <summary>A command's error, with the networks listed when it names one that doesn't exist.</summary>
    private static string Explain(Project p, string error) =>
        error.Contains("no VLAN '", StringComparison.Ordinal) ? $"{error} ({NetworkList(p)})" : error;

    // ------------------------------------------------------------------ arguments

    /// <summary>Refuses an argument the tool doesn't have (the SDK doesn't check the schema).</summary>
    private static void CheckArgs(string tool, JsonObject args)
    {
        var known = McpTools.Find(tool)!.InputSchema["properties"]!.AsObject();
        foreach (var (k, _) in args)
            if (!known.ContainsKey(k))
                throw new ArgumentException($"there is no argument '{k}'; {tool} takes {(known.Count == 0 ? "none" : string.Join(", ", known.Select(x => x.Key)))}");
    }

    /// <summary>A text argument, trimmed; null when missing, null or empty. A number is taken as its text (VLAN 20).</summary>
    private static string? Text(JsonObject a, string key)
    {
        switch (a[key])
        {
            case null: return null;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                var s = v.GetValue<string>().Trim();
                return s.Length == 0 ? null : s;
            case JsonValue v when v.GetValueKind() == JsonValueKind.Number: return v.ToJsonString();
            default: throw new ArgumentException($"{key} must be a string");
        }
    }

    private static bool? Bool(JsonObject a, string key) => a[key] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        _ => throw new ArgumentException($"{key} must be true or false"),
    };

    /// <summary>The props argument (a copy): properties as in the project file, without the ones a tool never sets, with
    /// icon names checked.</summary>
    private static JsonObject? Props(JsonObject a)
    {
        if (a["props"] is null) return null;
        if (a["props"] is not JsonObject o) throw new ArgumentException("props must be an object of properties, as in the project file");
        foreach (var (k, _) in o)
        {
            var why = k switch
            {
                "id" => "ids are made from the name and never change",
                "kind" => "the kind never changes; add a new node instead",
                "parent" => "move it with move_node",
                "template" => "pass template as an argument of its own",
                _ when Placing.Contains(k) => "the editor places and sizes cards, and the user drags them; leave it out",
                _ => null,
            };
            if (why is not null) throw new Refused($"props.{k}: {why}.");
        }
        CheckIcons(o, "props");
        return (JsonObject)o.DeepClone();
    }

    /// <summary>The node with <paramref name="props"/> merged in (a list replaced whole); refuses properties it doesn't have.</summary>
    private static Node WithProps(Node n, JsonObject? props)
    {
        if (props is not { Count: > 0 }) return n;
        Node merged;
        try { merged = ProjectJson.NodeFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(n), props)); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new Refused($"props can't be read: {e.Message}");
        }
        CheckKnown(props, merged);
        return merged;
    }

    /// <summary>Refuses props the node doesn't have (the project file reader skips unknown names silently).</summary>
    private static void CheckKnown(JsonObject props, Node n)
    {
        var json = ProjectJson.ToJsonObject(n);
        // left out of the JSON when off, and "DHCP" as the ip became dhcp
        bool Known(string key) => json.ContainsKey(key) || (key is "ip" or "dhcp" && n is DeviceNode or ItemNode);
        var unknown = props.Where(kv => kv.Value is not null && !Known(kv.Key)).Select(kv => kv.Key).ToList();
        if (unknown.Count == 0) return;
        var hints = unknown.Select(k => k.ToLowerInvariant() switch
        {
            "network" or "vlans" => "vlan (a network's key)",
            "address" or "ipaddress" or "ip_address" => "ip",
            "hostname" => "name, host or internal",
            "description" or "comment" => "note or notes",
            "icon" => "icons (a list)",
            "type" when n is AreaNode => "place",
            _ => null,
        }).OfType<string>().ToList();
        throw new Refused($"{Cap(A(n))} has no {(unknown.Count == 1 ? "property" : "properties")} {string.Join(", ", unknown)}"
                          + (hints.Count > 0 ? $" (did you mean {string.Join(", ", hints)}?)" : "") + ". The names are the project file's (CLAUDE.md).");
    }

    [GeneratedRegex("^[a-z0-9-]{1,64}$")]
    private static partial Regex IconName();

    /// <summary>Icon names end up in a download URL: dashboard-icons names and glyph-* only (lowercase, digits, dashes).</summary>
    private static void CheckIcons(JsonNode? node, string where)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (k == "icon" && v is JsonValue one && one.GetValueKind() == JsonValueKind.String)
                    {
                        CheckIcon(one.GetValue<string>(), where, empty: true);
                    }
                    else if (k == "icons" && v is JsonArray many)
                    {
                        foreach (var x in many)
                        {
                            if (x is not JsonValue xv || xv.GetValueKind() != JsonValueKind.String) throw new Refused($"{where}: icons is a list of icon names.");
                            CheckIcon(xv.GetValue<string>(), where, empty: false);
                        }
                    }
                    else CheckIcons(v, where);
                }
                break;
            case JsonArray list:
                foreach (var x in list) CheckIcons(x, where);
                break;
        }
    }

    private static void CheckIcon(string name, string where, bool empty)
    {
        if (name.Length == 0 && empty) return;
        if (!IconName().IsMatch(name))
            throw new Refused($"{where}: “{name}” is not an icon name. Icons are dashboard-icons names or glyph-*: lowercase letters, digits and dashes (proxmox, home-assistant-alt, glyph-server).");
    }

    // ------------------------------------------------------------------ names for messages

    private static Node NodeArg(Project p, string id, string arg) => p.Find(id) ?? throw new Refused(NoNode(p, id, arg));

    /// <summary>"There is no node with id 'vault' (connected_to). “vault” is the name of nas: tools take ids.": with the card a
    /// name points to.</summary>
    /// <param name="arg">The argument that named it; null: the id may be a node, a link or a network (remove).</param>
    private static string NoNode(Project p, string id, string? arg)
    {
        var named = p.Nodes.Where(n => n.DisplayName.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
        var hint = named switch
        {
            [var one] => $"“{id}” is the name of {one.Id}: tools take ids.",
            [_, ..] => $"{named.Count} cards are called “{id}”: {string.Join(", ", named.Select(n => n.Id))}.",
            _ when arg is not null && p.FindVlan(id) is { } v => $"{id} is a network ({v.Name}).",
            _ when arg is not null && p.FindLink(id) is not null => $"{id} is a link.",
            _ => "find turns a name, IP or type into an id.",
        };
        return arg is null ? $"There is no node, link or network with id '{id}'. {hint}" : $"There is no node with id '{id}' ({arg}). {hint}";
    }

    private static string NoNetwork(Project p, string id)
    {
        var byName = p.Vlans.FirstOrDefault(v => v.Name.Equals(id, StringComparison.OrdinalIgnoreCase)
                                                 || v.VlanId?.ToString(CultureInfo.InvariantCulture) == id);
        return $"There is no network with key '{id}'" + (byName is null ? "" : $"; {byName.Name} has the key {byName.Id}") + $" ({NetworkList(p)}).";
    }

    private static string NetworkList(Project p) => p.Vlans.Count == 0
        ? "there are no networks yet: add one with set_network"
        : "the networks are " + string.Join(", ", p.Vlans.Select(v => v.Name == v.Id ? v.Id : $"{v.Id} ({v.Name})"));

    private static string NetworkName(Project p, string key) => p.FindVlan(key)?.Name ?? key;

    /// <summary>"vault (nas)": a card's name as the canvas shows it and its id; the id alone when they are the same.</summary>
    private static string Named(Node n) => n.DisplayName is { Length: > 0 } name && name != n.Id ? $"{name} ({n.Id})" : n.Id;

    private static string KindName(Node n) => TemplateSet.BuiltIn.KindName(n);

    private static string A(Node n) => n switch
    {
        InternetNode => "the internet",
        VlanTableNode => "the network table",
        _ => A(n.Kind),
    };

    private static string A(string kind) => kind is "item" or "area" or "internet" ? $"an {kind}" : $"a {kind}";

    /// <summary>Why an item can't go into this item (items hold items one level deep), or null when it can.
    /// <paramref name="n"/>: the item moved there (null: a new one).</summary>
    private static string? OneLevel(Project p, Node into, Node? n)
    {
        if (into is not ItemNode) return null;
        if (into.Parent is { } up && p.Find(up) is ItemNode outer)
            return $"{Named(into)} is inside {Named(outer)}: items hold items one level deep, so put it into {Named(outer)} instead.";
        if (n is not null && Command.HoldsItems(p, n.Id))
            return $"{Named(n)} holds items itself, so it can't go into an item (items hold items one level deep).";
        return null;
    }

    /// <summary>Is <paramref name="n"/> inside the node with this id (at any depth)?</summary>
    private static bool IsInside(Project p, Node n, string id)
    {
        for (var up = n.Parent; up is not null; up = p.Find(up)?.Parent)
            if (up == id) return true;
        return false;
    }

    /// <summary>Where a nested kind goes.</summary>
    private static string Holders(string kind) => kind switch
    {
        "item" => "an item goes into a device, a zone, a group, an item (a VM, one level deep) or a card (a box)",
        "zone" => "a zone goes into a device",
        "group" => "a group goes into a zone",
        _ => $"{A(kind)} is top-level",
    };

    private static string TemplateIds(string kind) => string.Join(", ", TemplateSet.BuiltIn.All.Where(t => t.Kind == kind).Select(t => t.Id));

    /// <summary>"nas › Docker": the containers around a node and the node.</summary>
    private static string PathOf(Project p, Node n)
    {
        var names = new List<string> { Named(n) };
        for (var cur = p.Find(n.Parent ?? ""); cur is not null; cur = p.Find(cur.Parent ?? "")) names.Insert(0, cur.DisplayName);
        return string.Join(" › ", names);
    }
}
