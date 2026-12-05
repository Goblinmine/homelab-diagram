using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// The read tools run on both examples and on a lab of about 150 nodes without failing, and their answers stay small enough
/// for a model (get_overview under ~6k tokens). With HOMELAB_MCP_DUMP=dir set, every answer and SVG is written there to look at.
/// </summary>
public class McpReadToolsTests
{
    public static TheoryData<string> Labs() => ["small-lab.homelab.json", "example.homelab.json", "synthetic"];

    [Theory]
    [MemberData(nameof(Labs))]
    public void Read_tools_answer_on_every_node_and_stay_within_their_budget(string lab)
    {
        var p = lab == "synthetic" ? Synthetic() : ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", lab)));
        var ctx = new ToolContext(p) { FileName = lab == "synthetic" ? null : lab };
        var dump = Environment.GetEnvironmentVariable("HOMELAB_MCP_DUMP") is { Length: > 0 } dir ? Directory.CreateDirectory(Path.Combine(dir, lab)).FullName : null;
        // the SVGs to look at get the export's fonts, as the tab's do
        if (dump is not null)
            ctx = ctx with
            {
                Fonts = [.. new[] { ("Fira Sans", 400, "Regular"), ("Fira Sans", 500, "Medium"), ("Fira Sans", 600, "SemiBold"), ("Fira Sans", 700, "Bold"), ("Fira Code", 400, "Regular"), ("Fira Code", 500, "Medium") }
                    .Select(f => new FontFile(f.Item1, f.Item2, File.ReadAllBytes(Repo.Path_("src", "HomelabDiagram.App", "wwwroot", "fonts", $"{f.Item1.Replace(" ", "")}-{f.Item3}.woff2"))))],
            };
        string Ok(string tool, JsonObject? args, int budget)
        {
            var r = McpTools.Run(tool, args, ctx);
            Assert.True(r.Error is null, $"{tool} {args?.ToJsonString()}: {r.Error}");
            Assert.InRange(r.Text.Length, 1, budget);
            if (dump is not null) File.AppendAllText(Path.Combine(dump, tool + ".txt"), $"### {tool} {args?.ToJsonString()} ({r.Text.Length} chars)\n{r.Text}\n\n");
            return r.Text;
        }

        var overview = Ok("get_overview", null, 24_000);
        foreach (var n in p.Nodes.Where(n => n is DeviceNode or InternetNode or AreaNode || n.Parent is not null))
        {
            Assert.Contains(n.Id, overview);
            Ok("get_overview", new JsonObject { ["under"] = n.Id }, 24_000);
            Ok("get_node", new JsonObject { ["id"] = n.Id }, 16_000);
        }
        foreach (var l in p.Links) Ok("get_node", new JsonObject { ["id"] = l.Id }, 4_000);
        foreach (var v in p.Vlans) Ok("get_node", new JsonObject { ["id"] = v.Id }, 4_000);
        Assert.Contains("more lines", Ok("get_overview", new JsonObject { ["limit"] = 5 }, 24_000));
        foreach (var q in new[] { "lan", "docker", "public", p.Nodes.OfType<DeviceNode>().First().Name })
            Ok("find", new JsonObject { ["query"] = q }, 12_000);
        Ok("get_problems", null, 40_000);
        Assert.NotNull(McpTools.Run("get_node", new JsonObject { ["id"] = "no-such-thing" }, ctx).Error);

        // the whole diagram; two devices and an item (a nested id counts as its card), redacted
        var some = p.Nodes.OfType<DeviceNode>().Where(d => d.Ports.Count > 0).Take(2).Append<Node>(p.Nodes.OfType<ItemNode>().Last()).Select(n => (JsonNode)n.Id);
        var renders = new[] { ("render", (JsonObject?)null), ("render-ids", new JsonObject { ["ids"] = new JsonArray([.. some]), ["redacted"] = true }) };
        foreach (var (name, args) in renders)
        {
            var r = McpTools.Run("render", args, ctx);
            Assert.True(r.Error is null, r.Error);
            Assert.StartsWith("<svg", r.Svg);
            Assert.InRange(r.MaxPx, 1, McpTools.DefaultMaxPx);
            if (dump is null) continue;
            File.WriteAllText(Path.Combine(dump, name + ".svg"), r.Svg);
            File.WriteAllText(Path.Combine(dump, name + ".txt"), $"{args?.ToJsonString()}\nmaxPx {r.MaxPx}\n{r.Text}\n");
        }
    }

