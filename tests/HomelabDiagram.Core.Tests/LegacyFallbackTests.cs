using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>Importer bugs found with rewritten inventories. Every file here is made up (invented names and addresses).</summary>
public class LegacyImportBugTests
{
    private static ImportResult Import(string yaml)
    {
        var r = LegacyInventory.Import(yaml);
        Assert.Empty(ProjectValidator.Check(r.Project));
        Assert.Equal(ProjectJson.Serialize(r.Project), ProjectJson.Serialize(ProjectJson.Deserialize(ProjectJson.Serialize(r.Project))));
        return r;
    }

    private static DeviceNode Dev(Project p, string name) => p.Nodes.OfType<DeviceNode>().Single(d => d.Name == name);

    private static bool Says(ImportResult r, string part) => r.Warnings.Any(w => w.ToString().Contains(part, StringComparison.Ordinal));

    [Fact]
    public void Bug1_old_icon_names_become_dashboard_icons_names()
    {
        var p = Import("""
            devices:
              pc: {name: "Desk", type: workstation, icons: [windows, cachyos]}
            terra:
              name: box
              other_guests:
                ha: {id: 106, kind: VM, name: "HA", icons: [homeassistant]}
                ai: {id: 134, name: "Chat", icons: [openwebui-l, ollama-l], apps: [{icon: adguard, name: DNS}, {icon: someapp-l, name: X}]}
                misc: {id: 135, name: "Misc", icons: [glyph-cpu, paperless, none]}
            """).Project;
        Assert.Equal(["windows-11", "cachyos-linux"], Dev(p, "Desk").Icons);
        var guests = p.Nodes.OfType<ItemNode>().ToDictionary(g => g.Name);
        Assert.Equal(["home-assistant-alt"], guests["HA"].Icons);
        Assert.Equal(["open-webui-light", "ollama"], guests["Chat"].Icons);
        Assert.Equal(["adguard-home", "someapp-light"], guests["Chat"].Rows.Select(a => a.Icon));
        Assert.Equal(["glyph-cpu", "paperless-ngx"], guests["Misc"].Icons);
    }

    [Fact]
    public void Bug2_an_isp_box_without_lan_ports_is_cabled_to_the_firewall()
    {
        var p = Import("""
            internet: {speed: {down: "500 Mbit/s", up: "50 Mbit/s"}}
            fritzbox: {name: "Modem", type: bridge}
            opnsense: {name: "Edge"}
            """).Project;
        var isp = Dev(p, "Modem");
        var fw = Dev(p, "Edge");
        Assert.Single(p.Links, c => c.A.Node == "internet" && c.B.Node == isp.Id);
        var link = Assert.Single(p.Links, c => c.A.Node == isp.Id && c.B.Node == fw.Id);
        Assert.Equal("wan", link.B.Port);
        Assert.Equal("", link.Speed);
    }

    [Fact]
    public void Bug3_the_dmz_zone_takes_the_network_called_dmz_not_id_20()
    {
        const string guests = """
            terra:
              name: hv
              dmz_groups:
                - name: Apps
                  guests: [{id: 102, name: Photos}]
            """;
        var r = Import("""
            vlans:
              - {key: "20", tag: "VLAN 20", name: Office, subnet: "10.9.20.0/24"}
              - {key: "40", tag: "VLAN 40", name: Lab, subnet: "10.9.40.0/24"}
            """ + "\n" + guests);
        var zone = r.Project.Nodes.OfType<ZoneNode>().Single();
        Assert.Null(zone.Vlan);
        Assert.Equal("DMZ", zone.Name);
        Assert.True(Says(r, "no network called DMZ"));

        var p = Import("""
            vlans:
              - {key: "20", tag: "VLAN 20", name: Office, subnet: "10.9.20.0/24"}
              - {key: dmz, tag: "VLAN 30", name: Services DMZ, subnet: "10.9.30.0/24"}
            """ + "\n" + guests).Project;
        zone = p.Nodes.OfType<ZoneNode>().Single();
        Assert.Equal("dmz", zone.Vlan);
        Assert.Equal("Services DMZ", zone.Name);
    }

