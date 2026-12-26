using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>Internet cloud, title, VLAN table and legend.</summary>
internal sealed class PanelRenderer(Draw d)
{
    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;

    public NodeLayout Internet(InternetNode n)
    {
        const double w = 340, cx = 170, cy = 86, bottom = cy + 58;
        var g = d.Group("node internet");
        (double dx, double dy, double r)[] blobs = [(-95, 18, 42), (-45, -8, 56), (25, -18, 62), (90, 6, 48), (130, 26, 30), (-130, 30, 28)];
        foreach (var (dx, dy, r) in blobs)
            g.Add(new SvgEl("circle").A("cx", cx + dx).A("cy", cy + dy).A("r", r + 2.5).A("fill", T.CloudEdge));
        g.Add(d.Fill(cx - 150, cy + 12, 300, 46, T.CloudEdge, 23));
        foreach (var (dx, dy, r) in blobs)
            g.Add(new SvgEl("circle").A("cx", cx + dx).A("cy", cy + dy).A("r", r).A("fill", T.CloudFill));
        g.Add(d.Fill(cx - 147.5, cy + 14.5, 295, 41, T.CloudFill, 20.5));
        g.Add(d.Text(cx, cy + 14, n.Name, 26, T.Text, 600, "middle", maxWidth: 280));
        g.Add(d.Text(cx, cy + 40, n.Note, 13, T.Muted, 400, "middle", maxWidth: 280));
        var h = bottom;
        if (n.Down is not null || n.Up is not null)
        {
            if (n.Down is not null) g.Add(d.Label(cx - 10, bottom + 22, "↓ " + n.Down, "#c3cdd9", 12, "end", true));
            if (n.Up is not null) g.Add(d.Label(cx + 10, bottom + 22, "↑ " + n.Up, "#c3cdd9", 12, "start", true));
            h = bottom + 32;
        }
        var ports = new Dictionary<string, PortAnchor>();
        for (var i = 0; i < n.Ports.Count; i++)
        {
            var x = cx + (i - (n.Ports.Count - 1) / 2.0) * 54;
            ports[n.Ports[i].Id] = new PortAnchor(n.Ports[i].Id, new Pt(x, 4), new Pt(x, bottom), false);
        }
        var nameW = Math.Min(d.Width(n.Name, 26, 600), 280);
        return new NodeLayout { Node = n, Width = w, Height = h, Element = g, Ports = ports, Name = new Rect(cx - nameW / 2 - 8, cy - 14, nameW + 16, 36) };
    }

    public NodeLayout Title(TitleNode n)
    {
        var m = Ctx.Project.Meta;
        var g = d.Group("node title");
        g.Add(d.Text(0, 46, m.Title, 46, T.Text, 700, ls: -0.5));
        var w = d.Width(m.Title, 46, 700, ls: -0.5);
        var labels = m.Labels.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var line = string.Join("  ·  ", labels);
        if (labels.Count > 0) g.Add(d.Text(2, 82, line, 16, T.Muted, 500));
        var lw = labels.Count > 0 ? 2 + d.Width(line, 16, 500) : 0;
        return new NodeLayout { Node = n, Width = Math.Max(Math.Max(w, lw), 200), Height = labels.Count > 0 ? 92 : 60, Element = g };
    }

    public NodeLayout Note(NoteNode n)
    {
        var size = Math.Clamp(n.Size, 12, 48);
        var lines = (n.Text.Length == 0 ? " " : n.Text).Replace("\r", "").Split('\n');
        var lineH = Math.Round(size * 1.4);
        var pad = n.Boxed ? 16.0 : 0;
        var textW = lines.Max(l => d.Width(l, size, 500));
        var w = Math.Max(n.W ?? 0, textW + pad * 2);
        var h = lines.Length * lineH + pad * 2 - (lineH - size * 1.15);
        var g = d.Group("node note");
        if (n.Boxed) g.Add(d.Rect(0, 0, w, h, rx: 12, fill: T.Panel, stroke: T.Border, sw: 1.4));
        else g.Add(d.Fill(0, 0, w, h, "transparent"));   // keeps the whole note clickable
        for (var i = 0; i < lines.Length; i++)
            g.Add(d.Text(pad, pad + size + i * lineH - size * 0.15, lines[i], size, n.Boxed ? T.Text : T.Muted, 500, maxWidth: w - pad * 2));
        // its name: the first line
        var first = Math.Max(Math.Min(d.Width(lines[0], size, 500), w - pad * 2), 24);
        return new NodeLayout { Node = n, Width = w, Height = h, Element = g, Name = new Rect(pad - 4, pad - 4, first + 8, size * 1.15 + 8) };
    }

