using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// What the old inventories describe in words becomes links: port forwards, the media pipeline, backup steps, mounts, Wi-Fi
/// and wired hosts, wireless uplinks. Every file here is made up (invented names and addresses), in the shapes the old tool
/// and its forks used.
/// </summary>
public class LegacyLinkTests
{
    private static ImportResult Import(string yaml)
    {
        var r = LegacyInventory.Import(yaml);
        Assert.Empty(ProjectValidator.Check(r.Project));
        Assert.Equal(ProjectJson.Serialize(r.Project), ProjectJson.Serialize(ProjectJson.Deserialize(ProjectJson.Serialize(r.Project))));
        return r;
    }

    private static string Name(Project p, string id) => p.Find(id)!.DisplayName;

    /// <summary>"a → b [label]" for every link of a kind, in file order.</summary>
    private static List<string> Links(Project p, LinkKind kind) =>
        [.. p.Links.Where(l => l.Kind == kind).Select(l => $"{Name(p, l.A.Node)} → {Name(p, l.B.Node)}" + (l.Label is { } x ? $" [{x}]" : ""))];

    private static bool Says(ImportResult r, string part) => r.Warnings.Any(w => w.ToString().Contains(part, StringComparison.Ordinal));

    private static NoteNode? Note(Project p, string title) => p.Nodes.OfType<NoteNode>().FirstOrDefault(n => n.Text.StartsWith(title, StringComparison.Ordinal));

    private static CardNode? Card(Project p, string title) => p.Nodes.OfType<CardNode>().FirstOrDefault(n => n.Name == title);

    /// <summary>The old tool's shape: a firewall with services, a server with grouped guests, other guests with pools.</summary>
    private const string OldShape = """
        meta: {title: "Lab", domain: "example.org"}
        vlans:
          - {key: "10", name: LAN, subnet: "10.1.10.0/24"}
        internet: {isp: "Example Net"}
        opnsense:
          name: "gate"
          ip: "10.1.10.1"
          services:
            - {name: "WireGuard", note: "remote access"}
            - {name: "Unbound"}
        terra:
          name: "box"
          type: "server"
          ip: "10.1.10.20"
          dmz_groups:
            - name: "Edge"
              guests:
                - {id: 149, kind: CT, name: "Edge stack", ip: ".49", apps: [{name: "Traefik"}, {name: "Authelia"}]}
            - name: "Media"
              guests:
                - {id: 152, kind: CT, name: "Jellyfin"}
                - {id: 153, kind: CT, name: "Seerr"}
                - {id: 154, kind: CT, name: "arr stack", ip: ".54", apps: [{name: "Sonarr"}, {name: "Radarr"}, {name: "Prowlarr"}]}
                - {id: 140, kind: CT, name: "qBittorrent"}
                - {id: 130, kind: CT, name: "Tube"}
                - {id: 131, kind: CT, name: "Log shipper"}
            - name: "Tools"
              guests:
                - {id: 132, kind: CT, name: "Log shipper"}
          media_pipeline:
            nodes:
              seerr:    {name: "Seerr", ct: 153, sub: "requests"}
              prowlarr: {name: "Prowlarr", ct: 154, sub: "indexers"}
              jellyfin: {name: "Jellyfin", ct: 152, sub: "streams"}
              qbit:     {name: "qBittorrent", ct: 140, sub: "downloads"}
            shares:
              media:    {name: "Media share", pool: "Bulk · 40 % used", mounts: "CT 152 · 154"}
              torrents: {name: "Torrents share", pool: "Fast · 5 % used", mounts: "CT 140 · 154 · 130"}
            arrs:
              - {name: "Sonarr", ip: ".54"}
              - {name: "Radarr", ip: ".54"}
          other_guests:
            nas:
              id: 133
              kind: VM
              ip: "10.1.10.10"
              name: "Vaultbox SCALE"
              pools:
                - {name: Bulk, layout: "4 HDD"}
                - {name: Fast, layout: "1 NVMe"}
        port_forwards:
          - {port: "80, 443", proto: "TCP", to: "Traefik",      what: "every site"}
          - {port: "8443",    proto: "TCP", to: "Edge stack",   what: "admin"}
          - {port: "51820",   proto: "UDP", to: "WireGuard",    what: "remote access VPN"}
          - {port: "64001",   proto: "TCP/UDP", to: "qBittorrent"}
          - {port: "1024",    proto: "TCP", to: "Vaultbox"}
          - {port: "3000",    proto: "TCP", to: "Log shipper"}
          - {port: "9000",    proto: "TCP", to: "Gateway API"}
        """;