    [Fact]
    public void Bug4_devices_as_a_list_and_vlans_as_a_mapping_are_read()
    {
        var r = Import("""
            devices:
              - {name: "mini", type: "server", ip: "192.168.50.5"}
              - {name: "printer", type: "printer"}
              - just a note
            vlans:
              lan: {subnet: "192.168.50.0/24"}
              "30": {name: Guest, subnet: "192.168.30.0/24"}
            """);
        var p = r.Project;
        Assert.Equal(["lan", "30"], p.Vlans.Select(v => v.Id));
        Assert.Null(p.Vlans[0].Tag);
        Assert.Equal("VLAN 30", p.Vlans[1].Tag);
        Assert.Equal("Guest", p.Vlans[1].Name);
        Assert.NotEqual(p.Vlans[0].Color, p.Vlans[1].Color);
        Assert.Equal("server", Dev(p, "mini").Role);
        Assert.Equal("lan", Dev(p, "mini").Vlan);
        Assert.Equal("other", Dev(p, "printer").Role);
        Assert.True(Says(r, "Skipped 1 entries under \"devices\""));
    }

    [Fact]
    public void Bug5_networks_is_an_alias_of_vlans()
    {
        var r = Import("""
            networks:
              - {key: lan, tag: "LAN", name: "Home", subnet: "192.168.60.0/24", color: "#58a6ff"}
            """);
        Assert.Equal("Home", Assert.Single(r.Project.Vlans).Name);
        Assert.False(Says(r, "unknown section"));
    }

