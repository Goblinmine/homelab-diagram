using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Zones in a device: which one an item goes into, what a new one is called, the column a chip goes to, and "Put in a zone"
/// (an item drawn as a wide card in its device becomes a chip). Shared by the palette, the panels, the device-list import
/// and the assistant's tools.
/// </summary>
public static class Zones
{
    /// <summary>
    /// The zone of a device an item of this type goes into: the one holding most items of that type already, else one named
    /// like the type ("Docker", "Storage" for a pool, "VMs", "Containers"); null when there is none (the item goes directly
    /// into the device: a wide card).
    /// </summary>
    public static ZoneNode? For(Project p, DeviceNode d, string itemType)
    {
        var zones = p.Children(d.Id).OfType<ZoneNode>().ToList();
        if (zones.Count == 0) return null;
        var byItems = zones
            .Select(z => (Zone: z, Count: p.Descendants(z.Id).OfType<ItemNode>().Count(i => i.Type.Equals(itemType, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Count > 0).OrderByDescending(x => x.Count).FirstOrDefault().Zone;
        if (byItems is not null) return byItems;
        var words = Words(itemType);
        static IEnumerable<string> WordsOf(string s) => s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(w => w.Split(['-', '_', '/', '·'], StringSplitOptions.RemoveEmptyEntries));
        return zones.FirstOrDefault(z => WordsOf(z.Name).Any(w => words.Any(w.StartsWith)));
    }

    /// <summary>Words a zone's name may start with for an item type ("Docker", "Storage" for pools, "VMs", "Containers").</summary>
    private static string[] Words(string type) => type.Trim().ToUpperInvariant() switch
    {
        "DOCKER" => ["docker"],
        "CT" => ["ct", "lxc", "container"],
        "VM" => ["vm", "virtual"],
        "APP" => ["app"],
        "POD" => ["pod", "k8s", "kubernetes"],
        "POOL" or "SHARE" => ["storage", "pool", "share"],
        var other => [other.ToLowerInvariant()],
    };

    /// <summary>
    /// The name for a new zone in a device, from what it runs: "Docker" (a NAS, a Pi, a router), "Containers" (a server),
    /// "Pods" (a k3s cluster), "DMZ" on a firewall or ISP box; on a NAS that has that zone already, "Storage"; else "Zone".
    /// Diagram content in English, as every new card's name: the user types over it.
    /// </summary>
    public static string NameFor(Project p, string deviceId)
    {
        var d = p.Find<DeviceNode>(deviceId);
        var taken = p.Children(deviceId).OfType<ZoneNode>().Select(z => z.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] names = d is { Role: "firewall" or "isp" } ? ["DMZ"]
            : [TemplateSet.BuiltIn.ContainerFor(p, deviceId).Id switch { "ct" => "Containers", "pod" => "Pods", _ => "Docker" },
               .. d is { Role: "nas" } ? new[] { "Storage" } : []];
        return names.FirstOrDefault(n => !taken.Contains(n)) ?? "Zone";
    }

    /// <summary>The column of a zone with the fewest groups and chips (the first of those), so a zone fills evenly.</summary>
    public static int FreeColumn(Project p, ZoneNode z, string? except = null)
    {
        var cols = Math.Max(1, z.Columns);
        var counts = new int[cols];
        foreach (var c in p.Children(z.Id).Where(c => c.Id != except))
            counts[Math.Clamp(c switch { ItemNode i => i.Column, GroupNode g => g.Column, _ => 0 }, 0, cols - 1)]++;
        return Array.IndexOf(counts, counts.Min());
    }

    /// <summary>
    /// "Put in a zone": an item directly in a device (drawn as a wide card) moves into the device's zone for its type, or into
    /// a new zone where the card was, named after what the device runs; in the zone's emptiest column, as a chip. One undo
    /// step. Null when the item isn't directly in a device.
    /// </summary>
    public static Batch? PutIn(Project p, ItemNode item)
    {
        if (item.Parent is null || p.Find(item.Parent) is not DeviceNode d) return null;
        var cmds = new List<Command>();
        string zoneId;
        var column = 0;
        if (For(p, d, item.Type) is { } zone)
        {
            zoneId = zone.Id;
            column = FreeColumn(p, zone, item.Id);
        }
        else
        {
            var name = NameFor(p, d.Id);
            zoneId = Ids.NewNodeId(p, $"{d.Id}-{name}");
            var at = p.Children(d.Id).ToList().FindIndex(n => n.Id == item.Id);
            cmds.Add(new AddNode { Node = new ZoneNode { Id = zoneId, Parent = d.Id, Name = name, Columns = 2 }, Index = at });
        }
        cmds.Add(new ReparentNode { Id = item.Id, Parent = zoneId });
        if (item.Column != column) cmds.Add(new SetNodeProps { Id = item.Id, Props = new JsonObject { ["column"] = column } });
        return new Batch { Name = "Put in a zone", Commands = [.. cmds] };
    }
}