    public NodeLayout Area(AreaNode n)
    {
        var w = Math.Max(n.W ?? 600, 120);
        var h = Math.Max(n.H, 40);
        var color = n.Vlan is not null ? Ctx.VlanColor(n.Vlan) : T.Faint;
        var g = d.Group("node area");
        g.Add(d.Rect(0, 0, w, h, rx: 16, fill: color + "0a", stroke: color + "99", sw: 1.6, dash: n.Dashed ? "8 6" : null));
        g.Add(d.Text(20, 32, n.Name, 18, T.Text, 600, maxWidth: w - 40));
        g.Add(d.Text(20, 54, n.Note, 13, T.Muted, maxWidth: w - 40));
        var nameW = Math.Max(Math.Min(d.Width(n.Name, 18, 600), w - 40), 24);
        return new NodeLayout { Node = n, Width = w, Height = h, Element = g, Name = new Rect(12, 10, nameW + 16, 30) };
    }

    public NodeLayout VlanTable(VlanTableNode n)
    {
        var vlans = Ctx.Project.Vlans;
        var w = Math.Max(n.W ?? 0, 500);
        var h = 70 + Math.Max(1, vlans.Count) * 60;
        var g = d.Group("node vlan-table");
        g.Add(d.Rect(0, 0, w, h, rx: 14, fill: T.Panel, stroke: T.Border, sw: 1.4));
        g.Add(d.Text(20, 36, n.Title, 19, T.Text, 600));
        if (vlans.Count == 0)
            g.Add(d.Text(20, 90, Ctx.L("No networks yet"), 13, T.Faint));
        var anyTag = vlans.Any(v => !string.IsNullOrWhiteSpace(v.Tag));
        for (var i = 0; i < vlans.Count; i++)
        {
            var v = vlans[i];
            var y = 56 + i * 60;
            g.Add(d.Rect(14, y, w - 28, 52, rx: 9, fill: T.Chip, stroke: v.Color + "55", sw: 1));
            // an overlay network: dots instead of the bar, as on its members' cards
            if (v.Overlay)
                for (var k = 0; k < 3; k++) g.Add(new SvgEl("circle").A("cx", 18).A("cy", y + 12 + k * 14).A("r", 3.2).A("fill", v.Color));
            else g.Add(d.Fill(14, y, 6, 52, v.Color, 3));
            var nameX = anyTag ? 128 : 32;
            g.Add(d.Text(32, y + 22, v.Tag, 13, v.Color, 600, mono: true, maxWidth: 90));
            g.Add(d.Text(nameX, y + 22, v.Name, 15.5, T.Text, 600, maxWidth: w - 204 - nameX));
            g.Add(d.Text(w - 28, y + 22, v.Subnet, 13.5, T.Text, 500, "end", mono: true));
            if (v.Overlay)
            {
                // and how many members it has
                var members = Ctx.Project.Nodes.Count(n => n.OverlayIds.Contains(v.Id));
                var count = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    members == 1 ? Ctx.L("overlay · {0} member") : Ctx.L("overlay · {0} members"), members);
                if (v.Dhcp) count = $"{Commands.Dhcp.Text} · {count}";
                g.Add(d.Text(w - 28, y + 42, count, 12, v.Color, 500, "end"));
                g.Add(d.Text(32, y + 42, v.Note, 12, T.Muted, maxWidth: w - 76 - d.Width(count, 12, 500)));
            }
            else
            {
                if (v.Dhcp) g.Add(d.Text(w - 28, y + 42, Commands.Dhcp.Text, 12, T.Muted, 500, "end"));
                g.Add(d.Text(32, y + 42, v.Note, 12, T.Muted, maxWidth: w - (v.Dhcp ? 76 + d.Width(Commands.Dhcp.Text, 12, 500) : 60)));
            }
        }
        return new NodeLayout { Node = n, Width = w, Height = h, Element = g };
    }

    public NodeLayout Legend(LegendNode n)
    {
        var w = Math.Max(n.W ?? 0, 500);
        var vlanColors = Ctx.Project.Vlans.Select(v => v.Color).ToList();
        string Vc(int i) => vlanColors.Count > i ? vlanColors[i] : new[] { "#58a6ff", "#f0883e", "#3fb950", "#e3b341" }[i % 4];
        var info = LegendInfo.Of(Ctx.Project);
        var keys = n.Rows ?? (info.Used.Count > 0 ? info.Used : LegendInfo.AllKeys);
        string Text(string key) => n.Labels.TryGetValue(key, out var t) && !string.IsNullOrWhiteSpace(t) ? t
            : Ctx.Project.FindLinkType(LegendInfo.TypeOfKey(key)) is { } type ? type.Name   // the user's own word: not translated
            : Ctx.L(LegendInfo.DefaultText(key));
        const double tx = 162;

        (SvgEl? Sym, string? Text) Row(string key, double y) => key switch
        {
            "trunk" => (d.Trunk([new Pt(22, y), new Pt(72, y)], T.TrunkWidth("2.5G"), 0), Text(key)),
            "access" => (Access(y), Text(key)),
            "bond" => (BondSample(y), Text(key)),
            "console" => (d.Line([new Pt(22, y), new Pt(72, y)], T.Muted, 2, "5 5", 0, cap: "butt"), Text(key)),
            "logical" => (d.Line([new Pt(22, y), new Pt(72, y)], T.Muted, 1.8, "2 5", 0), Text(key)),
            "wireless" => (d.Line([new Pt(22, y), new Pt(72, y)], WifiColor(), 3, "0.1 6.5", 0), Text(key)),
            "powerline" => (d.Line([new Pt(22, y), new Pt(72, y)], PowerlineColor(), LinkRenderer.PowerlineWidth, LinkRenderer.PowerlineDash, 0), Text(key)),
            "power" or "flow" => (LinkSample(key, y), Text(key)),
            "overlay" => (d.OverlayDots(22, y, OverlaySample()), Text(key)),
            "speed" => (Speeds(y), null),
            "public" => (d.Text(22, y + 4.5, "app." + Ctx.ShownDomain, 12, T.Link, 500, mono: true, maxWidth: 136), Text(key)),
            "internal" => (d.Text(22, y + 4.5, Ctx.Sub(Ctx.Project.Meta.LocalName("name")), 12, Vc(0), 400, mono: true, op: 0.78, maxWidth: 136), Text(key)),
            "lan" => (d.Pill(22, y - 9, "LAN", T.Muted, 10, mono: true, pad: 5).El, Text(key)),
            "ticks" => (Ticks(y), Text(key)),
            _ when Ctx.Project.FindLinkType(LegendInfo.TypeOfKey(key)) is { } type =>
                (LinkRenderer.Typed(d, type, [new Pt(22, y), new Pt(72, y)], T.Panel), Text(key)),
            _ => (null, null),
        };

        // a Wi-Fi link's colour is its network's: the first one a Wi-Fi link uses, else the muted text colour
        string WifiColor() => Ctx.Project.Links.FirstOrDefault(l => l.Kind == LinkKind.Wireless && l.Vlan is not null) is { } w
            ? Ctx.VlanColor(w.Vlan) : T.Muted;

        // a powerline link's colour: that of the first one in the diagram, else the muted text colour
        string PowerlineColor() => Ctx.Project.Links.FirstOrDefault(l => l.Kind == LinkKind.Powerline) is { } pl
            ? LinkRenderer.LookOf(Ctx, pl).Color : T.Muted;

        // the overlay networks' own colours (up to three), or a sample
        IReadOnlyList<Vlan> OverlaySample() =>
            Ctx.Project.Vlans.Where(v => v.Overlay).Take(3).ToList() is { Count: > 0 } o ? o : [new Vlan { Id = "x", Name = "Tailscale", Color = "#39c5cf" }];

        // two cables side by side with the ring across them, as a bond is drawn (without its label)
        // in the look of the diagram's first bond (a trunk, or its network's colour)
        SvgEl BondSample(double y)
        {
            var g = d.Group();
            var trunk = Bonds.Of(Ctx.Project).FirstOrDefault() is { } b && LinkRenderer.LookOf(Ctx, b.Members[0]).Trunk;
            var color = trunk ? T.Trunk : Vc(0);
            foreach (var dy in new[] { -5.0, 5.0 })
                g.Add(trunk
                    ? d.Trunk([new Pt(22, y + dy), new Pt(72, y + dy)], T.TrunkWidth("1G"), 0)
                    : d.Line([new Pt(22, y + dy), new Pt(72, y + dy)], color, T.SpeedWidth("2.5G"), r: 0));
            return g.Add(d.Rect(42, y - 12, 10, 24, rx: 5, fill: "none", stroke: T.Background, sw: 4.5))
                .Add(d.Rect(42, y - 12, 10, 24, rx: 5, fill: "none", stroke: color, sw: 1.8));
        }

        // a short power or flow link, drawn by the link renderer so the plug and the arrow look the same as on the canvas
        SvgEl LinkSample(string key, double y) =>
            LinkRenderer.Sample(d, key == "power" ? LinkKind.Power : LinkKind.Flow, [new Pt(22, y), new Pt(72, y)]);

        SvgEl Access(double y)
        {
            var s = d.Group();
            for (var j = 0; j < 4; j++) s.Add(d.Line([new Pt(22 + j * 13, y), new Pt(31 + j * 13, y)], Vc(j), 3.6, r: 0, cap: "butt"));
            return s;
        }

        SvgEl Speeds(double y)
        {
            var s = d.Group();
            s.Add(d.Text(22, y + 4.5, Text("speed"), 12.5, T.Muted, maxWidth: tx - 30));
            var x0 = tx;
            foreach (var lbl in info.Speeds.Count > 0 ? info.Speeds : ["10G", "2.5G", "1G", "100M"])
            {
                s.Add(d.Line([new Pt(x0, y), new Pt(x0 + 26, y)], Vc(0), T.SpeedWidth(lbl), r: 0, cap: "butt"));
                s.Add(d.Text(x0 + 32, y + 4.5, lbl, 12, T.Text, 500, mono: true));
                x0 += 32 + d.Width(lbl, 12, 500, true) + 20;
            }
            return s;
        }

        SvgEl Ticks(double y)
        {
            var s = d.Group();
            for (var j = 0; j < 3; j++) s.Add(d.Fill(22 + j * 7, j == 0 ? y - 5 : y - 2, 5, j == 0 ? 8 : 5, Vc(j), 1));
            return s;
        }

        const double lr = 27;
        var h = 52 + Math.Max(1, keys.Count) * lr + 8;
        var g = d.Group("node legend");
        g.Add(d.Rect(0, 0, w, h, rx: 14, fill: T.Panel, stroke: T.Border, sw: 1.4));
        g.Add(d.Text(20, 36, n.Title, 19, T.Text, 600));
        for (var i = 0; i < keys.Count; i++)
        {
            var y = 66 + i * lr;
            var (sym, text) = Row(keys[i], y);
            g.Add(sym);
            g.Add(d.Text(tx, y + 4.5, text, 13, T.Muted, maxWidth: w - tx - 16));
        }
        return new NodeLayout { Node = n, Width = w, Height = h, Element = g };
    }
}
