using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;
using static HomelabDiagram.Core.Tests.LinkRoutingTests;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// Round 4: links ran 2–3 px from the cards they passed, so a card between two links looked framed (selected), and links of
/// different kinds shared their last stretch. Now a line keeps 12 px from a card, or takes the middle of a narrower gap.
/// </summary>
public class LinkClearanceTests
{
    private static DiagramLayout Layout(Project p) => new LayoutCache().Build(p, new RenderOptions { Editor = true });

    private static DeviceNode Box(string id, string role, double x, double y) =>
        new() { Id = id, Role = role, Name = id, Type = role, X = x, Y = y };

    /// <summary>A small real-world shape: a router, three clients side by side (48 px apart), a server below, a cloud service; the router
    /// and the cloud are above the gaps between the clients.</summary>
    private static Project Row(double gap = 48) => new Project { Vlans = [new Vlan { Id = "lan", Name = "LAN", Color = "#58a6ff" }] }.Run(
        new AddNode { Node = Box("isp", "isp", 900, 314) with { Ssids = [new Ssid { Name = "Home", Vlan = "lan" }] } },
        new AddNode { Node = Box("cloud", "cloud", 1200, 40) },
        new AddNode { Node = Box("desktop", "workstation", 744, 534) },
        new AddNode { Node = Box("laptop", "workstation", 989 + gap, 534) },
        new AddNode { Node = Box("phone", "other", 1219 + 2 * gap, 534) },
        new AddNode { Node = Box("server", "server", 620, 784) with { Os = "Ubuntu Server 26.04" } },
        new AddNode { Node = new ZoneNode { Id = "stacks", Parent = "server", Name = "Stacks", Columns = 3 } },
        new AddNode { Node = new ItemNode { Id = "site", Parent = "stacks", Name = "Portfolio", Type = "DOCKER", Column = 0 } },
        new AddNode { Node = new ItemNode { Id = "notes", Parent = "stacks", Name = "Karakeep", Type = "DOCKER", Column = 1 } },
        Link(LinkKind.Wireless, "isp", "server", "wifi", vlan: "lan"),
        Link(LinkKind.Tunnel, "cloud", "server", "tunnel", "tunnel · example.com"),
        Link(LinkKind.Flow, "cloud", "site", "to-site"));

