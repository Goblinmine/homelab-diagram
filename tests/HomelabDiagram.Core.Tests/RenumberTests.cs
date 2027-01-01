using System.Net;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>Renumbering a network rewrites many addresses at once: only the ones in that network move, and one undo restores all.</summary>
public class RenumberTests
{
    private static Project Lab(string lanSubnet) => new Project
    {
        Vlans =
        [
            new Vlan { Id = "lan", Name = "LAN", Subnet = lanSubnet },
            new Vlan { Id = "site2", Name = "Parents", Subnet = "192.168.1.0/24" },
        ],
    }.Run(
        new AddNode { Node = new DeviceNode { Id = "fw", Name = "fw", Vlan = "lan", Ip = "192.168.1.1" } },
        new AddNode { Node = new DeviceNode { Id = "nas", Name = "nas", Vlan = "lan", Ip = "192.168.1.5:5001" } },
        new AddNode { Node = new DeviceNode { Id = "phone", Name = "phone", Ip = "192.168.1.77" } },
        new AddNode { Node = new DeviceNode { Id = "vps", Name = "vps", Ip = "203.0.113.7" } },
        new AddNode { Node = new DeviceNode { Id = "printer", Name = "printer", Vlan = "lan", Ip = "DHCP" } },
        new AddNode { Node = new DeviceNode { Id = "other-fw", Name = "parents", Vlan = "site2", Ip = "192.168.1.1" } },
        new AddNode { Node = new DeviceNode { Id = "pve", Name = "pve", Trunk = true, Ip = "192.168.1.10" } },
        new AddNode { Node = new ZoneNode { Id = "z", Parent = "pve", Name = "LAN", Vlan = "lan" } },
        new AddNode { Node = new ItemNode { Id = "ct-short", Parent = "z", Name = "dns", Type = "CT", Ip = ".49" } },
        new AddNode { Node = new ItemNode { Id = "ct-full", Parent = "z", Name = "web", Type = "CT", Ip = "192.168.1.50" } },
        new AddNode { Node = new ItemNode { Id = "app", Parent = "nas", Name = "app", Type = "DOCKER", Ip = "172.17.0.2" } });

    private static string? Ip(Project p, string id) => p.Find(id) switch { DeviceNode d => d.Ip, ItemNode i => i.Ip, _ => null };

    [Fact]
    public void Renumbering_moves_the_networks_addresses_and_one_undo_restores_them()
    {
        var before = Lab("192.168.1.0/24");
        var batch = Networks.Renumber(before, "lan", IPAddress.Parse("10.0.1.0"));
        Assert.NotNull(batch);
        var h = new History(before);
        Assert.True(h.Dispatch(batch).Ok);
        var p = h.Current;

        Assert.Equal("10.0.1.0/24", p.FindVlan("lan")!.Subnet);
        // full addresses inside the subnet move, host part and port kept; one without a network moves too
        Assert.Equal("10.0.1.1", Ip(p, "fw"));
        Assert.Equal("10.0.1.5:5001", Ip(p, "nas"));
        Assert.Equal("10.0.1.77", Ip(p, "phone"));
        Assert.Equal("10.0.1.10", Ip(p, "pve"));
        Assert.Equal("10.0.1.50", Ip(p, "ct-full"));
        // a short address stays short and follows the subnet
        Assert.Equal(".49", Ip(p, "ct-short"));
        Assert.Equal("10.0.1.49", Search.FullIp(p, (ItemNode)p.Find("ct-short")!));
        // outside the subnet, not an address, or on another network with the same subnet: left alone
        Assert.Equal("203.0.113.7", Ip(p, "vps"));
        Assert.True(p.Find("printer") is DeviceNode { Ip: null, Dhcp: true });
        Assert.Equal("172.17.0.2", Ip(p, "app"));
        Assert.Equal("192.168.1.1", Ip(p, "other-fw"));
        Assert.Equal("192.168.1.0/24", p.FindVlan("site2")!.Subnet);
        Assert.Empty(Problems.Check(p));

        h.Undo();
        Assert.Same(before, h.Current);
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void A_22_keeps_the_bits_of_its_third_number_and_the_host_bits()
    {
        var before = Lab("192.168.0.0/22").Run(new AddNode { Node = new DeviceNode { Id = "nvr", Name = "nvr", Vlan = "lan", Ip = "192.168.3.200" } });
        // the IP field splits a /22 after two numbers; a new network part keeps the third number's network bits
        var split = Networks.SplitFor("192.168.0.0/22")!;
        Assert.Equal(("192.168.", "3.200"), split.Parts("192.168.3.200"));
        var to = split.NetworkWith(split.ParsePart("10.20.")!);
        Assert.Equal(IPAddress.Parse("10.20.0.0"), to);

        var p = before.Run(Networks.Renumber(before, "lan", to)!);
        Assert.Equal("10.20.0.0/22", p.FindVlan("lan")!.Subnet);
        Assert.Equal("10.20.3.200", Ip(p, "nvr"));
        Assert.Equal("10.20.1.1", Ip(p, "fw"));
        // 192.168.1.1 of the other network with 192.168.1.0/24 stays: that subnet holds it too
        Assert.Equal("192.168.1.1", Ip(p, "other-fw"));
    }

    [Fact]
    public void A_short_address_inside_a_nested_item_counts_for_the_holders_network()
    {
        // the app's short address is completed from the VM's network, not the zone's around the VM
        var p = new Project
        {
            Vlans =
            [
                new Vlan { Id = "lan", Name = "LAN", Subnet = "192.168.1.0/24" },
                new Vlan { Id = "vmnet", Name = "VMs", Subnet = "10.0.5.0/24" },
            ],
        }.Run(
            new AddNode { Node = new DeviceNode { Id = "pve", Name = "pve", Vlan = "lan" } },
            new AddNode { Node = new ZoneNode { Id = "z", Parent = "pve", Name = "LAN", Vlan = "lan" } },
            new AddNode { Node = new ItemNode { Id = "vm", Parent = "z", Name = "vm", Type = "VM", Vlan = "vmnet" } },
            new AddNode { Node = new ItemNode { Id = "app", Parent = "vm", Name = "app", Type = "APP", Ip = ".49" } });

        Assert.Equal("10.0.5.49", Search.FullIp(p, (ItemNode)p.Find("app")!));
        Assert.Equal(1, Networks.AddressCount(p, "vmnet"));
        Assert.Equal(0, Networks.AddressCount(p, "lan"));
    }
}