    [Fact]
    public void Bug6_files_that_are_not_an_inventory_are_refused()
    {
        const string compose = """
            version: "3"
            services:
              web: {image: nginx, ports: ["80:80"]}
            networks:
              default: {driver: bridge}
            """;
        const string spec = """
            title: Some other tool
            nodes:
              - {id: fw, label: fw, kind: device, type: firewall, os: Linux}
            links:
              - {from: fw, to: pve}
            """;
        foreach (var text in new[] { compose, spec, "just: text", "- a\n- b" })
        {
            Assert.False(LegacyInventory.Looks(text), text);
            Assert.Contains("does not look like an inventory", Assert.ThrowsAny<FormatException>(() => LegacyInventory.Import(text)).Message);
        }
        Assert.True(LegacyInventory.Looks(File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "legacy-inventory.yaml"))));
        Assert.True(LegacyInventory.Looks("meta: {title: \"Tiny\"}"));
        Assert.True(LegacyInventory.Looks("router: {name: gw, ip: 10.1.1.1}"));
        // broken YAML with an old section still "looks" like one, so the import can say where it breaks
        Assert.True(LegacyInventory.Looks("meta: {title: \"x\"\nvlans: ["));
        Assert.Contains("YAML", Assert.ThrowsAny<FormatException>(() => LegacyInventory.Import("meta: {title: \"x\"\nvlans: [")).Message);
    }

    [Fact]
    public void Bug7_switch_ports_match_devices_loosely_and_keep_unknown_targets_as_text()
    {
        var r = Import("""
            switch:
              name: sw
              ports:
                - {name: ether1, to: "Tower7"}
                - {name: ether2, to: "Plotter"}
                - {name: ether3, to: "study  PC"}
                - {name: ether4, to: "free"}
                - {name: ether5, to: "ns2 / Mini"}
            devices:
              plotter: {name: "Plotter Box", type: "plotter"}
              pc: {name: "Study PC", type: workstation}
              mini: {name: "Mini pair", type: DNS, internal: ns2}
            """);
        var p = r.Project;
        var sw = Dev(p, "sw");
        Assert.Equal(Dev(p, "Plotter Box").Id, p.LinkAt(sw.Id, "ether2")!.Other(sw.Id)!.Node);
        Assert.Equal(Dev(p, "Study PC").Id, p.LinkAt(sw.Id, "ether3")!.Other(sw.Id)!.Node);
        Assert.Equal(Dev(p, "Mini pair").Id, p.LinkAt(sw.Id, "ether5")!.Other(sw.Id)!.Node);
        Assert.Null(p.LinkAt(sw.Id, "ether1"));
        Assert.Equal("Tower7", sw.Ports.Single(x => x.Id == "ether1").Short);
        Assert.Null(sw.Ports.Single(x => x.Id == "ether4").Short);
        Assert.True(Says(r, "1 → Tower7"));
        Assert.False(Says(r, "→ free"));
    }

    [Fact]
    public void Bug8_details_are_carried_over_or_reported_never_dropped_silently()
    {
        var r = Import("""
            internet:
              note: "cable line, dynamic address"
              caption: "the line"
            ssids:
              - {name: Home, redacted: Home, bands: "2.4 · 5 GHz"}
            devices:
              ap: {name: "AP", type: "access point"}
            terra:
              name: hv
              other_guests:
                ha: {id: 106, kind: VM, name: "HA", addons: [zigbee2mqtt, mosquitto]}
              media_pipeline:
                gateways:
                  - {icon: glyph-shield, name: "edge-gw", ip: "10.9.41.10", url: "*.lab.example"}
                zones:
                  home: {name: "home zone", pool: "split horizon", note: "manual"}
            """);
        var p = r.Project;
        var inet = p.Nodes.OfType<InternetNode>().Single();
        Assert.Equal("cable line, dynamic address", inet.Note);
        Assert.Equal("the line", Assert.Single(inet.Fields!).Value);
        Assert.Equal(["zigbee2mqtt", "mosquitto"], p.Nodes.OfType<ItemNode>().Single().Rows.Select(a => a.Name));
        var pipeline = p.Nodes.OfType<NoteNode>().Single(n => n.Text.StartsWith("Media pipeline"));
        Assert.Contains("edge-gw · 10.9.41.10 · *.lab.example", pipeline.Text);
        Assert.Contains("home zone · split horizon · manual", pipeline.Text);
        Assert.Single(Dev(p, "AP").Ssids);
        Assert.True(Says(r, "Wi-Fi bands"));
        Assert.True(Says(r, "caption ×1"));
    }

    [Fact]
    public void Bug9_no_link_speeds_are_made_up()
    {
        var r = Import("""
            opnsense: {name: fw}
            switch:
              name: sw
              ports:
                - {name: ether1, to: fw, tagged: ["10"]}
                - {name: ether2, to: fw, tagged: ["10"]}
                - {name: sfpp1, to: nas}
                - {name: ether3, to: pc, speed: "2.5 Gbit/s"}
            vlans: [{key: "10", tag: "VLAN 10", name: LAN, subnet: "10.9.10.0/24"}]
            devices:
              nas: {name: nas, type: NAS}
              pc: {name: pc, type: workstation}
            """);
        var p = r.Project;
        Assert.Equal(["", "", "", "2.5G"], p.Links.Select(c => c.Speed));
        Assert.True(Says(r, "3 cables have no link speed"));
        // an empty speed draws no speed tag and no legend row
        var legend = LegendInfo.Of(p with { Links = [.. p.Links.Where(c => c.Speed == "")] });
        Assert.Empty(legend.Speeds);
        Assert.DoesNotContain("speed", legend.Used);
    }

    [Fact]
    public void Bug10_vm_ids_and_no_internet_without_an_internet_section()
    {
        var p = Import("""
            terra:
              name: hv
              other_guests:
                a: {id: 133, kind: VM, name: "Files"}
                b: {id: 134, name: "Web"}
            """).Project;
        Assert.Equal(["vm-133", "ct-134"], p.Nodes.OfType<ItemNode>().Select(g => g.Id));
        Assert.Equal(["133", "134"], p.Nodes.OfType<ItemNode>().Select(g => g.Ref));
        Assert.Empty(p.Nodes.OfType<InternetNode>());
    }
}

