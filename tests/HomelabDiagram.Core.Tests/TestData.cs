using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

static class TestData
{
    public static Project Small()
    {
        var p = new Project
        {
            Meta = new Meta { Title = "Test", Domain = "example.com" },
            Vlans =
            [
                new Vlan { Id = "10", Tag = "VLAN 10", Name = "LAN", Color = "#58a6ff" },
                new Vlan { Id = "20", Tag = "VLAN 20", Name = "DMZ", Color = "#f0883e" },
            ],
        };
        return p.Run(
            new AddNode
            {
                Node = new DeviceNode
                {
                    Id = "sw",
                    Role = "switch",
                    Name = "Switch",
                    ShowPortRow = true,
                    X = 0,
                    Y = 0,
                    Ports = [new Port { Id = "p1", Label = "1", Tagged = ["10", "20"] }, new Port { Id = "p2", Label = "2", Untagged = "10" }]
                }
            },
            new AddNode { Node = new DeviceNode { Id = "pc", Name = "PC", Vlan = "10", X = 0, Y = 300, Ports = [new Port { Id = "eth0", Untagged = "10" }] } },
            new AddNode { Node = new DeviceNode { Id = "srv", Role = "server", Name = "Server", Trunk = true, X = 500, Y = 300, Ports = [new Port { Id = "eth0", Tagged = ["10", "20"] }] } },
            new AddNode { Node = new ZoneNode { Id = "dmz", Parent = "srv", Name = "DMZ", Vlan = "20" } },
            new AddNode { Node = new GroupNode { Id = "g1", Parent = "dmz", Name = "Web" } },
            new AddNode { Node = new ItemNode { Id = "ct1", Parent = "g1", Name = "Traefik", Type = "CT", Ref = "149", Ip = ".49", Host = "traefik", Exposure = "public" } },
            new AddNode { Node = new ItemNode { Id = "ct2", Parent = "g1", Name = "Grafana", Type = "CT", Ref = "102" } },
            new Connect { Cable = new Cable { Id = "c1", A = new("sw", "p2"), B = new("pc", "eth0") } },
            new Connect { Cable = new Cable { Id = "c2", A = new("sw", "p1"), B = new("srv", "eth0"), Speed = "10G" } });
    }

    public static Project Run(this Project p, params Command[] cmds)
    {
        foreach (var c in cmds)
        {
            var r = c.Apply(p);
            Assert.True(r.Ok, $"{c.Label}: {r.Error}");
            p = r.Project!;
        }
        return p;
    }

    public static string Fails(this Project p, Command c)
    {
        var r = c.Apply(p);
        Assert.False(r.Ok, $"{c.Label} should have failed");
        return r.Error!;
    }
}
