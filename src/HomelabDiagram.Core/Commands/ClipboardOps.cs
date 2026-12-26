using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Copied nodes (with everything nested in them) and the links between them.</summary>
public sealed record ClipData
{
    public const string Format = "homelab-diagram/clip";
    public string Kind { get; init; } = Format;
    public ImmutableList<Node> Nodes { get; init; } = [];
    public ImmutableList<Link> Links { get; init; } = [];
    /// <summary>The copied nodes themselves (not their descendants), in order.</summary>
    public ImmutableList<string> Roots { get; init; } = [];
    /// <summary>The link types the copied links use, so a paste into another diagram brings them along.</summary>
    public ImmutableList<LinkType>? LinkTypes { get; init; }
    /// <summary>The port types the copied ports use, likewise.</summary>
    public ImmutableList<CustomPortType>? PortTypes { get; init; }
    /// <summary>The shared SSIDs the copied devices broadcast, likewise.</summary>
    public ImmutableList<SharedSsid>? Ssids { get; init; }
}

/// <summary>Copy / paste / duplicate, expressed as normal commands (so paste is one undo step).</summary>
public static class ClipboardOps
{
    /// <summary>Copy nodes with their descendants. Selected nodes inside other selected nodes are copied once.</summary>
    public static ClipData Copy(Project p, IEnumerable<string> ids)
    {
        var selected = ids.Where(id => p.Find(id) is not null).ToHashSet();
        bool HasSelectedAncestor(Node n)
        {
            for (var cur = n.Parent; cur is not null; cur = p.Find(cur)?.Parent)
                if (selected.Contains(cur)) return true;
            return false;
        }
        var roots = p.Nodes.Where(n => selected.Contains(n.Id) && !HasSelectedAncestor(n)).ToList();
        var all = new HashSet<string>(roots.Select(r => r.Id));
        foreach (var r in roots)
            foreach (var d in p.Descendants(r.Id)) all.Add(d.Id);
        var nodes = p.Nodes.Where(n => all.Contains(n.Id)).ToImmutableList();
        var links = p.Links.Where(c => all.Contains(c.A.Node) && all.Contains(c.B.Node)).ToImmutableList();
        var linkTypes = links.Select(p.TypeOf).OfType<LinkType>().Distinct().ToImmutableList();
        var portTypes = nodes.SelectMany(n => Command.PortsOf(n) ?? []).Select(p.PortTypeOf).OfType<CustomPortType>().Distinct().ToImmutableList();
        var ssids = nodes.OfType<DeviceNode>().SelectMany(d => d.Ssids).Select(s => p.FindSsid(s.Shared)).OfType<SharedSsid>().Distinct().ToImmutableList();
        return new ClipData
        {
            Nodes = nodes,
            Links = links,
            Roots = [.. roots.Select(r => r.Id)],
            LinkTypes = linkTypes.IsEmpty ? null : linkTypes,
            PortTypes = portTypes.IsEmpty ? null : portTypes,
            Ssids = ssids.IsEmpty ? null : ssids,
        };
    }

