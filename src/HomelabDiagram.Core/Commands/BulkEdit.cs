using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Changes to several selected nodes at once (Edit selected… in the inventory and on the canvas): network, overlay
/// membership, Reachable from, tags, one field, type. Each returns one <see cref="Batch"/> of <see cref="SetNodeProps"/> or
/// <see cref="ApplyTemplate"/> commands, so it is one undo step; null when nothing would change. Nodes a change doesn't apply
/// to (a type for a zone, a network for a panel) are left alone.
/// </summary>
public static class BulkEdit
{
    /// <summary>Has a network of its own: a device, an item, a zone or an area.</summary>
    public static bool HasNetwork(Node n) => n is DeviceNode or ItemNode or ZoneNode or AreaNode;

    /// <summary>Has a type to change with a template: a device, an item or an area (a place).</summary>
    public static bool HasType(Node n) => n is DeviceNode or ItemNode or AreaNode;

    /// <summary>Can join an overlay network: a device or an item.</summary>
    public static bool CanJoin(Node n) => n is DeviceNode or ItemNode;

    private static IEnumerable<Node> Nodes(Project p, IEnumerable<string> ids) =>
        ids.Distinct().Select(p.Find).OfType<Node>();

    private static Batch? OneStep(IEnumerable<Command?> commands)
    {
        var list = commands.OfType<Command>().ToImmutableList();
        return list.IsEmpty ? null : new Batch { Commands = list, Name = "Edit selected" };
    }

    /// <summary>
    /// Puts every node that has a network on <paramref name="vlan"/> (null = none). An item whose zone (or device) is on that
    /// network already keeps no network of its own, so it follows its zone, as the file format asks.
    /// </summary>
    public static Batch? SetNetwork(Project p, IEnumerable<string> ids, string? vlan) =>
        OneStep(Nodes(p, ids).Where(HasNetwork).Select(n => Edits.Node(n, n switch
        {
            DeviceNode d => d with { Vlan = vlan },
            ItemNode i => i with { Vlan = vlan is not null && Search.NetworkOf(p, i with { Vlan = null }) == vlan ? null : vlan },
            ZoneNode z => z with { Vlan = vlan },
            AreaNode a => a with { Vlan = vlan },
            _ => n,
        })));

    /// <summary>Adds the tags each node doesn't have yet (case-insensitive, so "Media" and "media" stay one tag).</summary>
    public static Batch? AddTags(Project p, IEnumerable<string> ids, IEnumerable<string> tags)
    {
        var add = tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return OneStep(Nodes(p, ids).Select(n =>
        {
            var own = n.Tags ?? [];
            var missing = add.Where(t => !own.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
            return missing.Count == 0 ? null : SetTags(n, own.AddRange(missing));
        }));
    }

    /// <summary>A patch of the tags alone (no diff of the whole node: quick for many rows at once).</summary>
    private static SetNodeProps SetTags(Node n, IEnumerable<string>? tags) => new()
    {
        Id = n.Id,
        Props = new JsonObject { ["tags"] = tags is null ? null : new JsonArray([.. tags.Select(t => (JsonNode)JsonValue.Create(t))]) },
    };

    /// <summary>Removes a tag (any case) from every node that has it.</summary>
    public static Batch? RemoveTag(Project p, IEnumerable<string> ids, string tag) =>
        OneStep(Nodes(p, ids).Where(n => n.Tags?.Contains(tag, StringComparer.OrdinalIgnoreCase) == true).Select(n =>
        {
            var rest = n.Tags!.RemoveAll(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
            return SetTags(n, rest.IsEmpty ? null : rest);
        }));

    /// <summary>
    /// Sets the field <paramref name="name"/> to <paramref name="value"/> on every node (an existing field of that name, any
    /// case, keeps its place and "show on card"); an empty value removes the field. Nodes that already have the most fields
    /// get no new one.
    /// </summary>
    public static Batch? SetField(Project p, IEnumerable<string> ids, string name, string? value)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var v = value?.Trim() ?? "";
        return OneStep(Nodes(p, ids).Select(n =>
        {
            var fields = n.Fields ?? [];
            var at = fields.FindIndex(f => f.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
            ImmutableList<NodeField> after;
            if (v.Length == 0)
            {
                if (at < 0) return null;
                after = fields.RemoveAt(at);
            }
            else if (at >= 0) after = fields.SetItem(at, fields[at] with { Value = v });
            else if (fields.Count >= Command.MaxFields) return null;
            else after = fields.Add(new NodeField { Name = name, Value = v });
            return Edits.Node(n, n with { Fields = after.IsEmpty ? null : after });
        }));
    }

    /// <summary>Has Reachable from (exposure): an item.</summary>
    public static bool HasExposure(Node n) => n is ItemNode;

    /// <summary>Sets Reachable from on every item: "public" (from the internet), "local" (LAN / VPN only) or null (not set).</summary>
    public static Batch? SetExposure(Project p, IEnumerable<string> ids, string? exposure) =>
        OneStep(Nodes(p, ids).OfType<ItemNode>().Where(i => i.Exposure != exposure).Select(i => new SetNodeProps
        {
            Id = i.Id,
            Props = new JsonObject { ["exposure"] = exposure },
        }));

    /// <summary>Makes every device and item a member of the overlay network, or takes them out of it.</summary>
    public static Batch? SetMember(Project p, IEnumerable<string> ids, string overlay, bool member)
    {
        var order = p.Vlans.Where(v => v.Overlay).Select(v => v.Id).ToList();
        ImmutableList<string>? With(ImmutableList<string>? own)
        {
            var set = (own ?? []).Where(o => o != overlay).ToList();
            if (member) set.Add(overlay);
            // in the networks' order, as the panel keeps them
            var sorted = set.OrderBy(o => order.IndexOf(o) is var i and >= 0 ? i : int.MaxValue).ToImmutableList();
            return sorted.IsEmpty ? null : sorted;
        }
        return OneStep(Nodes(p, ids).Where(CanJoin).Where(n => n.OverlayIds.Contains(overlay) != member).Select(n => Edits.Node(n, n switch
        {
            DeviceNode d => d with { Overlays = With(d.Overlays) },
            ItemNode i => i with { Overlays = With(i.Overlays) },
            _ => n,
        })));
    }

    /// <summary>Changes every device, item or area the template fits (devices for a device template, items for an item template, areas for a place).</summary>
    public static Batch? ApplyTemplate(Project p, IEnumerable<string> ids, string template)
    {
        if (Templates.TemplateSet.BuiltIn.Find(template) is not { } t) return null;
        return OneStep(Nodes(p, ids).Where(HasType).Select(n => t.Apply(n) is { } after && after != n
            ? new ApplyTemplate { Id = n.Id, Template = template }
            : null));
    }
}
