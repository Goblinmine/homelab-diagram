using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>Old inventories mark hosts with <c>tailscale: true</c>: they become members of one overlay network. Made-up files.</summary>
public class LegacyOverlayTests
{
    private static ImportResult Import(string yaml)
    {
        var r = LegacyInventory.Import(yaml);
        Assert.Empty(ProjectValidator.Check(r.Project));
        return r;
    }

    private static Node Named(Project p, string name) => p.Nodes.Single(n => n.DisplayName == name);

    [Fact]
    public void Hosts_marked_with_tailscale_become_members_of_a_new_tailscale_overlay()
    {
        var r = Import("""
            hosts:
              - {name: "pi-one", ip: 192.168.1.20, os: Raspbian, tailscale: true}
              - {name: "pi-two", ip: 192.168.1.21, os: Raspbian, tailscale: false}
              - name: "box"
                ip: 192.168.1.30
                os: Debian
                tailnet: 100.70.1.2
                guests:
                  - {id: 101, kind: CT, name: "proxy", ip: .41, tailscale: yes}
            """);
        var p = r.Project;
        var ts = Assert.Single(p.Vlans, v => v.Overlay);
        Assert.Equal(("tailscale", "Tailscale", "100.64.0.0/10"), (ts.Id, ts.Name, ts.Subnet));
        Assert.Equal(["tailscale"], Named(p, "pi-one").OverlayIds);
        Assert.Empty(Named(p, "pi-two").OverlayIds);
        Assert.Equal(["tailscale"], Named(p, "box").OverlayIds);
        Assert.Equal(["tailscale"], Named(p, "proxy").OverlayIds);
        // the tailnet address stays, as a field; a plain yes or no leaves nothing behind
        Assert.Contains(Named(p, "box").Fields!, f => f is { Name: "Tailscale IP", Value: "100.70.1.2" });
        Assert.Null(Named(p, "pi-one").Fields);
        Assert.Null(Named(p, "pi-two").Fields);
        Assert.Contains(r.Warnings, w => w.ToString() == "Made 3 hosts members of the overlay network \"Tailscale\": pi-one, box, proxy.");
    }

    [Fact]
    public void A_network_of_the_file_called_tailscale_becomes_the_overlay()
    {
        var p = Import("""
            networks:
              - {key: lan, name: Home, subnet: 192.168.1.0/24}
              - {key: ts, tag: Tailscale, name: Tailnet, subnet: 100.64.0.0/10, color: "#39c5cf"}
            hosts:
              - {name: "pi-one", ip: 192.168.1.20, os: Raspbian, tailscale: true}
              - {name: "laptop", ip: 192.168.1.50, os: macOS, overlays: [tailscale, zerotier]}
            """).Project;
        Assert.Equal(["lan", "ts", "zerotier"], p.Vlans.Select(v => v.Id));
        Assert.True(p.FindVlan("ts")!.Overlay);
        Assert.False(p.FindVlan("lan")!.Overlay);
        Assert.Equal(["ts"], Named(p, "pi-one").OverlayIds);
        Assert.Equal(["ts", "zerotier"], Named(p, "laptop").OverlayIds);
    }

    [Fact]
    public void A_file_without_overlays_gets_none()
    {
        var p = Import("""
            hosts:
              - {name: "pi-one", ip: 192.168.1.20, os: Raspbian}
            """).Project;
        Assert.DoesNotContain(p.Vlans, v => v.Overlay);
    }
}
