using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// SSIDs defined once for the project (<see cref="Project.Ssids"/>) and broadcast by several devices. A device keeps a copy of
/// what it broadcasts; <see cref="Sync"/>, after every command and on open, keeps the copies equal to the definition.
/// </summary>
public static class SharedSsids
{
    /// <summary>Every device's shared SSIDs as the project defines them. The same project when nothing differs; an entry whose
    /// key the project doesn't define stays as it is.</summary>
    public static Project Sync(Project p)
    {
        if (p.Ssids.IsEmpty) return p;
        bool Stale(Ssid s) => p.FindSsid(s.Shared) is { } def && !def.SameAs(s);
        if (!p.Nodes.Any(n => n is DeviceNode d && d.Ssids.Any(Stale))) return p;
        return p with
        {
            Nodes = [.. p.Nodes.Select(n => n is DeviceNode d && d.Ssids.Any(Stale)
                ? d with { Ssids = [.. d.Ssids.Select(s => Stale(s) ? p.FindSsid(s.Shared)!.OnDevice() : s)] }
                : n)],
        };
    }

    /// <summary>The devices that broadcast a shared SSID.</summary>
    public static IEnumerable<DeviceNode> Senders(Project p, string id) =>
        p.Nodes.OfType<DeviceNode>().Where(d => d.Ssids.Any(s => s.Shared == id));

    /// <summary>A new key for a shared SSID.</summary>
    public static string NewId(Project p, string name) => Ids.Unique(name, id => p.FindSsid(id) is not null);

    /// <summary>
    /// <paramref name="d"/>'s SSIDs with a shared one switched on or off: shared ones first, in the project's order, then its own.
    /// Switched on, it takes the place of the device's own SSID of that name.
    /// </summary>
    public static ImmutableList<Ssid> Toggle(Project p, DeviceNode d, SharedSsid ssid, bool on)
    {
        var rest = d.Ssids.Where(s => s.Shared != ssid.Id && !(on && s.Shared is null && s.Name == ssid.Name)).ToList();
        if (on) rest.Add(ssid.OnDevice());
        return [.. rest.OrderBy(s => p.Ssids.FindIndex(x => x.Id == s.Shared) is var i and >= 0 ? i : int.MaxValue)];
    }

    /// <summary>
    /// Makes a device's own SSID a shared one. Other devices' own SSIDs with the same name and networks become it too.
    /// One undo step; null when there is no such own SSID.
    /// </summary>
    public static Batch? Share(Project p, string device, int index)
    {
        if (p.Find<DeviceNode>(device) is not { } from || index < 0 || index >= from.Ssids.Count) return null;
        var own = from.Ssids[index];
        if (own.Shared is not null) return null;
        bool Same(Ssid s) => s.Shared is null && s.Name == own.Name && s.Vlan == own.Vlan && s.Vlans.SequenceEqual(own.Vlans);
        var with = p.Nodes.OfType<DeviceNode>().Where(d => d.Ssids.Any(Same)).ToList();
        var def = new SharedSsid
        {
            Id = NewId(p, own.Name),
            Name = own.Name,
            RedactedName = own.RedactedName ?? with.SelectMany(d => d.Ssids).Where(Same).Select(s => s.RedactedName).FirstOrDefault(r => r is not null),
            Vlan = own.Vlan,
            Vlans = own.Vlans,
        };
        var cmds = ImmutableList.CreateBuilder<Command>();
        cmds.Add(new AddSsid { Ssid = def });
        foreach (var d in with)
        {
            // one entry, where the first one was
            var at = d.Ssids.FindIndex(Same);
            var list = d.Ssids.SetItem(at, def.OnDevice()).Where((s, i) => i == at || !Same(s)).ToImmutableList();
            if (Edits.Node(d, d with { Ssids = list }) is { } cmd) cmds.Add(cmd);
        }
        return new Batch { Commands = cmds.ToImmutable(), Name = "Share SSID" };
    }
}

/// <summary>Adds an SSID to the project (<see cref="Project.Ssids"/>).</summary>
public sealed record AddSsid : Command
{
    public required SharedSsid Ssid { get; init; }
    protected override string Describe() => "Add SSID";

    protected override CommandResult Run(Project p)
    {
        if (!Ids.IsValid(Ssid.Id)) throw Misuse($"invalid SSID key '{Ssid.Id}'");
        if (p.FindSsid(Ssid.Id) is not null) throw Misuse($"SSID '{Ssid.Id}' exists");
        Check(p, Ssid);
        return CommandResult.Success(p with { Ssids = p.Ssids.Add(Ssid) }, Ssid.Id);
    }

    internal static void Check(Project p, SharedSsid s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) throw Err("an SSID needs a name");
        CheckVlanRefs(p, s.Vlans.Prepend(s.Vlan));
    }
}

/// <summary>
/// Changes a shared SSID; the devices that broadcast it follow, and so do their Wi-Fi links labelled with its old name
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
        var s = p.FindSsid(Id) ?? throw Err("no shared SSID '{0}'", Id);
        if (Props.ContainsKey("id")) throw Misuse("an SSID's key can't be changed");
        var updated = ProjectJson.SsidFromJson(ProjectJson.Merge(ProjectJson.ToJsonObject(s), Props));
        AddSsid.Check(p, updated);
        var senders = SharedSsids.Senders(p, Id).Select(d => d.Id).ToHashSet();
        Link Follow(Link l) => l.Kind == LinkKind.Wireless && l.Label == s.Name && (senders.Contains(l.A.Node) || senders.Contains(l.B.Node))
            ? l with { Label = updated.Name, Vlan = l.Vlan == s.Vlan ? updated.Vlan : l.Vlan }
            : l;
        var links = s.Name == updated.Name && s.Vlan == updated.Vlan ? p.Links : [.. p.Links.Select(Follow)];
        return CommandResult.Success(p with { Ssids = p.Ssids.Replace(s, updated), Links = links });
    }
}

/// <summary>Removes a shared SSID, also from the devices that broadcast it. Their Wi-Fi links stay.</summary>
public sealed record RemoveSsid : Command
{
    public required string Id { get; init; }
    protected override string Describe() => "Delete SSID";

    protected override CommandResult Run(Project p)
    {
        var s = p.FindSsid(Id) ?? throw Err("no shared SSID '{0}'", Id);
        return CommandResult.Success(p with
        {
            Ssids = p.Ssids.Remove(s),
            Nodes = [.. p.Nodes.Select(n => n is DeviceNode d && d.Ssids.Any(x => x.Shared == Id)
                ? d with { Ssids = d.Ssids.RemoveAll(x => x.Shared == Id) }
                : n)],
        });
    }
}