    [Fact]
    public void Port_forwards_are_flows_from_the_internet_to_what_they_name()
    {
        var r = Import(OldShape);
        var p = r.Project;
        var forwards = p.Links.Where(l => l.Kind == LinkKind.Flow && l.A.Node == "internet").ToList();
        // a row of a container (Traefik) is that container; two forwards to it share one link, ports per protocol
        Assert.Equal("80, 443, 8443/tcp", Assert.Single(forwards, l => Name(p, l.B.Node) == "Edge stack").Label);
        Assert.Contains("Internet → gate [51820/udp]", Links(p, LinkKind.Flow));          // a service of the firewall: the firewall
        Assert.Contains("Internet → qBittorrent [64001/tcp+udp]", Links(p, LinkKind.Flow));
        Assert.Contains("Internet → Vaultbox SCALE [1024/tcp]", Links(p, LinkKind.Flow)); // the start of a name, when only one fits
        Assert.Equal(4, forwards.Count);
        // what a forward is for goes into the target's notes
        Assert.Contains("Port forward 80, 443/tcp: every site", p.Find(forwards[0].B.Node)!.Notes);
        // every forward is a row of the card "Open to the internet", as the old tool drew it: port, target, what for, protocols
        var card = Card(p, "Open to the internet")!;
        Assert.Equal(7, card.Rows.Count);
        Assert.Equal(("80, 443", "Traefik", "every site"), (card.Rows[0].Key, card.Rows[0].Name, card.Rows[0].Note));
        Assert.Equal(["TCP"], card.Rows[0].Badges);
        Assert.Equal(["TCP", "UDP"], card.Rows[3].Badges);
        Assert.Null(Note(p, "Open to the internet"));
        // a name two containers have, and a name nothing has, are only in the card, and the report says why
        Assert.True(Says(r, "because nothing in the file goes by the name they point to: 9000/tcp → Gateway API."));
        Assert.True(Says(r, "because the name they point to fits several items: 3000/tcp → Log shipper (box)."));
        Assert.False(Says(r, "draw them"));
        Assert.True(Says(r, "Port forwards as Flow links from the internet, labelled with the ports: 4"));
    }