    /// <summary>
    /// Stretches of links running beside a card closer than 12 px, outside it, other than in the middle of a gap between two
    /// cards narrower than 24 px.
    /// </summary>
    private static List<string> TooClose(DiagramLayout l)
    {
        var cards = l.Nodes.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, R: n.Bounds)).ToList();
        var found = new List<string>();
        foreach (var link in l.Links.Where(x => !x.Link.PortToPort))
            for (var i = 0; i < link.Points.Count - 1; i++)
            {
                var (p, q) = (link.Points[i], link.Points[i + 1]);
                var across = Math.Abs(p.Y - q.Y) < 0.01;
                var (a0, a1, at) = across ? (Math.Min(p.X, q.X), Math.Max(p.X, q.X), p.Y) : (Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y), p.X);
                foreach (var (id, r) in cards)
                {
                    var (lo, hi, b0, b1) = across ? (r.Y, r.Bottom, r.X, r.Right) : (r.X, r.Right, r.Y, r.Bottom);
                    var d = at < lo ? lo - at : at > hi ? at - hi : -1;
                    if (d < 0 || d >= 12 || Math.Min(a1, b1) - Math.Max(a0, b0) <= 0) continue;
                    // in a narrow gap: the card on the other side is as far away
                    var middle = cards.Any(c => c.Id != id && Math.Abs((across ? (at < lo ? at - c.R.Bottom : c.R.Y - at) : (at < lo ? at - c.R.Right : c.R.X - at)) - d) <= 1);
                    if (!middle) found.Add($"{link.Link.Id} runs {d:F0} px beside {id}");
                }
            }
        return found;
    }

    /// <summary>Pairs of links (not one bundle) running side by side closer than 8 px.</summary>
    private static List<string> Shared(DiagramLayout l)
    {
        var found = new List<string>();
        var links = l.Links.ToList();
        for (var i = 0; i < links.Count; i++)
            for (var j = i + 1; j < links.Count; j++)
            {
                var (a, b) = (links[i], links[j]);
                if (a.Link.Kind == b.Link.Kind && a.Link.A.Node == b.Link.A.Node && a.Link.Label == b.Link.Label) continue;   // a bundle
                for (var m = 0; m < a.Points.Count - 1; m++)
                    for (var n = 0; n < b.Points.Count - 1; n++)
                    {
                        var (p, q, u, v) = (a.Points[m], a.Points[m + 1], b.Points[n], b.Points[n + 1]);
                        var h1 = Math.Abs(p.Y - q.Y) < 0.01;
                        if (h1 != (Math.Abs(u.Y - v.Y) < 0.01) || (h1 ? Math.Abs(p.Y - u.Y) : Math.Abs(p.X - u.X)) >= 8) continue;
                        var (a0, a1, b0, b1) = h1 ? (p.X, q.X, u.X, v.X) : (p.Y, q.Y, u.Y, v.Y);
                        var overlap = Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1));
                        if (overlap > 1) found.Add($"{a.Link.Id} and {b.Link.Id} share {overlap:F0} px");
                    }
            }
        return found;
    }

    [Fact]
    public void Links_past_a_row_of_cards_keep_clear_of_them()
    {
        var l = Layout(Row());
        Assert.Empty(TooClose(l));
        Assert.Empty(Shared(l));
        // the laptop in the middle is not framed by the Wi-Fi link on one side and the tunnel on the other
        var laptop = l.Nodes["laptop"].Bounds;
        foreach (var id in new[] { "wifi", "tunnel" })
        {
            var pts = l.Links.Single(x => x.Link.Id == id).Points;
            var beside = Enumerable.Range(0, pts.Count - 1).Select(i => (P: pts[i], Q: pts[i + 1]))
                .Where(s => Math.Abs(s.P.X - s.Q.X) < 0.01 && Math.Max(s.P.Y, s.Q.Y) > laptop.Y && Math.Min(s.P.Y, s.Q.Y) < laptop.Bottom);
            Assert.All(beside, s => Assert.True(s.P.X <= laptop.X - 12 || s.P.X >= laptop.Right + 12, $"{id} at x {s.P.X}"));
        }
    }

    [Fact]
    public void A_box_straight_above_another_gets_a_straight_line_through_the_gap_between_the_cards_in_between()
    {
        var l = Layout(Row());
        var wifi = l.Links.Single(x => x.Link.Id == "wifi").Points;
        // the router is above the server, the clients in between: straight down through a gap, clear of both sides, into the
        // server's body (right of its tab)
        Assert.Equal(2, wifi.Count);
        Assert.Equal(wifi[0].X, wifi[1].X);
        var cards = new[] { "desktop", "laptop", "phone" }.Select(id => l.Nodes[id].Bounds).OrderBy(r => r.X).ToList();
        Assert.Contains(cards.Zip(cards.Skip(1)), g => wifi[0].X >= g.First.Right + 12 && wifi[0].X <= g.Second.X - 12);
        Assert.Equal(l.Nodes["server"].Y + l.Nodes["server"].BodyTop, wifi[1].Y);
    }

    [Fact]
    public void Through_a_narrow_gap_a_link_takes_its_middle()
    {
        // 20 px between the clients: too narrow for 12 px on both sides
        var l = Layout(Row(gap: 20));
        Assert.Empty(TooClose(l));
        Assert.Empty(Shared(l));
    }

    [Fact]
    public void The_labs_keep_clear_of_their_cards()
    {
        foreach (var p in new[] { Lab(), AutoPlace.Apply(Lab(placed: false)) })
        {
            var l = Layout(p);
            Assert.Empty(TooClose(l));
            Assert.Empty(Shared(l));
        }
    }
}
