using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class DeviceListTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private static string Fixture(string name) => File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", name));

    [Theory]
    [InlineData("devices.csv")]
    [InlineData("devices.json")]
    public void Csv_and_json_read_the_same_rows(string file)
    {
        var rows = DeviceList.Parse(Fixture(file));
        Assert.Equal(9, rows.Count);
        var vault = rows[0];
        Assert.Equal(("vault", "10.20.30.6", "SERVERS", "nas"), (vault.Name, vault.Ip, vault.Network, vault.Kind));
        Assert.Equal([("Serial", "2130QWR123")], vault.Extra);
        Assert.Equal("Printer, office", rows[3].Name);   // a quoted comma
        Assert.Equal(("hydra", "lxc"), (rows[5].Parent, rows[5].Kind));
        Assert.Equal("wifi", rows[4].Medium);
    }

    [Theory]
    [InlineData("devices.csv")]
    [InlineData("devices.json")]
    public void Rows_update_matching_cards_and_add_the_rest_in_one_undo_step(string file)
    {
        var h = new History(Example());
        var before = h.Current;
        var r = DeviceList.Plan(before, DeviceList.Parse(Fixture(file)));
        Assert.Equal((1, 5, 2), (r.Updated, r.Added, r.Unchanged));
        Assert.True(h.Dispatch(r.Command!).Ok);
        var p = h.Current;

        // by name: the NAS gets the new address, its MAC and the other column as a field
        var nas = p.Find<DeviceNode>("nas")!;
        Assert.Equal("10.20.30.6", nas.Ip);
        Assert.Equal(["MAC", "Serial"], nas.Fields!.Select(f => f.Name));
        // by IP: "desktop-old" is atlas, which stays as it is; the CT is found by name and stays on hydra
        Assert.Equal("atlas", p.Find<DeviceNode>("desktop")!.Name);
        Assert.Null(p.Nodes.FirstOrDefault(n => n.DisplayName == "desktop-old"));
        Assert.Equal("grp-mon", p.Find("ct-202")!.Parent);

        // new: a device of a kind without a template, a phone on Wi-Fi, a CT on hydra, a Pi on Tailscale
        var printer = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "Printer, office");
        Assert.Equal(("printer", "20", "10.20.20.60"), (printer.Type, printer.Vlan, printer.Ip));
        Assert.NotNull(printer.X);   // placed below the diagram
        var phone = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "phone-anna");
        Assert.Equal("client", phone.Type);
        var wifi = Assert.Single(p.Links, l => l.Kind == LinkKind.Wireless && l.B.Node == phone.Id);
        Assert.Equal(("ap", "Hearthstone", "20"), (wifi.A.Node, wifi.Label, wifi.Vlan));
        var jellyfin = p.Nodes.OfType<ItemNode>().Single(i => i.Name == "jellyfin");
        Assert.Equal(("hydra", "CT", "30"), (jellyfin.Parent, jellyfin.Type, jellyfin.Vlan));
        var zt = Assert.Single(p.Vlans, v => v.Name == "ZeroTier");
        Assert.True(zt.Overlay);
        Assert.Equal([zt.Id], p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "pi-hole").Overlays!);
        Assert.Equal("Hearthstone-Things", p.Links.Single(l => l.Kind == LinkKind.Wireless && p.Find(l.B.Node)!.DisplayName == "cam-garage").Label);

        Assert.Contains(r.Warnings, w => w.Text.StartsWith("Added the network {0}") && w.Args[0] == "ZeroTier");
        Assert.Contains(r.Warnings, w => w.Text == "Row {0} has no name, ip or mac, so it was skipped.");
        Assert.Empty(Problems.Check(p));

        h.Undo();
        Assert.Same(before, h.Current);
    }

    [Fact]
    public void A_row_finds_its_card_by_mac_when_name_and_ip_differ()
    {
        var p = Example();
        p = p.Run(DeviceList.Plan(p, DeviceList.Parse("name,mac\nvault,00:11:32:aa:bb:cc\n")).Command!);
        var r = DeviceList.Plan(p, DeviceList.Parse("name;ip;MAC address\nsynology;10.20.30.9;00-11-32-AA-BB-CC\n"));
        Assert.Equal((1, 0), (r.Updated, r.Added));
        Assert.Equal("10.20.30.9", p.Run(r.Command!).Find<DeviceNode>("nas")!.Ip);
    }

    [Fact]
    public void A_moved_container_follows_its_new_parent_and_a_short_ip_stays_short()
    {
        var p = Example();
        var r = DeviceList.Plan(p, DeviceList.Parse("name,ip,parent\nPlex,10.20.30.210,nas\nEdge,10.20.30.201,\n"));
        var after = p.Run(r.Command!);
        Assert.Equal("nas", after.Find("ct-210")!.Parent);
        Assert.Equal(".201", after.Find<ItemNode>("ct-200")!.Ip);
    }

    [Fact]
    public void Files_that_are_not_device_lists_are_refused_with_a_reason()
    {
        Assert.Contains("name the columns", Assert.Throws<FormatException>(() => DeviceList.Parse("a,b\n1,2\n")).Message);
        Assert.Contains("not a list of devices", Assert.Throws<FormatException>(() => DeviceList.Parse("""{"title": "x"}""")).Message);
        Assert.Contains("quote is not closed", Assert.Throws<FormatException>(() => DeviceList.Parse("name,ip\n\"nas,1.2.3.4\n")).Message);
        Assert.False(DeviceList.Looks("hello"));
        Assert.True(DeviceList.Looks(Fixture("devices.csv")));
    }
}