/// <summary>Rewritten inventories: anything device-like becomes a device. All data is made up.</summary>
public class LegacyFallbackTests
{
    private static ImportResult Import(string yaml)
    {
        var r = LegacyInventory.Import(yaml);
        Assert.Empty(ProjectValidator.Check(r.Project));
        return r;
    }

    private static DeviceNode Dev(Project p, string name) => p.Nodes.OfType<DeviceNode>().Single(d => d.Name == name);

    private static bool Says(ImportResult r, string part) => r.Warnings.Any(w => w.ToString().Contains(part, StringComparison.Ordinal));

    private const string Lab = """
        meta: {title: "Attic lab", domain: "example.org"}
        networks:
          - {key: lan, tag: LAN, name: Home, subnet: "172.20.1.0/24"}
        internet: {isp: "Example Fibre"}
        ont_box: {name: "Fibre box", type: "fibre ONT and router", model: "GPON box"}
        gateway:
          name: "edge"
          type: "Wi-Fi router"
          ip: "172.20.1.1"
          services:
            - {icon: glyph-dhcp, name: DHCP, note: "pool .100–.200"}
          clients:
            - {name: "laptop", ip: "172.20.1.50"}
            - {name: "phone", ip: "172.20.1.51"}
        hosts:
          - key: pi1
            name: "pi-one"
            type: server
            model: "Raspberry Pi 4"
            ip: "172.20.1.10"
            hw: ["8 GB RAM", "256 GB SSD"]
            apps:
              - {icon: nginx, name: nginx, host: "proxy.{site}"}
              - {icon: grafana, name: Grafana, note: dashboards}
            mounts: [media, backups]
            uplink: {medium: copper, rate: 1G}
            volumes: [{name: v1, size: 1 TB}]
          - {key: nas, name: "store", type: NAS, ip: "172.20.1.20", apps: [{name: "SMB"}]}
        clients:
          - {name: "laptop", ip: "172.20.1.50", kind: laptop}
          - {name: "unknown", ip: "172.20.1.60", kind: phone}
          - {name: "unknown", ip: "172.20.1.61", kind: printer}
        cluster:
          name: "rack"
          type: "Proxmox cluster"
          os: "Proxmox VE 9"
          ip: "172.20.1.30 – .32"
          nodes:
            - name: "n1"
              ip: "172.20.1.30"
              cpu: "i5-8500T"
              threads: 6
              mem: "32 GB"
              guests:
                - {kind: CT, id: 201, name: "dns", ip: ".40", icon: "adguard"}
                - {kind: VM, id: 202, name: "docker", ip: ".41", role: "app host"}
                - {kind: CT, id: 203, name: "wiki", ip: ".42", host: "wiki", exposed: private}
            - name: "n2"
              ip: "172.20.1.31"
              guests:
                - {kind: CT, id: 204, name: "git", host: "git"}
        docker_vm:
          name: "Container VM"
          type: "VM 202"
          apps:
            - {icon: n8n, name: "n8n", note: "automation"}
            - {icon: ntfy, name: "ntfy", host: "push"}
        routing:
          protocol: "OSPF"
          virtual_ips:
            - {name: "ingress", ip: "172.20.1.90"}
        why:
          title: "Why"
          points: ["it is cheap"]
        """;