    [Fact]
    public void A_forward_names_its_target_by_host_ip_or_an_item_on_a_named_host()
    {
        var p = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.5.0/24"}
            internet: {}
            router: {name: "edge", type: "router", ip: "192.168.5.1"}
            hosts:
              - {name: "alpha", type: "server", ip: "192.168.5.10", apps: [{name: "nginx"}, {name: "Grafana"}]}
              - {name: "beta",  type: "server", ip: "192.168.5.11", apps: [{name: "nginx"}, {name: "Plex"}]}
              - {name: "door",  type: "server", ip: "192.168.5.12", internal: "dns1"}
            port_forwards:
              - {port: "443",   proto: "TCP", to: "nginx · beta"}
              - {port: "51820", proto: "UDP", to: "dns1 (the Pi)"}
              - {port: "32400", proto: "TCP", to: "192.168.5.11:32400"}
            """).Project;
        Assert.Equal(["Internet → nginx [443/tcp]", "Internet → door [51820/udp]", "Internet → beta [32400/tcp]"], Links(p, LinkKind.Flow));
        Assert.Equal("beta", p.Find(p.Links.First(l => l.Kind == LinkKind.Flow).B.Node)!.Parent);   // the nginx on beta
        Assert.Null(Note(p, "Open to the internet"));
    }

    [Fact]
    public void Routes_through_a_tunnel_are_flows_labelled_with_how_they_come_in()
    {
        var p = Import("""
            networks:
              - {key: lan, name: LAN, subnet: "192.168.7.0/24"}
            internet: {}
            host:
              name: "docker1"
              type: "Docker host"
              ip: "192.168.7.16"
            stacks:
              - name: "PUBLIC"
                guests:
                  - {name: "Cloud", note: "files"}
                  - {name: "Photos", note: "albums"}
            public_routes:
              - {host: "cloud",  service: "Cloud",  what: "share links", pill: "tunnel"}
              - {host: "photos", service: "Photos", what: "albums",      pill: "tunnel"}
            """).Project;
        Assert.Equal(["Internet → Cloud [tunnel]", "Internet → Photos [tunnel]"], Links(p, LinkKind.Flow));
        Assert.Contains("Open to the internet (tunnel): share links", p.Nodes.OfType<ItemNode>().Single(i => i.Name == "Cloud").Notes);
    }

    [Fact]
    public void Without_an_internet_section_the_forwards_are_only_in_the_card()
    {
        var r = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "10.0.0.0/24"}
            devices:
              pi: {name: "pi", type: "server", ip: "10.0.0.2"}
            port_forwards:
              - {port: "22", proto: "TCP", to: "pi"}
            """);
        Assert.DoesNotContain(r.Project.Links, l => l.Kind == LinkKind.Flow);
        Assert.Equal("22", Assert.Single(Card(r.Project, "Open to the internet")!.Rows).Key);
        Assert.True(Says(r, "no internet section"));
    }

    [Fact]
    public void The_old_media_pipeline_becomes_flows_in_the_order_the_old_tool_drew_it()
    {
        var r = Import(OldShape);
        var p = r.Project;
        var flows = Links(p, LinkKind.Flow).Where(x => !x.StartsWith("Internet", StringComparison.Ordinal)).ToList();
        Assert.Equal(
        [
            "Seerr → arr stack [request]",          // Prowlarr runs in the arr stack too: no arrow from it to itself
            "arr stack → qBittorrent [grab]",
            "qBittorrent → Fast [download]",        // a share is the pool its "pool" text names
            "Fast → Bulk [import]",
            "Bulk → Jellyfin [library]",
            "arr stack → Bulk [Media share]",       // who mounts a share, unless they are linked already
            "arr stack → Fast [Torrents share]",
            "Tube → Fast [Torrents share]",
        ], flows);
        Assert.Null(Note(p, "Media pipeline"));
        Assert.False(Says(r, "draw its steps"));
        Assert.True(Says(r, "Media pipeline steps as Flow links: 5"));
        Assert.True(Says(r, "Mounts as Flow links from the host to the share: 3"));
        Assert.True(Says(r, "Made 12 links besides the cables"));
    }

    [Fact]
    public void A_media_pipeline_that_lists_its_links_becomes_a_card_with_boxes_and_arrows()
    {
        // the old tool's last shape: who connects to whom in links (a_b: the lines of the why), entries outside the lab, a footnote
        const string links = """
                links:
                  users_seerr: ["request"]
                  seerr_arrs: ["adds the", "request"]
                  arrs_qbit: ["sends torrent"]
                  qbit_torrents: ["writes"]
                  prowlarr_net: ["searches"]
                  nothing_here: ["?"]
                footnote: "made up"
            """;
        const string outside = """
                  users:    {name: "users", sub: "browser"}
                  indexers: {name: "indexer sites", sub: "torrent + Usenet"}
            """;
        var yaml = OldShape.Replace("      - {name: \"Radarr\", ip: \".54\"}\n", "      - {name: \"Radarr\", ip: \".54\"}\n" + links + "\n")
            .Replace("    nodes:\n", "    nodes:\n" + outside + "\n");
        var r = Import(yaml);
        var p = r.Project;
        var card = Card(p, "Media pipeline")!;
        Assert.Equal("made up", card.Footer);
        var boxes = p.Children(card.Id).OfType<ItemNode>().ToList();
        Assert.Equal(["users", "indexer sites", "Seerr", "Prowlarr", "Jellyfin", "qBittorrent", "Media share", "Torrents share", "*arr apps"], boxes.Select(b => b.Name));
        // outside the lab dotted, shares dashed; a box that is an item of the file stands for it, one that runs in it doesn't
        Assert.Equal(BoxBorder.Dotted, boxes[0].Border);
        Assert.Equal(BoxBorder.Dashed, boxes[6].Border);
        Assert.Equal("Seerr", p.Find(boxes[2].Of!)!.DisplayName);
        Assert.Null(boxes[3].Of);
        Assert.Equal(["Sonarr", "Radarr"], boxes[8].Rows.Select(x => x.Name));
        // an arrow per link between the boxes, the lines of its text as one label; no flows between the lab's own items
        Assert.Equal(["users → Seerr [request]", "Seerr → *arr apps [adds the request]", "*arr apps → qBittorrent [sends torrent]",
                      "qBittorrent → Torrents share [writes]", "Prowlarr → indexer sites [searches]"],
            Links(p, LinkKind.Flow).Where(x => !x.StartsWith("Internet", StringComparison.Ordinal)));
        Assert.True(Says(r, "Left out these links of the media pipeline, because their key doesn't name two of its entries: nothing_here."));
        // boxes are no second copy of the lab's items: not in the inventory
        Assert.DoesNotContain(Inventory.Rows(p), row => boxes.Any(b => b.Id == row.Id));
    }

    [Fact]
    public void A_pipeline_without_media_apps_stays_a_note()
    {
        var r = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "10.9.0.0/24"}
            hosts:
              - {name: "k1", type: "server", ip: "10.9.0.5", apps: [{name: "Resolver"}]}
            media_pipeline:
              nodes:
                dns: {name: "Resolver", role: "DNS", ip: "10.9.0.53"}
                zone: {name: "Zone server", role: "ZONE"}
              gateways:
                - {name: "edge-gw", ip: "10.9.0.10"}
            """);
        Assert.DoesNotContain(r.Project.Links, l => l.Kind == LinkKind.Flow);
        var note = Note(r.Project, "Media pipeline")!.Text;
        Assert.Contains("Resolver · DNS · 10.9.0.53", note);
        Assert.Contains("edge-gw · 10.9.0.10", note);
        Assert.True(Says(r, "its steps are not apps the import can put in order"));
    }

    /// <summary>A fork's pipeline: a list of steps, each with the host it runs on and the arrow to the next.</summary>
    private const string StepShape = """
        vlans:
          - {key: lan, name: LAN, subnet: "192.168.3.0/24"}
        router: {name: "home-router", type: "router · Wi-Fi", ip: "192.168.3.1"}
        ssids:
          - {name: "Nest", redacted: "Home", ap: "home-router"}
          - {name: "Nest 5G", redacted: "Home 5G", ap: "home-router"}
        hosts:
          - key: grey
            name: "grey"
            type: "server"
            ip: "192.168.3.10"
            link: {kind: wired, speed: "100M"}
            apps:
              - {name: "Finder", note: "indexers"}
              - {name: "Series"}
              - {name: "Movies"}
              - {name: "Log agent"}
            mounts: ["Library", "Incoming"]
          - key: pink
            name: "pink"
            type: "server"
            ip: "192.168.3.11"
            link: {kind: wired}
            apps:
              - {name: "Player"}
              - {name: "Log agent"}
            mounts: ["Library", "Audiobooks"]
          - key: box
            name: "Storage box"
            type: "NAS"
            ip: "192.168.3.20"
            volumes:
              - {name: vol1, size: "4 TB", shares: ["Library", "Incoming"]}
            apps:
              - {name: "Fetcher", note: "downloads"}
          - key: lap
            name: "lap"
            type: "dev laptop"
            ip: "192.168.3.40"
            link: {kind: wifi, ssid: "Nest 5G", extra: "+ USB stick"}
        media_pipeline:
          - {name: "Finder",          where: "grey",  arrow: "search"}
          - {name: "Series · Movies", where: "grey",  arrow: "grab"}
          - {name: "Fetcher",         where: "Storage box", arrow: "save"}
          - {name: "Unpacker",        where: "somewhere"}
          - {name: "Library",         where: "NFS share", share: true, arrow: "library"}
          - {name: "Player",          where: "pink"}
        """;

    [Fact]
    public void A_list_of_steps_becomes_a_chain_of_flows_labelled_with_the_arrows()
    {
        var r = Import(StepShape);
        var p = r.Project;
        var flows = Links(p, LinkKind.Flow);
        Assert.Contains("Finder → Series [search]", flows);              // a step naming two apps links both
        Assert.Contains("Finder → Movies [search]", flows);
        Assert.Contains("Series → Fetcher [grab]", flows);
        Assert.Contains("Movies → Fetcher [grab]", flows);
        Assert.Contains("Fetcher → vol1 [save]", flows);                 // over the step that names nothing; the share is its pool's row
        Assert.Contains("vol1 → Player [library]", flows);
        var note = Note(p, "Media pipeline")!.Text;
        Assert.Contains("Unpacker", note);
        Assert.DoesNotContain("Finder", note);
        Assert.True(Says(r, "Kept these steps of the media pipeline in a note, because nothing in the file goes by their name: Unpacker."));
    }

    [Fact]
    public void Mounts_become_flows_to_the_pool_and_what_names_nothing_stays_a_field()
    {
        var r = Import(StepShape);
        var p = r.Project;
        var flows = Links(p, LinkKind.Flow);
        Assert.Contains("grey → vol1 [Library, Incoming]", flows);       // one link per pool, the shares as its label
        Assert.Contains("pink → vol1 [Library]", flows);
        var pink = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "pink");
        Assert.Equal("Audiobooks", Assert.Single(pink.Fields!, f => f.Name == "mounts").Value);
        Assert.DoesNotContain(p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "grey").Fields ?? [], f => f.Name is "mounts" or "link");
    }

    [Fact]
    public void Hosts_marked_wifi_get_a_wifi_link_from_the_ssid_and_wired_ones_a_cable()
    {
        var r = Import(StepShape);
        var p = r.Project;
        // Wi-Fi from the device that sends the SSID, labelled with it; what else the link says stays a field
        Assert.Equal(["home-router → lap [Nest 5G]"], Links(p, LinkKind.Wireless));
        var lap = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "lap");
        Assert.Equal("extra: + USB stick", Assert.Single(lap.Fields!, f => f.Name == "link").Value);
        // wired: a cable to the only router, with the speed the file gives
        var cables = p.Links.Where(l => l.Kind == LinkKind.Cable).ToList();
        Assert.Equal("100M", Assert.Single(cables, c => c.B.Node == "grey").Speed);
        Assert.Equal("", Assert.Single(cables, c => c.B.Node == "pink").Speed);
        Assert.All(cables, c => Assert.Equal("router", c.A.Node));
        Assert.True(Says(r, "Cabled the hosts the old file marks as wired or connected to a device"));
        Assert.True(Says(r, "grey → home-router"));
    }

    [Fact]
    public void A_connection_text_cables_the_host_to_the_named_port()
    {
        var p = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "172.20.0.0/16"}
            gateway:
              name: "Edge 5"
              type: "router"
              ip: "172.20.0.1"
              ports:
                lan0: "Node A"
                lan1: "Free"
            sw:
              name: "Office GS108"
              type: "switch"
              ports:
                - {port: 1, to: "Free"}
                - {port: 2, to: "a workstation"}
            nodes:
              - {name: "Node A", type: "server", ip: "172.20.1.1", connection: "Edge 5 lan0"}
              - {name: "Node B", type: "server", ip: "172.20.1.2", connection: "Edge 5 lan1"}
              - {name: "Node C", type: "server", ip: "172.20.1.3", connection: "GS108 port 2"}
            """).Project;
        Assert.Equal("gateway", p.LinkAt("node-b", "eth0")!.Other("node-b", "eth0")!.Node);
        Assert.Equal("lan1", p.LinkAt("node-b", "eth0")!.Other("node-b", "eth0")!.Port);
        Assert.Equal("2", p.LinkAt("node-c", "eth0")!.Other("node-c", "eth0")!.Port);
        // Node A was cabled by the router's port list already: one cable, and the connection is not kept as a field
        Assert.Single(p.Links, l => l.Touches("node-a"));
        Assert.DoesNotContain(p.Find("node-a")!.Fields ?? [], f => f.Name == "connection");
    }

    [Fact]
    public void A_mesh_access_point_or_a_wifi_uplink_gets_a_wifi_link_from_the_router()
    {
        var p = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.9.0/24"}
            internet: {}
            gw:
              name: "Gate"
              type: "gateway"
              model: "Example GW · Wi-Fi 7"
              ip: "192.168.9.1"
            devices:
              aps: {name: "Gate mesh", type: "access points", model: "3× satellites", os: "wireless uplink · 6 GHz", ip: "192.168.9.60"}
              laptop:
                name: "box"
                type: "server"
                ip: "192.168.9.16"
                hw:
                  - {label: "NETWORK", value: "Wi-Fi 5 · wlan0", sub: "the uplink, no ethernet here"}
              desk: {name: "desk", type: "workstation", model: "Wi-Fi 6 card", ip: "192.168.9.30", note: "PoE uplink"}
            """).Project;
        Assert.Equal(["Gate → Gate mesh [mesh]", "Gate → box"], Links(p, LinkKind.Wireless));
    }

    [Fact]
    public void Backup_steps_and_jobs_become_flows()
    {
        var r = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.4.0/24"}
            internet:
              cloud_services:
                - {name: "Offsite drive", note: "encrypted copy"}
                - {name: "Object store"}
            host: {name: "srv", type: "Docker host", ip: "192.168.4.2"}
            stacks:
              - name: "Tools"
                guests:
                  - {name: "Backup UI"}
                  - {name: "Database"}
            backups:
              title: "BACKUPS"
              steps:
                - {name: "02:00 dumps", note: "every database"}
                - {name: "Backup UI", note: "restic"}
                - {name: "rclone", note: "encrypted"}
                - {name: "Offsite drive"}
            """);
        var p = r.Project;
        Assert.Equal(["Backup UI → Offsite drive [rclone]"], Links(p, LinkKind.Flow));   // the step in between is the label
        Assert.Contains("02:00 dumps", Note(p, "Backups")!.Text);
        Assert.True(Says(r, "Backups as Flow links: 1"));
        Assert.False(Says(r, "Skipped the unknown section \"backups\""));

        var jobs = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.4.0/24"}
            internet:
              cloud_services:
                - {name: "Object store"}
            devices:
              nas: {name: "nas", type: "NAS", ip: "192.168.4.5"}
            backups:
              - {name: "nightly", from: "nas", to: "Object store"}
              - {name: "weekly", from: "nas", to: "Tape robot"}
            """);
        Assert.Equal(["nas → Object store [nightly]"], Links(jobs.Project, LinkKind.Flow));
        Assert.True(Says(jobs, "names nothing in the file: weekly · nas → Tape robot."));
    }

    [Fact]
    public void Other_link_texts_stay_fields()
    {
        var r = Import("""
            vlans:
              - {key: lan, name: LAN, subnet: "10.2.0.0/24"}
            internet: {backup: "5G · data SIM"}
            isp: {name: "Box", type: "ISP router", ip: "10.2.0.254", link: "10G SFP+"}
            """);
        var p = r.Project;
        Assert.Equal("10G SFP+", Assert.Single(p.Nodes.OfType<DeviceNode>().Single().Fields!, f => f.Name == "link").Value);
        Assert.Equal("5G · data SIM", Assert.Single(p.Nodes.OfType<InternetNode>().Single().Fields!, f => f.Name == "backup").Value);
        Assert.False(Says(r, "Made"));
    }
}
