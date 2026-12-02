using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Tests;

/// <summary>Phase 3 review: bundles, chips reached from the side, no two links on one stretch, labels clear of cards.</summary>
public class LinkRoutingTests
{
    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions { Editor = true });

    internal static Connect Link(LinkKind kind, string a, string b, string id, string? label = null, string? vlan = null) =>
        new() { Link = new Link { Id = id, Kind = kind, A = new(a), B = new(b), Label = label, Vlan = vlan } };

    /// <summary>A router with Wi-Fi above a switch, three clients below it, a NAS with Docker chips and a VPS (lab A, small).</summary>
    internal static Project Lab(bool placed = true)
    {
        double? X(double v) => placed ? v : null;
        var p = new Project { Vlans = [new Vlan { Id = "lan", Name = "LAN", Color = "#58a6ff" }] }.Run(
            new AddNode { Node = new DeviceNode { Id = "fritz", Role = "isp", Name = "fritz", Type = "router", Model = "FRITZ!Box 7590", X = X(400), Y = X(0), Ssids = [new Ssid { Name = "Home", Vlan = "lan" }] } },
            new AddNode { Node = new DeviceNode { Id = "switch", Role = "switch", Name = "switch", Type = "switch", Model = "TL-SG105", X = X(400), Y = X(300), ShowPortRow = true, Ports = [new Port { Id = "p1" }, new Port { Id = "p2" }] } },
            new AddNode { Node = new DeviceNode { Id = "laptop", Role = "other", Name = "laptop", Type = "client", X = X(200), Y = X(600) } },
            new AddNode { Node = new DeviceNode { Id = "phones", Role = "other", Name = "phones", Type = "client", X = X(500), Y = X(600) } },
            new AddNode { Node = new DeviceNode { Id = "printer", Role = "other", Name = "printer", Type = "printer", X = X(800), Y = X(600) } },
            new AddNode { Node = new DeviceNode { Id = "nas", Role = "nas", Name = "nas", Type = "NAS", Model = "Synology DS220+", Ip = "192.168.1.3", Os = "DSM 7.2", X = X(1400), Y = X(700) } },
            new AddNode { Node = new ZoneNode { Id = "docker", Parent = "nas", Name = "Docker", Columns = 1 } },
            new AddNode { Node = new ItemNode { Id = "jellyfin", Parent = "docker", Name = "jellyfin", Type = "DOCKER" } },
            new AddNode { Node = new ItemNode { Id = "immich", Parent = "docker", Name = "immich", Type = "DOCKER" } },
            new AddNode { Node = new ItemNode { Id = "vw", Parent = "docker", Name = "vaultwarden", Type = "DOCKER" } },
            new AddNode { Node = new DeviceNode { Id = "vps", Role = "cloud", Name = "vps", Type = "cloud", X = X(1400), Y = X(0) } },
            new AddNode { Node = new ItemNode { Id = "caddy", Parent = "vps", Name = "Caddy", Type = "APP" } },
            new AddNode { Node = new DeviceNode { Id = "ups", Role = "ups", Name = "ups", Type = "UPS", X = X(400), Y = X(1100) } },
            Link(LinkKind.Wireless, "fritz", "laptop", "w1", "Home", "lan"),
            Link(LinkKind.Wireless, "fritz", "phones", "w2", "Home", "lan"),
            Link(LinkKind.Wireless, "fritz", "printer", "w3", "Home", "lan"),
            Link(LinkKind.Flow, "caddy", "immich", "photos", "photos"),
            Link(LinkKind.Flow, "caddy", "vw", "vault", "vault"));
        return p;
    }

    [Fact]
    public void Wi_fi_to_several_clients_shares_one_trunk_with_one_label_off_the_cards()
    {
        var l = Layout(Lab());
        var w = l.Links.Where(x => x.Link.Kind == LinkKind.Wireless).ToList();
        Assert.Equal(3, w.Count);
        Assert.Single(w.Select(x => x.A.Point).Distinct());                       // they leave together
        // they run together for a while: one trunk, fanning out later
        Assert.All(w.Skip(1), x => Assert.True(SharedLength(w[0].Points, x.Points) > 40, $"{x.Link.Id} has no trunk in common"));
        var labelled = Assert.Single(w, x => x.Label is not null);                 // "Home" once
        Assert.All(w.Where(x => x != labelled), x => Assert.True(x.LabelPlaced));
        var spot = labelled.Label!.Value;
        var box = new Rect(spot.X - (spot.Anchor == "middle" ? 30 : spot.Anchor == "end" ? 60 : 0), spot.Y - 13.5, 60, 19.5);
        Assert.All(l.Nodes.Values, n => Assert.False(n.Bounds.Intersects(box), $"label on {n.Node.Id}"));
        // the card's SSID list says "Home" once, the three links once between them
        Assert.Equal(2, Count(SvgExporter.Export(Lab(), new ExportOptions { Redacted = false }), ">Home</text>"));
    }

    [Fact]
    public void A_flow_into_a_chip_comes_in_from_the_side_and_crosses_no_chip_or_card_text()
    {
        var l = Layout(Lab());
        var nas = l.Nodes["nas"];
        var chips = nas.Regions.Where(r => r.Kind == "item").ToDictionary(r => r.Id, r => nas.Abs(r.Rect));
        var text = nas.Regions.Where(r => r.Kind == "block").Select(r => nas.Abs(r.Rect)).ToList();
        foreach (var id in new[] { "photos", "vault" })
        {
            var rl = l.Links.Single(x => x.Link.Id == id);
            var target = rl.Link.B.Node;
            var (p, q) = (rl.Points[^2], rl.Points[^1]);
            Assert.True(Math.Abs(p.Y - q.Y) < 0.01, $"{id}: last stretch not horizontal");
            Assert.True(Math.Abs(q.X - chips[target].X) < 0.6 || Math.Abs(q.X - chips[target].Right) < 0.6, $"{id}: arrow not on the chip's edge");
            foreach (var (other, r) in chips.Where(c => c.Key != target))
                Assert.False(Crosses(rl.Points, r), $"{id} crosses {other}");
            Assert.All(text, r => Assert.False(Crosses(rl.Points, r), $"{id} crosses card text at {r}"));
        }
    }

    [Fact]
    public void Two_links_between_the_same_cards_never_share_a_stretch()
    {
        var p = Lab().Run(
            Link(LinkKind.Power, "ups", "nas", "p1", "outlet 1"),
            Link(LinkKind.Power, "ups", "nas", "p2", "outlet 2"),
            Link(LinkKind.Flow, "ups", "nas", "usb", "USB signal"),
            Link(LinkKind.Flow, "fritz", "nas", "f1", "a"),
            Link(LinkKind.Flow, "fritz", "nas", "f2", "b"));
        var l = Layout(p);
        var links = l.Links.Where(x => x.Link.Kind != LinkKind.Cable).ToList();
        foreach (var x in links)
            foreach (var y in links.Where(y => y != x && string.CompareOrdinal(x.Link.Id, y.Link.Id) < 0))
            {
                if (x.Link.Kind == y.Link.Kind && x.Link.A == y.Link.A && x.Link.Label == y.Link.Label && x.Link.Vlan == y.Link.Vlan) continue;   // a bundle
                Assert.True(SharedLength(x.Points, y.Points) < 1, $"{x.Link.Id} and {y.Link.Id} share a stretch");
                Assert.NotEqual(x.B.Point, y.B.Point);
            }
    }

    [Fact]
    public void Devices_on_wi_fi_only_start_in_their_access_points_row()
    {
        var p = AutoPlace.Apply(Lab(placed: false));
        var fritz = p.Find("fritz")!;
        var row = new[] { "laptop", "phones", "printer" }.Select(id => p.Find(id)!).ToList();
        Assert.All(row, n => Assert.Equal(fritz.Y, n.Y));
        Assert.All(row, n => Assert.True(n.X > fritz.X));
        Assert.True(p.Find("switch")!.Y > fritz.Y);   // the switch still goes below
    }

    private static bool Crosses(IReadOnlyList<Pt> pts, Rect r)
    {
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            var hit = Math.Abs(p.Y - q.Y) < 0.01
                ? p.Y > r.Y + 0.5 && p.Y < r.Bottom - 0.5 && Math.Max(p.X, q.X) > r.X + 0.5 && Math.Min(p.X, q.X) < r.Right - 0.5
                : p.X > r.X + 0.5 && p.X < r.Right - 0.5 && Math.Max(p.Y, q.Y) > r.Y + 0.5 && Math.Min(p.Y, q.Y) < r.Bottom - 0.5;
            if (hit) return true;
        }
        return false;
    }

    private static double SharedLength(IReadOnlyList<Pt> a, IReadOnlyList<Pt> b)
    {
        double len = 0;
        for (var i = 0; i < a.Count - 1; i++)
            for (var j = 0; j < b.Count - 1; j++)
            {
                var (p, q, u, v) = (a[i], a[i + 1], b[j], b[j + 1]);
                var h1 = Math.Abs(p.Y - q.Y) < 0.01;
                if (h1 != (Math.Abs(u.Y - v.Y) < 0.01) || (h1 ? Math.Abs(p.Y - u.Y) > 2 : Math.Abs(p.X - u.X) > 2)) continue;
                var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
                len += Math.Max(0, Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)));
            }
        return len;
    }

    private static int Count(string s, string part) => (s.Length - s.Replace(part, "").Length) / part.Length;
}