    [Fact]
    public void Device_like_sections_and_lists_become_devices_with_roles()
    {
        var r = Import(Lab);
        var p = r.Project;
        Assert.Equal("isp", Dev(p, "Fibre box").Role);   // ISP words win over "router"
        Assert.Equal("firewall", Dev(p, "edge").Role);
        Assert.Equal("server", Dev(p, "pi-one").Role);
        Assert.Equal("nas", Dev(p, "store").Role);
        Assert.Equal("server", Dev(p, "n1").Role);        // from the list key "nodes"
        Assert.Equal("Proxmox VE 9", Dev(p, "n1").Os);     // from the cluster
        Assert.Equal("lan", Dev(p, "pi-one").Vlan);       // from the IP
        Assert.Equal("pi1", p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "pi-one").Id);
        Assert.DoesNotContain(p.Nodes.OfType<DeviceNode>(), d => d.Name is "ingress");
        Assert.True(Says(r, "Read \"hosts\" as devices; check their role and type: pi-one (server), store (nas)"));
        Assert.True(Says(r, "Read \"cluster.nodes\" as devices"));
        Assert.True(Says(r, "Read \"cluster\" as the cluster rack with 2 nodes: n1, n2."));
        Assert.True(Says(r, "Skipped the unknown section \"why\""));
        Assert.True(Says(r, "Skipped the unknown section \"routing\""));   // VIPs have a name and an IP but are no devices
        Assert.Equal("Example Fibre", p.Nodes.OfType<InternetNode>().Single().Note);
    }

    [Fact]
    public void Apps_on_a_pi_or_nas_become_items_and_services_stay_tiles()
    {
        var p = Import(Lab).Project;
        var pi = Dev(p, "pi-one");
        // an item each, so they can be moved to another host and edited like any container
        var apps = p.Children(pi.Id).OfType<ItemNode>().ToList();
        Assert.Equal(["nginx", "Grafana"], apps.Select(a => a.Name));
        Assert.All(apps, a => Assert.Equal("APP", a.Type));
        Assert.Equal("proxy", apps[0].Host);                   // "proxy.{site}" → the host part
        Assert.Equal(["nginx"], apps[0].Icons);
        Assert.Equal("dashboards", apps[1].Note);
        Assert.Equal("SMB", Assert.Single(p.Children(Dev(p, "store").Id).OfType<ItemNode>()).Name);
        Assert.Equal("DHCP", Assert.Single(Dev(p, "edge").Services).Name);
        Assert.Equal(["MEMORY", "SSD"], pi.Hardware.Select(h => h.Label));
        Assert.Equal(["CPU", "MEMORY"], Dev(p, "n1").Hardware.Select(h => h.Label));
        Assert.Equal("6 threads", Dev(p, "n1").Hardware[0].Sub);
    }

    [Fact]
    public void Guests_of_cluster_nodes_land_in_their_node()
    {
        var p = Import(Lab).Project;
        var n1 = Dev(p, "n1");
        var zone = Assert.Single(p.Children(n1.Id).OfType<ZoneNode>());   // more than two: chips in a zone
        Assert.Equal(["dns", "docker", "wiki"], p.Children(zone.Id).OfType<ItemNode>().Select(g => g.Name));
        Assert.Equal(["git"], p.Children(Dev(p, "n2").Id).OfType<ItemNode>().Select(g => g.Name)); // one: a wide card
        var wiki = p.Nodes.OfType<ItemNode>().Single(g => g.Name == "wiki");
        Assert.Equal("local", wiki.Exposure);   // "private" = LAN / VPN only
        Assert.Equal(["adguard-home"], p.Nodes.OfType<ItemNode>().Single(g => g.Name == "dns").Icons);
    }

    [Fact]
    public void A_section_typed_vm_123_adds_its_apps_to_that_guest()
    {
        var r = Import(Lab);
        var docker = r.Project.Nodes.OfType<ItemNode>().Single(g => g.Ref == "202");
        Assert.Equal(["n8n", "ntfy"], docker.Rows.Select(a => a.Name));
        Assert.True(docker.Docker);
        Assert.DoesNotContain(r.Project.Nodes.OfType<DeviceNode>(), d => d.Name == "Container VM");
        Assert.True(Says(r, "Added \"docker_vm\" to the item VM 202"));
    }

    [Fact]
    public void Repeated_clients_are_left_out_but_generic_names_are_kept_by_address()
    {
        var r = Import(Lab);
        var p = r.Project;
        Assert.Single(p.Nodes.OfType<DeviceNode>(), d => d.Name == "laptop");
        Assert.Equal(2, p.Nodes.OfType<DeviceNode>().Count(d => d.Name == "unknown"));
        Assert.Single(p.Nodes.OfType<DeviceNode>(), d => d.Name == "phone");
        Assert.True(Says(r, "laptop (gateway.clients)"));
    }

    [Fact]
    public void Details_without_a_place_become_fields_and_the_rest_is_reported()
    {
        var r = Import(Lab);
        var pi = Dev(r.Project, "pi-one");
        Assert.Contains(pi.Fields!, f => f is { Name: "mounts", Value: "media, backups" });
        Assert.Contains(pi.Fields!, f => f is { Name: "uplink", Value: "medium: copper · rate: 1G" });
        Assert.DoesNotContain(pi.Fields!, f => f.Show);
        Assert.True(Says(r, "mounts ×1"));
        // volumes are storage pools now: items in a Storage zone of their device
        var storage = Assert.Single(r.Project.Children(pi.Id).OfType<ZoneNode>());
        Assert.Equal("Storage", storage.Name);
        var v1 = Assert.Single(r.Project.Children(storage.Id).OfType<ItemNode>());
        Assert.Equal(("v1", "POOL", "1 TB"), (v1.Name, v1.Type, v1.Note));
        Assert.False(Says(r, "Left out details"));
    }

    [Fact]
    public void The_chain_internet_isp_firewall_is_cabled()
    {
        var p = Import(Lab).Project;
        var isp = Dev(p, "Fibre box");
        var fw = Dev(p, "edge");
        Assert.Single(p.Links, c => c.A.Node == "internet" && c.B.Node == isp.Id);
        Assert.Single(p.Links, c => c.A.Node == isp.Id && c.B.Node == fw.Id);
    }

    [Fact]
    public void Ports_named_on_both_ends_make_one_cable()
    {
        var p = Import("""
            router:
              name: "edge"
              type: router
              ports:
                eth0: "Fibre modem (WAN)"
                eth1: "core switch uplink"
                lan0: "Node A · k3s server"
            modem: {name: "Fibre modem", type: "ISP modem"}
            switch:
              name: "core switch"
              ports:
                - {port: 1, to: "edge port eth1"}
                - {port: 2, to: "Node B"}
            nodes:
              - {name: "Node A", ip: "10.7.0.11"}
              - {name: "Node B", ip: "10.7.0.12"}
            """).Project;
        var edge = Dev(p, "edge");
        var sw = Dev(p, "core switch");
        var uplink = Assert.Single(p.Links, c => (c.A.Node == sw.Id && c.B.Node == edge.Id) || (c.A.Node == edge.Id && c.B.Node == sw.Id));
        Assert.True(uplink.A.Port == "eth1" || uplink.B.Port == "eth1");
        Assert.Single(p.Links, c => c.A.Node == edge.Id && c.B.Node == Dev(p, "Fibre modem").Id);
        Assert.Single(p.Links, c => c.A.Node == edge.Id && c.B.Node == Dev(p, "Node A").Id);
        Assert.Single(p.Links, c => c.A.Node == sw.Id && c.B.Node == Dev(p, "Node B").Id);
    }

    [Fact]
    public void Groups_of_guests_at_the_top_go_into_the_server()
    {
        var r = Import("""
            host: {name: "box", type: "app host", ip: "10.8.0.5"}
            stacks:
              - name: Web
                guests:
                  - {name: "Site", endpoint: "{domain} and www", exposure: public, meta: "2 containers"}
                  - {name: "Photos", endpoint: "photos.{domain}", exposure: public}
              - name: Internal
                guests: [{name: "Notes", exposure: private}]
            """);
        var p = r.Project;
        var box = Dev(p, "box");
        var zone = Assert.Single(p.Children(box.Id).OfType<ZoneNode>());
        Assert.Equal("Stacks", zone.Name);
        Assert.Equal(["Web", "Internal"], p.Children(zone.Id).OfType<GroupNode>().Select(g => g.Name));
        var site = p.Nodes.OfType<ItemNode>().Single(g => g.Name == "Site");
        Assert.Null(site.Host);
        Assert.Contains(site.Fields!, f => f is { Name: "host", Value: "{domain} and www" });
        Assert.Contains(site.Fields!, f => f is { Name: "meta", Value: "2 containers" });
        Assert.Equal("photos", p.Nodes.OfType<ItemNode>().Single(g => g.Name == "Photos").Host);
        Assert.True(Says(r, "Read \"stacks\" as 3 items in box"));
        // compose stacks are Docker containers
        Assert.All(p.Nodes.OfType<ItemNode>(), i => Assert.Equal("DOCKER", i.Type));
    }

    [Fact]
    public void Items_on_a_docker_host_are_docker_containers_unless_they_say_otherwise()
    {
        var p = Import("""
            servers:
              - name: "dock"
                type: "Docker host"
                ip: 10.8.0.5
                guests:
                  - {name: "web", docker: true}
                  - {name: "db"}
                  - {name: "old", kind: vm}
              - name: "pve"
                os: "Debian 13 · Docker 29.1"
                ip: 10.8.0.6
                guests: [{name: "proxy"}]
              - name: "hv"
                os: "Proxmox VE 9"
                ip: 10.8.0.7
                guests: [{name: "ct", vmid: 101}]
            """).Project;
        ItemNode Item(string name) => p.Nodes.OfType<ItemNode>().Single(i => i.Name == name);
        Assert.Equal(("DOCKER", false), (Item("web").Type, Item("web").Docker));
        Assert.Equal("DOCKER", Item("db").Type);
        Assert.Equal("VM", Item("old").Type);
        Assert.Equal("DOCKER", Item("proxy").Type);
        Assert.Equal("CT", Item("ct").Type);
    }

    [Fact]
    public void A_type_wins_over_the_old_example_key()
    {
        var p = Import("""
            devices:
              jetkvm: {name: "Porch cam", type: "camera"}
              slzb: {name: "Hub"}
            """).Project;
        Assert.Equal("other", Dev(p, "Porch cam").Role);
        Assert.Equal("other", Dev(p, "Hub").Role);
    }

    [Fact]
    public void SSIDs_go_to_the_device_they_name_or_one_with_wi_fi()
    {
        var p = Import("""
            router: {name: "rt-1", type: "home router with Wi-Fi", ip: "10.6.0.1"}
            ap2: {name: "attic ap", type: "access point", ip: "10.6.0.2"}
            ssids:
              - {name: Home, ap: "rt-1"}
              - {name: Attic}
            """).Project;
        Assert.Equal(["Home"], Dev(p, "rt-1").Ssids.Select(s => s.Name));
        Assert.Equal(["Attic"], Dev(p, "attic ap").Ssids.Select(s => s.Name));
    }

    [Theory]
    [InlineData("router: {name: \"rt-1\", type: router, ip: \"10.6.0.1\"}\nmodem: {name: \"box\", type: \"ISP modem\"}", "rt-1")]
    [InlineData("router: {name: \"rt-1\", type: router, ip: \"10.6.0.1\"}\nmodem: {name: \"box\", type: \"ISP modem with Wi-Fi\"}", "box")]
    [InlineData("modem: {name: \"box\", type: \"ISP modem\"}", "box")]
    public void Without_an_access_point_SSIDs_go_to_the_router_or_the_isp_box(string devices, string expected)
    {
        var r = Import(devices + "\nssids:\n  - {name: Home}\n  - {name: Guest}");
        Assert.Equal(["Home", "Guest"], Dev(r.Project, expected).Ssids.Select(s => s.Name));
        Assert.True(Says(r, $"SSIDs are on {expected}"));
        Assert.False(Says(r, "no device to put them on"));
    }
}
