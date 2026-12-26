using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// The project's SSIDs (<see cref="Project.Ssids"/>) and the devices that broadcast them. Every SSID is in the project's list; a
/// device keeps a copy of what it broadcasts. <see cref="Sync"/>, on open and after every command, keeps it that way.
/// </summary>
public static class ProjectSsids
{
    /// <summary>
    /// Every device's SSIDs as the project defines them. An entry whose key the project doesn't have (an older file, an import,
    /// a paste from another diagram) joins the project's SSID with that name and network, or adds it. The same project when there
    /// is nothing to do; an entry with neither a known key nor a name stays, for Problems to list.
    /// </summary>
    public static Project Sync(Project p)
    {
        bool Settled(Ssid s) => p.FindSsid(s.Id) is { } def ? def.SameAs(s) : string.IsNullOrWhiteSpace(s.Name);
        if (p.Nodes.All(n => n is not DeviceNode d || d.Ssids.All(Settled))) return p;
        var defs = p.Ssids;
        ProjectSsid? Definition(Ssid s)
        {
            if (defs.Find(x => x.Id == s.Id) is { } known) return known;
            if (string.IsNullOrWhiteSpace(s.Name)) return null;
            if (defs.Find(x => x.Is(s)) is { } same)
            {
                if (same.RedactedName is not null || s.RedactedName is null) return same;
                var named = same with { RedactedName = s.RedactedName };
                defs = defs.Replace(same, named);
                return named;
            }
            var def = new ProjectSsid
            {
                Id = NewId(defs, s.Name),
                Name = s.Name,
                RedactedName = s.RedactedName,
                Vlan = s.Vlan,
                Vlans = s.Vlans,
            };
            defs = defs.Add(def);
            return def;
        }
        // first the list, then the devices: a redacted name found on a later device goes to all of them
        var keys = p.Nodes.OfType<DeviceNode>().ToDictionary(d => d.Id, d => d.Ssids.Select(s => Definition(s)?.Id).ToList());
        Node Follow(Node n)
        {
            if (n is not DeviceNode d || d.Ssids.IsEmpty) return n;
            var seen = new HashSet<string>();
            var list = d.Ssids.Select((s, i) => keys[d.Id][i] is { } key ? seen.Add(key) ? defs.Find(x => x.Id == key)!.OnDevice() : null : s)
                .OfType<Ssid>().ToImmutableList();
            return list.SequenceEqual(d.Ssids) ? d : d with { Ssids = list };
        }
        return p with { Ssids = defs, Nodes = [.. p.Nodes.Select(Follow)] };
    }

    /// <summary>The devices that broadcast an SSID.</summary>
    public static IEnumerable<DeviceNode> Senders(Project p, string id) =>
        p.Nodes.OfType<DeviceNode>().Where(d => d.Ssids.Any(s => s.Id == id));

    /// <summary>A key for a new SSID.</summary>
    public static string NewId(IReadOnlyList<ProjectSsid> taken, string name) => Ids.Unique(name, id => taken.Any(s => s.Id == id));

    /// <summary><paramref name="d"/>'s SSIDs with one switched on or off, in the project's order.</summary>
    public static ImmutableList<Ssid> Toggle(Project p, DeviceNode d, ProjectSsid ssid, bool on)
    {
        var list = d.Ssids.Where(s => s.Id != ssid.Id).ToList();
        if (on) list.Add(ssid.OnDevice());
        return [.. list.OrderBy(s => p.Ssids.FindIndex(x => x.Id == s.Id) is var i and >= 0 ? i : int.MaxValue)];
    }
}

/// <summary>Adds an SSID to the project (<see cref="Project.Ssids"/>).</summary>
public sealed record AddSsid : Command
{
    public required ProjectSsid Ssid { get; init; }
    protected override string Describe() => "Add SSID";

    protected override CommandResult Run(Project p)
    {
        if (!Ids.IsValid(Ssid.Id)) throw Misuse($"invalid SSID key '{Ssid.Id}'");
        if (p.FindSsid(Ssid.Id) is not null) throw Misuse($"SSID '{Ssid.Id}' exists");
        Check(p, Ssid);
        return CommandResult.Success(p with { Ssids = p.Ssids.Add(Ssid) }, Ssid.Id);
    }

    internal static void Check(Project p, ProjectSsid s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) throw Err("an SSID needs a name");
        CheckVlanRefs(p, s.Vlans.Prepend(s.Vlan));
    }
}

/// <summary>
/// Changes an SSID; the devices that broadcast it follow, and so do their Wi-Fi links labelled with its old name
/// (label, and the network when it was the SSID's). Its key stays.
/// </summary>
public sealed record SetSsid : Command
{
    public required string Id { get; init; }
    /// <summary>name, redactedName, vlan, vlans (JSON names).</summary>
    public required JsonObject Props { get; init; }
    protected override string Describe() => "Edit SSID";

    protected override CommandResult Run(Project p)
    {
        var s = p.FindSsid(Id) ?? throw Err("no SSID '{0}'", Id);
        if (Props.ContainsKey("id")) throw Misuse("an SSID's key can't be changed");
        var updated = ProjectJson.SsidFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(s), Props));
        AddSsid.Check(p, updated);
        var senders = ProjectSsids.Senders(p, Id).Select(d => d.Id).ToHashSet();
        Link Follow(Link l) => l.Kind == LinkKind.Wireless && l.Label == s.Name && (senders.Contains(l.A.Node) || senders.Contains(l.B.Node))
            ? l with { Label = updated.Name, Vlan = l.Vlan == s.Vlan ? updated.Vlan : l.Vlan }
            : l;
        var links = s.Name == updated.Name && s.Vlan == updated.Vlan ? p.Links : [.. p.Links.Select(Follow)];
        return CommandResult.Success(p with { Ssids = p.Ssids.Replace(s, updated), Links = links });
    }
}

/// <summary>Removes an SSID, also from the devices that broadcast it. Their Wi-Fi links stay.</summary>
public sealed record RemoveSsid : Command
{
    public required string Id { get; init; }
    protected override string Describe() => "Delete SSID";

    protected override CommandResult Run(Project p)
    {
        var s = p.FindSsid(Id) ?? throw Err("no SSID '{0}'", Id);
        return CommandResult.Success(p with
        {
            Ssids = p.Ssids.Remove(s),
            Nodes = [.. p.Nodes.Select(n => n is DeviceNode d && d.Ssids.Any(x => x.Id == Id)
                ? d with { Ssids = d.Ssids.RemoveAll(x => x.Id == Id) }
                : n)],
        });
    }
}
