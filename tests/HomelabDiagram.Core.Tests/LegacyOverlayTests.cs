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
    public void Devices_listed_under_a_tailnet_are_its_members()
    {
        var r = Import("""
            networks:
              - {key: lan, name: Home LAN, subnet: 192.168.1.0/24}
              - {key: ts, tag: tailnet, name: Tailscale, subnet: 100.64.0.0/10}
            host: {name: "box", type: "Docker host", ip: 192.168.1.10, os: Ubuntu, tailscale: true}
            tailnet:
              name: Your devices
              note: on the mesh
              devices:
                - {name: "desk", type: "desktop", os: Arch}
                - {name: "lap", type: "laptop", os: Arch}
                - {name: "phone", type: "phone", os: iOS}
                - {name: "box", ip: 192.168.1.10, os: Ubuntu}
            """);
        var p = r.Project;
        Assert.Equal(["lan", "ts"], p.Vlans.Select(v => v.Id));
        foreach (var name in new[] { "box", "desk", "lap", "phone" })
            Assert.Equal(["ts"], Named(p, name).OverlayIds);
        // the repeated box is not added twice
        Assert.Single(p.Nodes, n => n.DisplayName == "box");
        Assert.Contains(r.Warnings, w => w.ToString() == "Made 4 hosts members of the overlay network \"Tailscale\": box, desk, lap, phone.");
    }

    [Fact]
    public void A_network_tagged_tailscale_is_reused_as_the_overlay_without_members()
    {
        var p = Import("""
            vlans:
              - {name: LAN, tag: LAN, subnet: 192.168.1.0/24}
              - {name: TS, tag: Tailscale, subnet: 100.64.0.0/10, color: "#39c5cf"}
            internet:
              isp: Fibre
              cloud_services:
                - {name: Tailscale, note: coordination}
            hosts:
              - {name: "pi-one", ip: 192.168.1.20, os: Raspbian}
            """).Project;
        var ts = Assert.Single(p.Vlans, v => v.Name == "TS");
        Assert.True(ts.Overlay);
        Assert.Equal(2, p.Vlans.Count);
        // the coordination service stays a cloud card
        Assert.Contains(p.Nodes.OfType<DeviceNode>(), d => d.Name == "Tailscale" && d.Role == "cloud");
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
