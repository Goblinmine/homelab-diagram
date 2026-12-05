using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>Items hold items one level deep (a TrueNAS VM its pools): nothing of it is lost on save, open, remove and undo.</summary>
public class NestedItemTests
{
    private static Project Lab() => TestData.Small().Run(
        new AddNode { Node = new ItemNode { Id = "truenas", Parent = "srv", Name = "TrueNAS SCALE", Type = "VM", Ref = "133", Columns = 2, Note = "hourly snapshots" } },
        new AddNode { Node = new ItemNode { Id = "tank", Parent = "truenas", Name = "Tank", Type = "POOL", Pool = new PoolInfo { UsedPercent = 48, Vdevs = [new PoolVdev { Layout = "RAIDZ1", Disk = DiskKind.Hdd, Count = 7 }] } } },
        new AddNode { Node = new ItemNode { Id = "fast", Parent = "truenas", Name = "Fast", Type = "POOL" } },
        new AddNode { Node = new DeviceNode { Id = "b2", Role = "cloud", Name = "Backblaze B2", X = 900, Y = 0 } },
        new Connect { Link = new Link { Id = "backup", Kind = LinkKind.Flow, A = new PortRef("tank", null), B = new PortRef("b2", null) } });

    [Fact]
    public void Items_inside_an_item_survive_save_and_open()
    {
        var p = Lab();
        var saved = ProjectJson.Serialize(p);
        var back = ProjectJson.Deserialize(saved);
        Assert.Equal(saved, ProjectJson.Serialize(back));
        Assert.Equal(p.Nodes.Count, back.Nodes.Count);
        Assert.Equal(2, back.Find<ItemNode>("truenas")!.Columns);
        Assert.Equal(["tank", "fast"], back.Children("truenas").Select(n => n.Id));
        Assert.Empty(ProjectValidator.Check(back));
        // the backup flow starts on the pool's box inside the VM's card
        var layout = new LayoutCache().Build(back, new RenderOptions { Editor = true });
        var srv = layout.Nodes["srv"];
        var tank = srv.Abs(srv.Regions.Single(r => r is { Id: "tank", Kind: "item" }).Rect);
        var start = layout.Links.Single(l => l.Link.Id == "backup").Points[0];
        Assert.True(tank.Inflate(1).Contains(start), $"{start} not on {tank}");
    }

    [Fact]
    public void Removing_the_vm_removes_its_pools_and_their_links_and_undo_brings_them_back()
    {
        var h = new History(Lab());
        h.Dispatch(new RemoveNode { Id = "truenas" });
        Assert.Null(h.Current.Find("tank"));
        Assert.Null(h.Current.Find("fast"));
        Assert.DoesNotContain(h.Current.Links, l => l.Id == "backup");
        h.Undo();
        Assert.Equal(ProjectJson.Serialize(Lab()), ProjectJson.Serialize(h.Current));
    }

    [Fact]
    public void Deeper_nesting_from_a_file_is_listed_and_not_lost()
    {
        var p = Lab() with { Nodes = Lab().Nodes.Add(new ItemNode { Id = "ds", Parent = "tank", Name = "photos", Type = "SHARE" }) };
        Assert.Contains(ProjectValidator.Check(p), m => m.Contains("photos") && m.Contains("one level deep"));
        Assert.NotNull(ProjectJson.Deserialize(ProjectJson.Serialize(p)).Find("ds"));
        // the editor doesn't make it: an item that holds items doesn't go into an item either
        Assert.Contains("one level deep", Lab().Fails(new AddNode { Node = new ItemNode { Id = "x", Parent = "tank" } }));
        var two = Lab().Run(new AddNode { Node = new ItemNode { Id = "vm2", Parent = "srv", Name = "vm2" } });
        Assert.Contains("holds items", two.Fails(new ReparentNode { Id = "truenas", Parent = "vm2" }));
    }
}