    /// <summary>
    /// A lab of about 150 nodes: an ISP box, a firewall, three switches, two access points, three Proxmox hosts with a zone of
    /// twelve guests each and a cluster over them, a NAS with Docker and a pool, two Pis, forty clients, twenty IoT devices,
    /// two UPSes, a VPS, and two broken references; placed by the editor's arrangement, in a room with a rack around the hosts.
    /// </summary>
    public static Project Synthetic()
    {
        var nodes = new List<Node>
        {
            new TitleNode { Id = "title" }, new VlanTableNode { Id = "networks" }, new LegendNode { Id = "legend" },
            new InternetNode { Id = "internet", Ports = [new Port { Id = "wan" }] },
        };
        var links = new List<Link>();
        var ip = 10;
        string Ip(string net) => $"10.0.{net switch { "lan" => 1, "10" => 10, "20" => 20, "30" => 30, _ => 40 }}.{ip++}";
        void Cable(string a, string pa, string b, string pb, string speed = "1G") =>
            links.Add(new Link { Id = $"{a}-{b}-{links.Count}", A = new(a, pa), B = new(b, pb), Speed = speed });
        void Add(string kind, string a, string b, string? label = null) => links.Add(new Link
        {
            Id = $"{kind}-{a}-{b}-{links.Count}",
            Kind = Enum.Parse<LinkKind>(kind, true),
            A = new(a),
            B = new(b),
            Label = label,
        });
        static ImmutableList<Port> Ports(int count, string? untagged = null) =>
            [.. Enumerable.Range(1, count).Select(i => new Port { Id = $"p{i}", Label = $"{i}", Untagged = untagged })];

        nodes.Add(new DeviceNode { Id = "isp", Role = "isp", Name = "fritz.box", Type = "router", Model = "FRITZ!Box 7590", Ip = "10.0.1.1", Vlan = "lan", ShowPortRow = true, Ports = [new Port { Id = "dsl" }, .. Ports(4, "lan")] });
        links.Add(new Link { Id = "line", Kind = LinkKind.Tunnel, A = new("internet", "wan"), B = new("isp", "dsl"), Label = "VDSL" });
        nodes.Add(new DeviceNode { Id = "fw", Role = "firewall", Name = "opnsense", Type = "firewall", Ip = "10.0.1.2", Trunk = true, ShowPortRow = true, Ports = [new Port { Id = "wan" }, .. Ports(6)] });
        Cable("isp", "p1", "fw", "wan");
        for (var s = 1; s <= 3; s++)
        {
            nodes.Add(new DeviceNode { Id = $"sw{s}", Role = "switch", Name = $"switch-{s}", Type = "switch", Model = "USW-24", Ip = Ip("10"), Trunk = true, ShowPortRow = true, Ports = Ports(24) });
            Cable("fw", $"p{s}", $"sw{s}", "p24", "10G");
        }
        for (var a = 1; a <= 2; a++)
        {
            nodes.Add(new DeviceNode
            {
                Id = $"ap{a}",
                Role = "ap",
                Name = $"ap-{a}",
                Type = "access point",
                Ip = Ip("10"),
                Trunk = true,
                Ports = [new Port { Id = "eth0" }],
                Ssids = [new Ssid { Name = "Home", Vlan = "lan" }, new Ssid { Name = "Things", Vlan = "30" }, new Ssid { Name = "Guests", Vlan = "40" }],
            });
            Cable("sw1", $"p{a}", $"ap{a}", "eth0");
        }
        var items = 0;
        void Item(string parent, string type, string name, string? itemIp = null, string? host = null) =>
            nodes.Add(new ItemNode { Id = $"{type.ToLowerInvariant()}-{++items}", Parent = parent, Type = type, Ref = type is "CT" or "VM" ? $"{100 + items}" : null, Name = name, Ip = itemIp, Host = host, Exposure = host is null ? null : "local" });
        for (var h = 1; h <= 3; h++)
        {
            nodes.Add(new DeviceNode { Id = $"pve{h}", Role = "server", Name = $"pve-{h}", Type = "server", Model = "Minisforum MS-01", Ip = Ip("20"), Trunk = true, Os = "Proxmox VE 9.1", Ports = Ports(2) });
            Cable("sw2", $"p{h}", $"pve{h}", "p1", "10G");
            nodes.Add(new ZoneNode { Id = $"pve{h}-guests", Parent = $"pve{h}", Name = "Guests", Vlan = "20", Columns = 3 });
            for (var g = 0; g < 12; g++) Item($"pve{h}-guests", g % 3 == 0 ? "VM" : "CT", $"guest-{h}-{g}", $".{h * 20 + g}", g % 4 == 0 ? $"app{h}{g}" : null);
        }
        nodes.Add(new DeviceNode { Id = "cluster", Role = "cluster", Name = "pve", Type = "Proxmox cluster", Members = ["pve1", "pve2", "pve3"] });
        nodes.Add(new ZoneNode { Id = "cluster-ha", Parent = "cluster", Name = "HA", Columns = 2 });
        for (var g = 0; g < 4; g++) Item("cluster-ha", "CT", $"ha-{g}");
        nodes.Add(new DeviceNode { Id = "nas", Role = "nas", Name = "vault", Type = "NAS", Model = "Synology DS923+", Ip = Ip("20"), Vlan = "20", Ports = Ports(2, "20") });
        Cable("sw2", "p10", "nas", "p1", "2.5G");
        nodes.Add(new ZoneNode { Id = "nas-docker", Parent = "nas", Name = "Docker", Columns = 2 });
        foreach (var app in new[] { "immich", "jellyfin", "paperless", "vaultwarden", "nextcloud", "gitea", "grafana", "prometheus", "uptime-kuma", "homepage" })
            Item("nas-docker", "DOCKER", app, host: app);
        nodes.Add(new ZoneNode { Id = "nas-storage", Parent = "nas", Name = "Storage", Columns = 1 });
        nodes.Add(new ItemNode { Id = "pool", Parent = "nas-storage", Type = "POOL", Name = "volume1", Note = "SHR · 4 × 8 TB", Rows = [new ItemRow { Name = "photo", Note = "SMB" }, new ItemRow { Name = "backup", Note = "NFS" }] });
        for (var i = 1; i <= 2; i++)
        {
            nodes.Add(new DeviceNode { Id = $"pi{i}", Role = "server", Name = $"pi-{i}", Type = "Raspberry Pi", Ip = Ip("lan"), Vlan = "lan", Overlays = ["ts"], Ports = [new Port { Id = "eth0", Untagged = "lan" }] });
            Cable("sw3", $"p{i}", $"pi{i}", "eth0");
            for (var a = 0; a < 3; a++) Item($"pi{i}", "DOCKER", $"svc-{i}-{a}");
        }
        for (var c = 1; c <= 40; c++)
        {
            var wired = c <= 18;
            nodes.Add(new DeviceNode
            {
                Id = $"client{c}",
                Role = c % 3 == 0 ? "workstation" : "other",
                Name = $"client-{c}",
                Type = c % 3 == 0 ? "laptop" : "phone",
                Ip = Ip("lan"),
                Vlan = "lan",
                Ports = wired ? [new Port { Id = "eth0", Untagged = "lan" }] : [],
            });
            if (wired) Cable(c <= 9 ? "sw3" : "sw1", $"p{c % 9 + 3}", $"client{c}", "eth0");
            else Add("wireless", c % 2 == 0 ? "ap1" : "ap2", $"client{c}", "Home");
        }
        for (var t = 1; t <= 20; t++)
        {
            nodes.Add(new DeviceNode { Id = $"iot{t}", Role = "iot", Name = $"plug-{t}", Type = "smart plug", Ip = Ip("30"), Vlan = "30" });
            Add("wireless", "ap1", $"iot{t}", "Things");
        }
        for (var u = 1; u <= 2; u++)
        {
            nodes.Add(new DeviceNode { Id = $"ups{u}", Role = "ups", Name = $"ups-{u}", Type = "UPS", Model = "APC Back-UPS 950" });
            foreach (var fed in u == 1 ? new[] { "pve1", "pve2", "pve3", "sw2" } : ["nas", "fw", "isp", "sw1"]) Add("power", $"ups{u}", fed, $"outlet {links.Count % 6 + 1}");
        }
        nodes.Add(new DeviceNode { Id = "vps", Role = "cloud", Name = "vps", Type = "VPS", Ip = "203.0.113.10", Overlays = ["ts"] });
        nodes.Add(new ItemNode { Id = "proxy", Parent = "vps", Type = "DOCKER", Name = "caddy", Host = "www", Exposure = "public" });
        Add("tunnel", "pi1", "vps", "WireGuard");
        Add("flow", "internet", "proxy", "443/tcp");
        Add("flow", "proxy", nodes.OfType<ItemNode>().First(i => i.Name == "immich").Id, "photos");
        Add("flow", "pool", "vps", "nightly backup");
        // something for get_problems: an item whose device is gone, a cable to a port that isn't there
        nodes.Add(new ItemNode { Id = "lost", Parent = "gone", Type = "APP", Name = "lost app" });
        Cable("sw3", "p99", "client1", "eth0");

        var p = AutoPlace.Apply(new Project
        {
            Meta = new Meta { Title = "Big lab", Labels = ["synthetic"], Domain = "example.com" },
            Vlans =
            [
                new Vlan { Id = "lan", Name = "LAN", Subnet = "10.0.1.0/24", Note = "trusted" },
                new Vlan { Id = "10", Tag = "VLAN 10", Name = "Management", Subnet = "10.0.10.0/24", Color = "#3fb950" },
                new Vlan { Id = "20", Tag = "VLAN 20", Name = "Servers", Subnet = "10.0.20.0/24", Color = "#f0883e" },
                new Vlan { Id = "30", Tag = "VLAN 30", Name = "IoT", Subnet = "10.0.30.0/24", Color = "#d29922", Note = "no internet" },
                new Vlan { Id = "40", Tag = "VLAN 40", Name = "Guest", Subnet = "10.0.40.0/24", Color = "#bc8cff" },
                new Vlan { Id = "ts", Tag = "tailnet", Name = "Tailscale", Subnet = "100.64.0.0/10", Color = "#39c5cf", Overlay = true },
            ],
            Nodes = [.. nodes],
            Links = [.. links],
        });

        // a room around everything and a rack around the Proxmox hosts
        var cards = new LayoutCache().Nodes(p, new RenderOptions { Editor = true });
        Rect Around(IEnumerable<string> ids, double pad)
        {
            var r = ids.Select(id => cards[id].Bounds).Aggregate(Rect.Union);
            return new Rect(r.X - pad, r.Y - Areas.Head, r.W + 2 * pad, r.H + Areas.Head + pad);
        }
        var room = Around(cards.Keys, 64);
        var rack = Around(["pve1", "pve2", "pve3"], 24);
        return p with
        {
            Nodes = p.Nodes.InsertRange(0,
            [
                new AreaNode { Id = "basement", Name = "Basement", Place = "room", X = room.X, Y = room.Y, W = room.W, H = room.H },
                new AreaNode { Id = "rack1", Name = "Rack 1", Place = "rack", Dashed = false, X = rack.X, Y = rack.Y, W = rack.W, H = rack.H },
            ]),
        };
    }
}
