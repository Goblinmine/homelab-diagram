using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class BulkEditTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private static readonly string[] Four = ["ct-210", "ct-211", "ct-212", "ct-213"];

    [Fact]
    public void Adding_a_tag_to_four_rows_is_one_undo_step()
    {
        var h = new History(Example());
        var cmd = BulkEdit.AddTags(h.Current, Four, ["media"])!;
        Assert.Equal("Edit selected", cmd.Label);
        Assert.True(h.Dispatch(cmd).Ok);
        Assert.All(Four, id => Assert.Equal(["media"], h.Current.Find(id)!.Tags!));
        h.Undo();
        Assert.All(Four, id => Assert.Null(h.Current.Find(id)!.Tags));
        Assert.False(h.CanUndo);
        // nodes that have it already are left alone; nothing to do = no command
        var tagged = h.Current.Run(cmd);
        Assert.Null(BulkEdit.AddTags(tagged, Four, ["Media"]));
        var removed = tagged.Run(BulkEdit.RemoveTag(tagged, Four, "MEDIA")!);
        Assert.All(Four, id => Assert.Null(removed.Find(id)!.Tags));
    }

    [Fact]
    public void Setting_the_network_keeps_items_on_their_zones_network_without_one_of_their_own()
    {
        var p = Example();
        var moved = p.Run(BulkEdit.SetNetwork(p, ["ct-210", "vm-102", "nas", "networks"], "20")!);
        Assert.Equal("20", moved.Find<ItemNode>("ct-210")!.Vlan);
        Assert.Equal("20", moved.Find<DeviceNode>("nas")!.Vlan);
        // back to the zone's network: the item has none of its own again
        var back = moved.Run(BulkEdit.SetNetwork(moved, ["ct-210"], "30")!);
        Assert.Null(back.Find<ItemNode>("ct-210")!.Vlan);
        Assert.Equal("SERVERS", Inventory.Rows(back).Single(r => r.Id == "ct-210").NetworkName);
    }

    [Fact]
    public void One_field_is_set_on_all_and_an_empty_value_removes_it()
    {
        var p = Example();
        var set = p.Run(BulkEdit.SetField(p, ["nas", "hydra"], "Rack position", "U12")!);
        Assert.Equal("U12", set.Find("nas")!.Fields!.Single(f => f.Name == "Rack position").Value);
        // same name in another case: the field keeps its spelling and place
        var again = set.Run(BulkEdit.SetField(set, ["nas"], "rack position", "U14")!);
        Assert.Equal(("Rack position", "U14"), (again.Find("nas")!.Fields![0].Name, again.Find("nas")!.Fields![0].Value));
        var gone = again.Run(BulkEdit.SetField(again, ["nas", "hydra"], "Rack position", "")!);
        Assert.Null(gone.Find("nas")!.Fields);
        Assert.Null(BulkEdit.SetField(gone, ["nas"], "Rack position", null));
    }

    [Fact]
    public void Overlay_membership_for_several_at_once()
    {
        var p = Example().Run(new AddVlan { Vlan = new Vlan { Id = "ts", Name = "Tailscale", Overlay = true } });
        var joined = p.Run(BulkEdit.SetMember(p, ["nas", "hydra", "ct-213", "apps"], "ts", true)!);
        Assert.Equal(["ts"], joined.Find<DeviceNode>("nas")!.Overlays!);
        Assert.Equal(["ts"], joined.Find<ItemNode>("ct-213")!.Overlays!);
        var left = joined.Run(BulkEdit.SetMember(joined, ["nas", "ct-213"], "ts", false)!);
        Assert.Null(left.Find<DeviceNode>("nas")!.Overlays);
        Assert.Equal(["ts"], left.Find<DeviceNode>("hydra")!.Overlays!);
    }

    [Fact]
    public void Reachable_from_is_set_on_the_items_among_them_in_one_step()
    {
        var h = new History(Example());
        var cmd = BulkEdit.SetExposure(h.Current, ["ct-210", "ct-222", "ct-200", "nas"], "local")!;
        Assert.True(h.Dispatch(cmd).Ok);
        Assert.All(new[] { "ct-210", "ct-222", "ct-200" }, id => Assert.Equal("local", h.Current.Find<ItemNode>(id)!.Exposure));
        Assert.Equal(2, cmd.Commands.Count);   // ct-222 was local already; the NAS has no exposure
        Assert.Null(BulkEdit.SetExposure(h.Current, ["ct-210", "nas"], "local"));
        var cleared = h.Current.Run(BulkEdit.SetExposure(h.Current, ["ct-210", "ct-200"], null)!);
        Assert.Null(cleared.Find<ItemNode>("ct-210")!.Exposure);
        h.Undo();
        Assert.Equal("public", h.Current.Find<ItemNode>("ct-210")!.Exposure);
    }

    [Fact]
    public void A_type_changes_only_the_nodes_it_fits()
    {
        var p = Example();
        var vms = p.Run(BulkEdit.ApplyTemplate(p, ["ct-210", "ct-211", "nas", "apps"], "vm")!);
        Assert.Equal("VM", vms.Find<ItemNode>("ct-210")!.Type);
        Assert.Equal("nas", vms.Find<DeviceNode>("nas")!.Role);
        // already of that type: nothing to do
        Assert.Null(BulkEdit.ApplyTemplate(vms, ["ct-210", "ct-211"], "vm"));
    }
}
