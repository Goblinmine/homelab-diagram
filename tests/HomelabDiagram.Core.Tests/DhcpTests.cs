using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class DhcpTests
{
    [Theory]
    [InlineData("DHCP", true, null)]
    [InlineData(" dhcp ", true, null)]
    [InlineData("10.0.0.5 (DHCP)", true, "10.0.0.5")]
    [InlineData("10.0.0.5", false, "10.0.0.5")]
    [InlineData("not DHCP", false, "not DHCP")]
    public void Dhcp_written_as_the_ip_in_a_file_becomes_the_switch(string written, bool on, string? ip)
    {
        var p = new Project { Nodes = [new DeviceNode { Id = "pc", Ip = written }] };
        var pc = ProjectJson.Deserialize(ProjectJson.Serialize(p)).Find<DeviceNode>("pc")!;
        Assert.Equal((on, ip), (pc.Dhcp, pc.Ip));
        // and it is saved that way
        Assert.Equal(pc, ProjectJson.Deserialize(ProjectJson.Serialize(p with { Nodes = [pc] })).Find("pc"));
    }

    [Fact]
    public void Importing_dhcp_keeps_the_address_a_card_has()
    {
        var p = new Project { Nodes = [new DeviceNode { Id = "tv", Name = "tv", Ip = "10.0.0.7" }, new DeviceNode { Id = "nas", Name = "nas", Ip = "10.0.0.8", Dhcp = true }] };
        var r = DeviceList.Plan(p, DeviceList.Parse("name,ip,dhcp\ntv,DHCP,\nnas,10.0.0.9,\nphone,,yes\n"));
        var after = r.Command!.Apply(p).Project!;
        Assert.True(after.Find("tv") is DeviceNode { Ip: "10.0.0.7", Dhcp: true });
        Assert.True(after.Find("nas") is DeviceNode { Ip: "10.0.0.9", Dhcp: true });
        Assert.True(after.Nodes.OfType<DeviceNode>().Single(d => d.Name == "phone") is { Ip: null, Dhcp: true });
    }

    [Fact]
    public void A_container_on_dhcp_shows_no_address_made_from_its_id()
    {
        var p = new Project
        {
            Vlans = [new Vlan { Id = "lan", Name = "LAN", Subnet = "10.0.0.0/24" }],
            Nodes = [new DeviceNode { Id = "pve" }, new ZoneNode { Id = "z", Parent = "pve", Vlan = "lan" }, new ItemNode { Id = "ct", Parent = "z", Type = "CT", Ref = "149" }],
        };
        Assert.Equal("10.0.0.149", Search.FullIp(p, p.Find<ItemNode>("ct")!));
        p = p.Run(new SetNodeProps { Id = "ct", Props = new() { ["ip"] = "DHCP" } });
        Assert.Null(Search.FullIp(p, p.Find<ItemNode>("ct")!));
        Assert.Equal("DHCP", Inventory.Text(Inventory.Rows(p).Single(r => r.Id == "ct"), "ip"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(".49", true)]
    [InlineData("10.0.0.5:8123, 10.0.0.6/24", true)]
    [InlineData("fd00::5", true)]
    [InlineData("ask Bob", false)]
    public void The_ip_hint_leaves_real_addresses_alone(string? text, bool fine) => Assert.Equal(fine, Networks.LooksLikeAddress(text));
}
