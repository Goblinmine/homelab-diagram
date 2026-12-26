using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class LegacyImportTests
{
    private static ImportResult Legacy() =>
        LegacyInventory.Import(File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "legacy-inventory.yaml")));

    private static DeviceNode Dev(Project p, string name) => p.Nodes.OfType<DeviceNode>().Single(d => d.Name == name);

    /// <summary>Cables and tunnels at a node (not the flows the port forwards and the media pipeline became).</summary>
    private static IEnumerable<Link> CablesOf(Project p, string id) => p.Links.Where(c => c.Kind != LinkKind.Flow && (c.A.Node == id || c.B.Node == id));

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
        var lacp = CablesOf(p, fw.Id).Where(c => c.B.Port?.StartsWith("lacp") == true).ToList();
        Assert.Equal(2, lacp.Count);
        Assert.All(lacp, c => Assert.Equal("LACP", c.Bond));   // one bond, drawn with one label
        Assert.Equal(lacp.Select(c => c.Id), Assert.Single(Bonds.Of(p)).Members.Select(m => m.Id));

        var madcat = CablesOf(p, Dev(p, "MADCAT").Id).ToList();
        Assert.Equal(2, madcat.Count);
        Assert.Contains(madcat, c => Dev(p, "MADCAT").Ports.Single(x => x.Id == c.B.Port).Type == PortType.Sfp);
        // the old file has no speeds: none are made up, except the Fritzbox LAN port's own label
        var isp = Dev(p, "FRITZ!Box");
        Assert.All(p.Links.Where(c => c.A.Node != isp.Id), c => Assert.Equal("", c.Speed));
        Assert.Equal("1G", Assert.Single(CablesOf(p, fw.Id), c => c.A.Node == isp.Id).Speed); // lan_ports[opnsense_port]

        var terra = Dev(p, "terra");
        var up = Assert.Single(CablesOf(p, terra.Id));
        Assert.True(terra.Ports.Single(x => x.Id == up.B.Port).IsTrunk);
        Assert.True(Dev(p, "U7 Lite").Ports.Single().IsTrunk);

        Assert.Single(CablesOf(p, Dev(p, "FRITZ!Box").Id), c => c.A.Node == "internet" || c.B.Node == "internet");
        Assert.Single(CablesOf(p, "remote"), c => c.Kind == LinkKind.Tunnel);
        // ether4 "free" and ether8 "rescue" stay empty
        Assert.Null(p.LinkAt(Dev(p, "MikroTik").Id, "ether4"));
    }

    [Fact]
    public void Guests_land_in_the_dmz_and_the_server()
    {
        var p = Legacy().Project;
        var zone = p.Nodes.OfType<ZoneNode>().Single(z => z.Id == "dmz");
        Assert.Equal("20", zone.Vlan);
        var groups = p.Children(zone.Id).OfType<GroupNode>().ToList();
        Assert.Equal(7, groups.Count);
        Assert.All(groups, g => Assert.InRange(g.Column, 0, 3));
        var chips = groups.SelectMany(g => p.Children(g.Id)).OfType<ItemNode>().ToList();
        Assert.Equal(23, chips.Count);
        var arr = chips.Single(g => g.Ref == "154");
        Assert.True(arr.Docker);
        Assert.Equal(5, arr.Rows.Count);
        Assert.Equal("public", chips.Single(g => g.Ref == "153").Exposure);

        var wide = p.Children(Dev(p, "terra").Id).OfType<ItemNode>().ToList();
        Assert.Equal(4, wide.Count);
        Assert.Equal("VM", wide.Single(g => g.Ref == "133").Type);
        Assert.Equal("vm-133", wide.Single(g => g.Ref == "133").Id);
        // Home Assistant add-ons: a row each, named from addons_text, icons mapped to dashboard-icons names
        var ha = wide.Single(g => g.Ref == "106");
        Assert.Equal(["Z2M", "MQTT", "OTBR", "Matter", "ESPHome"], ha.Rows.Select(a => a.Name));
        Assert.Equal(["zigbee2mqtt", "mosquitto", "thread", "matter-light", "esphome"], ha.Rows.Select(a => a.Icon));
        Assert.Equal(["home-assistant-alt"], ha.Icons);
    }

    [Fact]
    public void Storage_pools_of_the_truenas_vm_become_pool_items_inside_it()
    {
        var r = Legacy();
        var p = r.Project;
        var terra = Dev(p, "terra");
        Assert.DoesNotContain(p.Children(terra.Id).OfType<ZoneNode>(), z => z.Name.StartsWith("Storage"));
        var vm = p.Children(terra.Id).OfType<ItemNode>().Single(i => i.Ref == "133");
        Assert.Equal("VM 133 · 6 vCPU · 16 GB · hourly snapshots · important datasets synced to Backblaze B2", vm.Note);   // + the old footer
        var pools = p.Children(vm.Id).OfType<ItemNode>().ToList();
        Assert.Equal(["Vault", "FasterBoy"], pools.Select(x => x.Name));
        Assert.All(pools, x => Assert.Equal("POOL", x.Type));
        Assert.True(HomelabDiagram.Core.Commands.Command.CanHold(p, vm, pools[0]));
        Assert.DoesNotContain(ProjectValidator.Check(p), x => x.Contains("Vault") || x.Contains("FasterBoy"));
        Assert.DoesNotContain(r.Warnings, w => w.ToString().Contains("Storage zone"));
    }

    [Fact]
    public void Old_disk_groups_become_the_pools_vdevs_and_the_used_text_how_full_it_is()
    {
        var p = Legacy().Project;
        var pools = p.Nodes.OfType<ItemNode>().Where(i => i.Type == "POOL").ToDictionary(i => i.Name);
        var vault = pools["Vault"];
        Assert.Empty(vault.Rows);                     // disk groups are no rows any more
        Assert.Null(vault.Note);                      // the used text is all in the details
        var pool = vault.Pool!;
        Assert.Equal((48.0, "44.2 TiB", "85.6 TiB"), (pool.UsedPercent, pool.Free, pool.Usable));
        Assert.Null(pool.Layout);                     // "7 HDD + 2 SSD" is what the disks count to
        Assert.Equal("7 HDD + 2 SSD", pool.Summary);
        Assert.Equal(
            [
                new PoolVdev { Role = "data", Layout = "RAIDZ1", Disk = DiskKind.Hdd, Count = 7, Model = "Seagate Exos 16 TB" },   // "7× " dropped, "1 disk may fail" told by the layout
                new PoolVdev { Role = "special vdev", Layout = "mirror", Disk = DiskKind.Ssd, Count = 2, Model = "Samsung 470 + SK hynix", Note = "metadata · 22 / 118 GiB used" },
            ],
            pool.Vdevs);
        var fast = pools["FasterBoy"].Pool!;
        Assert.Equal(5.0, fast.UsedPercent);
        Assert.Equal(new PoolVdev { Role = "data", Layout = "single disk", Disk = DiskKind.Nvme, Count = 1, Model = "Samsung 970 EVO Plus 1 TB" }, Assert.Single(fast.Vdevs));
    }

    [Fact]
    public void Cloud_services_become_cloud_hosts()
    {
        var p = Legacy().Project;
        var clouds = p.Nodes.OfType<DeviceNode>().Where(d => d.Role == "cloud").ToList();
        Assert.Equal(["Cloudflare", "Backblaze B2"], clouds.Select(c => c.Name));
        Assert.Equal(["cloudflare"], clouds[0].Icons);
        Assert.Equal("DNS · *.example.com · DNS-01 wildcard cert", clouds[0].Config);
        Assert.All(clouds, c => Assert.Equal("cloud", c.Type));
        // placed right of the internet node, in its row
        var placed = HomelabDiagram.Core.Layout.AutoPlace.Apply(p);
        var inet = placed.Nodes.OfType<InternetNode>().Single();
        Assert.All(placed.Nodes.OfType<DeviceNode>().Where(d => d.Role == "cloud"), c =>
        {
            Assert.Equal(inet.Y, c.Y);
            Assert.True(c.X > inet.X);
        });
    }

    [Fact]
    public void Port_forwards_and_the_media_pipeline_become_flows_not_notes()
    {
        var r = Legacy();
        var p = r.Project;
        Assert.Empty(p.Nodes.OfType<NoteNode>()); // every forward and pipeline step names something (cloud services and pools have a place too)
        var forwards = p.Links.Where(l => l.Kind == LinkKind.Flow && l.A.Node == "internet").ToList();
        Assert.Equal(6, forwards.Count);
        Assert.Contains(forwards, l => l.Label == "51820/udp" && l.B.Node == Dev(p, "OPNsense").Id); // WireGuard is a service of the firewall
        Assert.Contains(forwards, l => l.Label == "80, 443/tcp+udp" && p.Find(l.B.Node) is ItemNode { Rows: var rows } && rows.Any(x => x.Name == "Traefik"));
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Flow && l.Label == "library" && p.Find(l.B.Node)?.DisplayName == "Jellyfin");
        Assert.Contains(r.Warnings, w => w.ToString().Contains("no link speed"));
        Assert.Contains(r.Warnings, w => w.Text.StartsWith("Made {0} links besides the cables"));
        Assert.DoesNotContain(r.Warnings, w => w.ToString().Contains("unknown section"));
        Assert.DoesNotContain(r.Warnings, w => w.ToString().Contains("draw them") || w.ToString().Contains("draw its steps"));
        Assert.Empty(ProjectValidator.Check(p));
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
        var e = Assert.ThrowsAny<FormatException>(() => LegacyInventory.Import("meta: {title: \"x\"\nvlans: ["));
        Assert.Contains("YAML", e.Message);
    }

    /// <summary>CVE-2026-142212: before YamlDotNet 18.1.2 this killed the process (the export API reads such files).</summary>
    [Fact]
    public void A_sequence_that_contains_itself_as_a_key_does_not_crash()
    {
        const string yaml = "? &a [*a]\n: x\n";
        try
        {
            LegacyInventory.Looks(yaml);
            LegacyInventory.Import(yaml);
        }
        catch (FormatException) { }
    }

    [Fact]
    public void Example_project_has_no_broken_references() =>
        Assert.Empty(ProjectValidator.Check(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")))));
}