    /// <summary>
    /// Commands that paste a clip: every node and link gets a new id. Top-level roots move by
    /// <paramref name="offset"/>; nested roots go into <paramref name="target"/> when it can hold them, else into
    /// their original parent (when it still exists). Roots that fit nowhere are skipped.
    /// </summary>
    public static (Batch Command, IReadOnlyList<string> NewRoots) Paste(Project p, ClipData clip, string? target = null, Pt? offset = null)
    {
        var dx = offset?.X ?? 32;
        var dy = offset?.Y ?? 32;
        var taken = new HashSet<string>();
        bool Taken(string id) => p.HasId(id) || taken.Contains(id);
        string NewId(string old)
        {
            var id = Ids.Unique(old, Taken);
            taken.Add(id);
            return id;
        }

        var map = new Dictionary<string, string>();
        foreach (var n in clip.Nodes) map[n.Id] = NewId(n.Id);

        var targetNode = target is null ? null : p.Find(target);
        // items hold items one level deep: a copy that holds items (with what was copied inside it) doesn't go into an item
        bool Fits(Node? into, Node n) => Command.CanHold(p, into, n, holds: clip.Nodes.Any(c => c.Parent == n.Id));
        // an item takes the copy only when it holds items already; pasted with any other chip selected, it goes beside it
        bool Takes(Node into, Node n) => Fits(into, n) && (into is not ItemNode || Command.HoldsItems(p, into.Id));
        var cmds = new List<Command>();
        // the link and port types the copy uses that this diagram lacks (one it has under the same key stays as it is)
        foreach (var t in clip.LinkTypes ?? [])
            if (p.FindLinkType(t.Id) is null && t.Problem() is null) cmds.Add(new AddLinkType { LinkType = t });
        foreach (var t in clip.PortTypes ?? [])
            if (p.FindPortType(t.Id) is null && t.Problem() is null) cmds.Add(new AddPortType { PortType = t });
        // likewise its shared SSIDs; where this diagram has another SSID under the key, the copy keeps its own
        var added = new HashSet<string>();
        foreach (var s in clip.Ssids ?? [])
            if (Ids.IsValid(s.Id) && !string.IsNullOrWhiteSpace(s.Name) && p.FindSsid(s.Id) is null && added.Add(s.Id)) cmds.Add(new AddSsid { Ssid = s });
        Ssid Known(Ssid s) => s.Shared is null || added.Contains(s.Shared) ? s
            : p.FindSsid(s.Shared) is { } here && here.Name == s.Name ? here.OnDevice() : s with { Shared = null };
        var newRoots = new List<string>();
        var skipped = new HashSet<string>();
        var deferred = new List<(string Cluster, ImmutableList<string> Members)>();
        foreach (var n in clip.Nodes)
        {
            Node copy;
            if (clip.Roots.Contains(n.Id))
            {
                string? parent;
                if (n.Parent is null && targetNode is null) parent = null;
                else if (targetNode is not null && Takes(targetNode, n)) parent = targetNode.Id;
                else if (targetNode is not null && targetNode.Parent is { } tp && p.Find(tp) is { } around && Fits(around, n)) parent = tp;
                else if (n.Parent is { } op && p.Find(op) is { } was && Fits(was, n)) parent = op;
                else if (Command.Accepts(null, n.Kind)) parent = null;
                else { skipped.Add(n.Id); continue; }
                copy = n with { Id = map[n.Id], Parent = parent, Locked = false };   // a copy is placed by hand
                if (parent is null) copy = copy with { X = (n.X ?? 0) + dx, Y = (n.Y ?? 0) + dy };
                newRoots.Add(copy.Id);
            }
            else
            {
                if (n.Parent is null || skipped.Contains(n.Parent) || !map.ContainsKey(n.Parent)) { skipped.Add(n.Id); continue; }
                copy = n with { Id = map[n.Id], Parent = map[n.Parent] };
            }
            if (copy is DeviceNode { Ssids.Count: > 0 } sender) copy = sender with { Ssids = [.. sender.Ssids.Select(Known)] };
            // a cluster's nodes: the copies of those copied with it (set once they exist), the same ones otherwise
            if (copy is DeviceNode { Members: { Count: > 0 } members } cluster)
            {
                var copied = members.Where(m => map.ContainsKey(m)).ToList();
                var kept = members.Where(m => !map.ContainsKey(m) && p.Find(m) is not null).ToImmutableList();
                copy = cluster with { Members = kept.IsEmpty ? null : kept };
                if (copied.Count > 0) deferred.Add((copy.Id, members));
            }
            cmds.Add(new AddNode { Node = copy });
        }
        foreach (var (cluster, members) in deferred)
        {
            var now = members.Select(m => map.TryGetValue(m, out var c) && !skipped.Contains(m) ? c : p.Find(m) is not null ? m : null).OfType<string>().ToList();
            var list = now.Count == 0 ? null : new JsonArray([.. now.Select(m => (JsonNode?)JsonValue.Create(m))]);
            cmds.Add(new SetNodeProps { Id = cluster, Props = new JsonObject { ["members"] = list } });
        }
        foreach (var c in clip.Links)
        {
            if (skipped.Contains(c.A.Node) || skipped.Contains(c.B.Node)) continue;
            cmds.Add(new Connect
            {
                Link = c with
                {
                    Id = NewId(c.Id),
                    A = c.A with { Node = map[c.A.Node] },
                    B = c.B with { Node = map[c.B.Node] },
                    Waypoints = [.. c.Waypoints.Select(w => new Pt(w.X + dx, w.Y + dy))],
                },
            });
        }
        return (new Batch { Commands = [.. cmds], Name = "Paste" }, newRoots);
    }

    public static string ToJson(ClipData clip) => JsonSerializer.Serialize(clip, ProjectJsonContext.Default.ClipData);

    /// <summary>Clip from clipboard text, or null when the text is not a clip.</summary>
    public static ClipData? FromJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains(ClipData.Format)) return null;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject raw) return null;
            // a clip from a tab that still runs an older version: its nodes and cables are upgraded like a project file's
            if (raw["nodes"] is JsonArray nodes)
                for (var i = 0; i < nodes.Count; i++)
                    if (nodes[i] is JsonObject n && ProjectMigrations.GuestToItem(n) is var item && !ReferenceEquals(item, n)) nodes[i] = item;
            if (raw["cables"] is JsonArray cables && !raw.ContainsKey("links"))
            {
                raw.Remove("cables");
                raw["links"] = new JsonArray([.. cables.Select(c => c is JsonObject o ? ProjectMigrations.CableToLink((JsonObject)o.DeepClone()) : c?.DeepClone())]);
            }
            var clip = raw.Deserialize(ProjectJsonContext.Default.ClipData);
            return clip?.Kind == ClipData.Format ? clip : null;
        }
        catch (JsonException) { return null; }
    }
}
