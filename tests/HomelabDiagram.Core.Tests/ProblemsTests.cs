using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class ProblemsTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private static SetNodeProps Ip(string id, string ip) => new() { Id = id, Props = new JsonObject { ["ip"] = ip } };

    [Fact]
    public void The_example_has_no_problems() => Assert.Empty(Problems.Check(Example()));

    [Fact]
    public void A_duplicate_ip_is_reported_once_per_pair_naming_both_cards()
    {
        // two containers in the SERVERS zone: Plex gets Immich's address
        var p = Example().Run(Ip("ct-210", "10.20.30.213"));
        var dup = Assert.Single(Problems.Check(p));
        Assert.Equal("Plex and Immich both use 10.20.30.213", dup.Message);
        Assert.Equal("ct-210", dup.Node);   // the first in the file is shown
        // the short form counts as the address it stands for
        Assert.Single(Problems.Check(Example().Run(Ip("ct-210", ".213"))));
    }

    [Fact]
    public void Three_cards_on_one_address_are_one_problem()
    {
        var p = Example().Run(Ip("desktop", "10.20.20.40"), Ip("laptop-dock", "10.20.20.40"));
        var dup = Assert.Single(Problems.Check(p));
        Assert.Equal("atlas and 2 more use 10.20.20.40", dup.Message);
    }

    [Fact]
    public void An_app_on_its_hosts_address_is_not_a_duplicate()
    {
        var p = Example().Run(
            new AddNode { Node = new ItemNode { Id = "dsm", Parent = "nas", Name = "DSM", Type = "APP", Ip = "10.20.30.5" } },
            new AddNode { Node = new ItemNode { Id = "hb", Parent = "nas", Name = "Hyper Backup", Type = "APP", Ip = "10.20.30.5" } });
        Assert.Empty(Problems.Check(p));
    }

    [Fact]
    public void An_ip_outside_its_networks_subnet_is_reported()
    {
        var p = Example().Run(Ip("nas", "10.20.40.5"), Ip("vm-102", "192.168.1.40"));
        var problems = Problems.Check(p).Select(x => x.Message).ToList();
        Assert.Contains("vault has 10.20.40.5, outside SERVERS (10.20.30.0/24)", problems);
        Assert.Contains("Windows 11 has 192.168.1.40, outside HOME (10.20.20.0/24)", problems);
        // text that isn't an address ("DHCP") and subnets that aren't one ("public IPv4 + /56 IPv6") are left alone
        Assert.Equal(2, problems.Count);
    }

    [Fact]
    public void A_docker_container_with_a_bridge_address_on_a_nas_is_fine()
    {
        var p = Example().Run(new AddNode { Node = new ItemNode { Id = "x", Parent = "nas", Name = "x", Type = "DOCKER", Ip = "172.17.0.2" } });
        Assert.Empty(Problems.Check(p));
    }

    [Fact]
    public void Broken_links_and_memberships_name_the_cards()
    {
        var p = Example();
        p = p with
        {
            Links = p.Links.Add(new Link { Id = "gone", Kind = LinkKind.Flow, A = new("ct-213"), B = new("ghost") })
                .Add(new Link { Id = "noport", A = new("switch", "p7"), B = new("nas", "eth9") }),
            Nodes = p.Nodes.Replace(p.Find("desktop")!, p.Find<DeviceNode>("desktop")! with { Overlays = ["zt"] }),
        };
        var problems = Problems.Check(p);
        var gone = Assert.Single(problems, x => x.Link == "gone");
        Assert.Equal("A link from Immich goes to “ghost”, which isn't in the diagram", gone.Message);
        Assert.Equal("ct-213", gone.Node);
        Assert.Contains(problems, x => x.Message == "The link from core-sw goes to port “eth9” on vault, which doesn't exist" && x.Node == "nas");
        Assert.Contains(problems, x => x.Message == "atlas is a member of the overlay network “zt”, which doesn't exist" && x.Node == "desktop");
        Assert.All(problems, x => Assert.False(string.IsNullOrEmpty(x.Text)));
    }
}
