using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.App.Services;

/// <summary>Changes the inventory's cells make that need more than one command (one undo step each).</summary>
public static class InventoryEdits
{
    /// <summary>"New network “DMZ”" in a Network cell: the network is added and the row put on it, in one step.</summary>
    public static Batch? OnNewNetwork(Project p, string nodeId, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var vlan = Template.NewNetwork(p, n => $"Network {n}") with { Id = Ids.Unique(name, p.HasId), Name = name };
        var after = p with { Vlans = p.Vlans.Add(vlan) };
        if (BulkEdit.SetNetwork(after, [nodeId], vlan.Id) is not { } set) return null;
        return new Batch { Commands = [new AddVlan { Vlan = vlan }, .. set.Commands], Name = "Add network" };
    }

    /// <summary>"nas › Docker": the device and zones around a node, then the node, by name.</summary>
    public static string PathOf(Project p, string id)
    {
        var names = new List<string>();
        for (var n = p.Find(id); n is not null; n = n.Parent is { } up ? p.Find(up) : null)
            names.Insert(0, string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName);
        // the node itself is what moved: the path is where it is now
        if (names.Count > 1) names.RemoveAt(names.Count - 1);
        return string.Join(" › ", names);
    }
}
