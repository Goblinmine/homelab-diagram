using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class LegacyImportTests
{
    private static ImportResult Legacy() =>
        LegacyInventory.Import(File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "legacy-inventory.yaml")));

    private static DeviceNode Dev(Project p, string name) => p.Nodes.OfType<DeviceNode>().Single(d => d.Name == name);

    private static IEnumerable<Cable> CablesOf(Project p, string id) => p.Cables.Where(c => c.A.Node == id || c.B.Node == id);

    [Fact]
    public void Imports_the_old_example_without_broken_references()
    {
        var p = Legacy().Project;
        Assert.Empty(ProjectValidator.Check(p));
        Assert.Equal(7, p.Vlans.Count);
        Assert.Equal("My Homelab", p.Meta.Title);
        Assert.Equal("example.com", p.Meta.Domain);
        Assert.Contains("November 2026", p.Meta.Labels);
    }

    [Fact]
    public void Devices_get_roles()
    {
        var p = Legacy().Project;
        Assert.Equal("isp", Dev(p, "FRITZ!Box").Role);
        Assert.Equal("firewall", Dev(p, "OPNsense").Role);
        Assert.Equal("switch", Dev(p, "MikroTik").Role);
        Assert.Equal("server", Dev(p, "terra").Role);
        Assert.Equal("workstation", Dev(p, "MADCAT").Role);
        Assert.Equal("kvm", Dev(p, "JetKVM").Role);
        Assert.Equal("iot", Dev(p, "SLZB-MR4").Role);
        var ap = Dev(p, "U7 Lite");
        Assert.Equal("ap", ap.Role);
        Assert.Equal(3, ap.Ssids.Count);
        Assert.Equal("99", Dev(p, "MikroTik").Vlan); // from the management IP
        Assert.Equal(10, Dev(p, "terra").Hardware.Count);
        Assert.Equal(6, Dev(p, "OPNsense").Services.Count);
    }

    [Fact]
    public void Cables_are_worked_out_from_the_switch_ports()
    {
        var p = Legacy().Project;
        var fw = Dev(p, "OPNsense");
        var lacp = CablesOf(p, fw.Id).Where(c => c.B.Port.StartsWith("lacp")).ToList();
        Assert.Equal(2, lacp.Count);
        Assert.Contains("LACP", Assert.Single(lacp, c => c.Label is not null).Label);

        var madcat = CablesOf(p, Dev(p, "MADCAT").Id).ToList();
        Assert.Equal(2, madcat.Count);
        Assert.Contains(madcat, c => Dev(p, "MADCAT").Ports.Single(x => x.Id == c.B.Port).Type == PortType.Sfp);
        // the old file has no speeds: none are made up, except the Fritzbox LAN port's own label
        var isp = Dev(p, "FRITZ!Box");
        Assert.All(p.Cables.Where(c => c.A.Node != isp.Id), c => Assert.Equal("", c.Speed));
        Assert.Equal("1G", Assert.Single(CablesOf(p, fw.Id), c => c.A.Node == isp.Id).Speed); // lan_ports[opnsense_port]

        var terra = Dev(p, "terra");
        var up = Assert.Single(CablesOf(p, terra.Id));
        Assert.True(terra.Ports.Single(x => x.Id == up.B.Port).IsTrunk);
        Assert.True(Dev(p, "U7 Lite").Ports.Single().IsTrunk);

        Assert.Single(CablesOf(p, Dev(p, "FRITZ!Box").Id), c => c.A.Node == "internet" || c.B.Node == "internet");
        Assert.Single(CablesOf(p, "remote"), c => c.Style == CableStyle.Logical);
        // ether4 "free" and ether8 "rescue" stay empty
        Assert.Null(p.CableAt(Dev(p, "MikroTik").Id, "ether4"));
    }

    [Fact]
    public void Guests_land_in_the_dmz_and_the_server()
    {
        var p = Legacy().Project;
        var zone = p.Nodes.OfType<ZoneNode>().Single();
        Assert.Equal("20", zone.Vlan);
        var groups = p.Children(zone.Id).OfType<GroupNode>().ToList();
        Assert.Equal(7, groups.Count);
        Assert.All(groups, g => Assert.InRange(g.Column, 0, 3));
        var chips = groups.SelectMany(g => p.Children(g.Id)).OfType<GuestNode>().ToList();
        Assert.Equal(23, chips.Count);
        var arr = chips.Single(g => g.Vmid == 154);
        Assert.True(arr.Docker);
        Assert.Equal(5, arr.Apps.Count);
        Assert.Equal("public", chips.Single(g => g.Vmid == 153).Exposure);

        var wide = p.Children(Dev(p, "terra").Id).OfType<GuestNode>().ToList();
        Assert.Equal(4, wide.Count);
        Assert.Equal("VM", wide.Single(g => g.Vmid == 133).GuestKind);
        Assert.Equal("vm-133", wide.Single(g => g.Vmid == 133).Id);
        // Home Assistant add-ons: a row each, named from addons_text, icons mapped to dashboard-icons names
        var ha = wide.Single(g => g.Vmid == 106);
        Assert.Equal(["Z2M", "MQTT", "OTBR", "Matter", "ESPHome"], ha.Apps.Select(a => a.Name));
        Assert.Equal(["zigbee2mqtt", "mosquitto", "thread", "matter-light", "esphome"], ha.Apps.Select(a => a.Icon));
        Assert.Equal(["home-assistant"], ha.Icons);
    }

    [Fact]
    public void Sections_without_a_panel_become_notes_with_warnings()
    {
        var r = Legacy();
        var notes = r.Project.Nodes.OfType<NoteNode>().ToList();
        Assert.Equal(4, notes.Count); // cloud services, port forwards, pools, media pipeline
        Assert.Contains(notes, n => n.Text.StartsWith("Open to the internet") && n.Text.Contains("*.example.com"));
        Assert.Contains(r.Warnings, w => w.ToString().Contains("no link speed"));
        Assert.DoesNotContain(r.Warnings, w => w.ToString().Contains("unknown section"));
    }

    [Fact]
    public void Round_trips_through_the_project_json()
    {
        var p = Legacy().Project;
        var again = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        Assert.Equal(ProjectJson.Serialize(p), ProjectJson.Serialize(again));
    }

    [Fact]
    public void A_minimal_file_imports()
    {
        var r = LegacyInventory.Import("""
            meta: {title: "Tiny"}
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.1.0/24", color: "#58a6ff"}
            """);
        Assert.Equal("Tiny", r.Project.Meta.Title);
        Assert.Single(r.Project.Vlans);
        Assert.Empty(ProjectValidator.Check(r.Project));
    }

    [Fact]
    public void Broken_yaml_gives_a_clear_error()
    {
        var e = Assert.Throws<FormatException>(() => LegacyInventory.Import("meta: {title: \"x\"\nvlans: ["));
        Assert.Contains("YAML", e.Message);
    }

    [Fact]
    public void Example_project_has_no_broken_references() =>
        Assert.Empty(ProjectValidator.Check(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")))));
}
