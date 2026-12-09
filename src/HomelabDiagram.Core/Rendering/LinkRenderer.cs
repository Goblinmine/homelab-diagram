using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Links. Cables: width = link speed; trunks (tagged VLANs) are light with a dark core; access links use the VLAN colour.
/// Console: dashed grey. Tunnel: dotted, in its network's colour. Wi-Fi: round dots in its network's colour. Powerline: dash-dot,
/// in its network's colour (else its ports'). Power: a thin line
/// in the theme's power colour with a plug at the powered end. Flow: a thin line in the theme's flow colour with an arrow.
/// Links with an end inside a card are drawn over the cards with an outline in the background colour. The cables of a bond
/// (LACP) run side by side with a ring across them and one label for all.
/// </summary>
public static class LinkRenderer
{
    public sealed record Look(bool Trunk, string Color, double Width);

    public static Look LookOf(RenderContext ctx, Link c)
    {
        var t = ctx.Theme;
        switch (c.Kind)
        {
            case LinkKind.Power: return new Look(false, t.Power, 1.8);
            case LinkKind.Flow: return new Look(false, t.Flow, 1.6);
            case LinkKind.Wireless: return new Look(false, c.Vlan is not null ? ctx.VlanColor(c.Vlan) : t.Muted, 3);
            case LinkKind.Tunnel when c.Vlan is not null: return new Look(false, ctx.VlanColor(c.Vlan), t.SpeedWidth(c.Speed));
            case LinkKind.Powerline when c.Vlan is not null: return new Look(false, ctx.VlanColor(c.Vlan), PowerlineWidth);
        }
        var pa = PortOf(ctx.Project, c.A);
        var pb = PortOf(ctx.Project, c.B);
        var trunk = (pa?.Tagged.Count ?? 0) > 0 || (pb?.Tagged.Count ?? 0) > 0;
        var vlan = pa?.Untagged ?? pb?.Untagged;
        var color = trunk ? t.Trunk : vlan is not null ? ctx.VlanColor(vlan) : t.Unknown;
        if (c.Kind == LinkKind.Powerline) return new Look(false, color, PowerlineWidth);
        return new Look(trunk, color, trunk ? t.TrunkWidth(c.Speed) : t.SpeedWidth(c.Speed));
    }

    /// <summary>A powerline link's dash-dot (with round caps) and width: thinner than a cable, as every link that isn't one.</summary>
    public const string PowerlineDash = "11 6 0.1 6";
    public const double PowerlineWidth = 2.4;

    /// <summary>The word for a kind in class names and the legend ("cable", "power"…).</summary>
    public static string Key(LinkKind k) => k switch
    {
        LinkKind.Cable => "cable",
        LinkKind.Console => "console",
        LinkKind.Tunnel => "tunnel",
        LinkKind.Wireless => "wireless",
        LinkKind.Power => "power",
        LinkKind.Powerline => "powerline",
        _ => "flow",
    };

    private const double ArrowLen = 10, ArrowW = 9, Corner = 8;

    private static Port? PortOf(Project p, PortRef r) => p.Find(r.Node) switch
    {
        DeviceNode d => d.Ports.Find(x => x.Id == r.Port),
        InternetNode i => i.Ports.Find(x => x.Id == r.Port),
        _ => null,
    };

    /// <summary>The link itself: under the cards, or over them when an end is inside a card (<see cref="RoutedLink.Over"/>).</summary>
    public static SvgEl Render(RenderContext ctx, RoutedLink rc)
    {
        var d = new Draw(ctx);
        var t = ctx.Theme;
        var c = rc.Link;
        var look = LookOf(ctx, c);
        var g = d.Group(c.Kind is LinkKind.Cable or LinkKind.Console or LinkKind.Tunnel or LinkKind.Powerline ? "cable" : $"link link-{Key(c.Kind)}").A("data-cable", c.Id);
        var pts = rc.Points;
        var drawn = look.Width;
        if (rc.Over && pts.Count >= 2)
            g.Add(d.Line(pts, t.Background, look.Width + 5, r: Corner));   // readable on a card
        switch (c.Kind)
        {
            case LinkKind.Console:
                g.Add(d.Line(pts, t.Muted, 2, "5 5", cap: "butt"));
                break;
            case LinkKind.Tunnel:
                g.Add(d.Line(pts, look.Trunk ? t.Faint : look.Color, 1.8, "2 5", r: 0));
                break;
            case LinkKind.Wireless:
                if (!rc.Over) g.Add(d.Line(pts, t.Background, 7, r: Corner));   // knock-out where it crosses a cable
                g.Add(d.Line(pts, look.Color, 3, "0.1 6.5", r: Corner));
                break;
            case LinkKind.Powerline:
                if (!rc.Over) g.Add(d.Line(pts, t.Background, look.Width + 5, r: Corner));   // knock-out where it crosses a cable
                g.Add(d.Line(pts, look.Color, look.Width, PowerlineDash, r: Corner));
                break;
            case LinkKind.Power:
                if (!rc.Over) g.Add(d.Line(pts, t.Background, 6, r: Corner));
                g.Add(d.Line(Shorten(pts, 6), look.Color, look.Width, r: Corner));
                g.Add(Plug(d, pts, look.Color));
                break;
            case LinkKind.Flow:
                if (!rc.Over) g.Add(d.Line(pts, t.Background, 6, r: Corner));
                g.Add(d.Line(Shorten(pts, ArrowLen - 2), look.Color, look.Width, r: Corner));
                g.Add(Arrow(d, pts, look.Color, t.Background));
                break;
            default:
                g.Add(d.Line(pts, t.Background, look.Width + 6, cap: "butt"));   // knock-out where cables cross
                g.Add(look.Trunk ? d.Trunk(pts, look.Width) : d.Line(pts, look.Color, look.Width));
                break;
        }
        if (ctx.Options.Editor)
            g.Add(d.Line(pts, "transparent", Math.Max(14, drawn + 8)).A("class", "cable-hit"));
        return g;
    }

    /// <summary>A power or flow line with its plug or arrow, for the legend.</summary>
    public static SvgEl Sample(Draw d, LinkKind kind, IReadOnlyList<Pt> pts)
    {
        var t = d.Ctx.Theme;
        return kind == LinkKind.Power
            ? d.Group().Add(d.Line(Shorten(pts, 6), t.Power, 1.8, r: 0)).Add(Plug(d, pts, t.Power))
            : d.Group().Add(d.Line(Shorten(pts, ArrowLen - 2), t.Flow, 1.6, r: 0)).Add(Arrow(d, pts, t.Flow, t.Panel));
    }

    /// <summary>Direction of the last stretch (unit vector towards the end) and the end point.</summary>
    private static (Pt End, double Ux, double Uy) Last(IReadOnlyList<Pt> pts)
    {
        var (p, q) = (pts[^2], pts[^1]);
        var len = Math.Max(0.001, Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y)));
        return (q, (q.X - p.X) / len, (q.Y - p.Y) / len);
    }

    /// <summary>The line without its last <paramref name="by"/> px (where an arrow or a plug sits), when the last stretch is long enough.</summary>
    private static IReadOnlyList<Pt> Shorten(IReadOnlyList<Pt> pts, double by)
    {
        if (pts.Count < 2) return pts;
        var (p, q) = (pts[^2], pts[^1]);
        if (Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y) <= by * 2) return pts;
        var (end, ux, uy) = Last(pts);
        return [.. pts.Take(pts.Count - 1), new Pt(end.X - ux * by, end.Y - uy * by)];
    }

    private static string Poly(params Pt[] pts) =>
        "M" + string.Join(" L", pts.Select(q => $"{Draw.F(q.X)},{Draw.F(q.Y)}")) + " Z";

    /// <summary>Arrowhead at the end (flows point from a to b).</summary>
    private static SvgEl Arrow(Draw d, IReadOnlyList<Pt> pts, string color, string outline)
    {
        if (pts.Count < 2) return d.Group();
        var (tip, ux, uy) = Last(pts);
        var (nx, ny) = (-uy, ux);
        var bx = tip.X - ux * ArrowLen;
        var by = tip.Y - uy * ArrowLen;
        var path = Poly(tip, new Pt(bx + nx * ArrowW / 2, by + ny * ArrowW / 2), new Pt(bx - nx * ArrowW / 2, by - ny * ArrowW / 2));
        return d.Group().Add(d.Path(path, outline, outline, 3)).Add(d.Path(path, color));
    }

    /// <summary>A small plug at the powered end (b): a body across the line and two prongs into the card.</summary>
    private static SvgEl Plug(Draw d, IReadOnlyList<Pt> pts, string color)
    {
        if (pts.Count < 2) return d.Group();
        var (tip, ux, uy) = Last(pts);
        var (nx, ny) = (-uy, ux);
        Pt At(double along, double across) => new(tip.X - ux * along + nx * across, tip.Y - uy * along + ny * across);
        var g = d.Group();
        g.Add(d.Path(Poly(At(9, -5), At(9, 5), At(4, 5), At(4, -5)), color));
        foreach (var s in new[] { -2.4, 2.4 })
            g.Add(d.Path($"M{Draw.F(At(4, s).X)},{Draw.F(At(4, s).Y)} L{Draw.F(At(0.5, s).X)},{Draw.F(At(0.5, s).Y)}", stroke: color, sw: 1.6));
        return g;
    }

    private const double TagSize = 11, TagGap = 5, RingAlong = 5;

    /// <summary>The ring across a bond's cables and the bond's label beside it (below a horizontal stretch, right of a vertical one,
    /// or on the other side when a card is there, see <see cref="BondMark.LabelFlipped"/>).</summary>
    public static SvgEl BondRing(Draw d, BondMark b, string color)
    {
        var t = d.Ctx.Theme;
        var (w, h) = b.Horizontal ? (RingAlong, b.Across) : (b.Across, RingAlong);
        var g = d.Group("bond");
        g.Add(d.Rect(b.Center.X - w, b.Center.Y - h, 2 * w, 2 * h, rx: Math.Min(w, h), fill: "none", stroke: t.Background, sw: 4.5));
        g.Add(d.Rect(b.Center.X - w, b.Center.Y - h, 2 * w, 2 * h, rx: Math.Min(w, h), fill: "none", stroke: color, sw: 1.8));
        var (x, y, anchor) = b.LabelAt();
        g.Add(d.Label(x, y, b.Text, t.Muted, BondMark.LabelSize, anchor));
        return g;
    }

    /// <summary>
    /// How far a physical cable's speed tag reaches right of the cable's centre line (0 for other kinds and for an
    /// unknown speed, which have none). Uses the trunk width, the wider of the two, so the room doesn't depend on the other end's ports.
    /// </summary>
    public static double TagRoom(RenderContext ctx, Link c) =>
        c.Kind != LinkKind.Cable || string.IsNullOrEmpty(c.Speed) ? 0 : ctx.Theme.TrunkWidth(c.Speed) / 2 + TagGap + Draw.LabelWidth(ctx, c.Speed, TagSize, true);

    /// <summary>
    /// Where a cable's speed tags go (their baseline's start): right of the cable, just outside the card, at each end on a
    /// device card off a port row; the card keeps room for them (DeviceRenderer, edge ports). None for an unknown (empty) speed,
    /// other kinds and a bond's cables.
    /// </summary>
    public static IEnumerable<Pt> TagSpots(RenderContext ctx, RoutedLink rc)
    {
        var c = rc.Link;
        if (c.Kind != LinkKind.Cable || string.IsNullOrEmpty(c.Speed) || rc.Bond is not null || rc.InBond) yield break;
        var width = LookOf(ctx, c).Width;
        foreach (var end in new[] { rc.A, rc.B })
        {
            if (end.OnRow || ctx.Project.Find(end.NodeId) is not DeviceNode) continue;
            yield return new Pt(end.Point.X + width / 2 + TagGap, end.FromAbove ? end.Point.Y - 9 : end.Point.Y + 20);
        }
    }

    /// <summary>The box a speed tag at <paramref name="at"/> covers (with its knock-out).</summary>
    public static Rect TagBox(RenderContext ctx, Link c, Pt at) =>
        new(at.X, at.Y - TagSize - 2, Draw.LabelWidth(ctx, c.Speed, TagSize, true), TagSize + 9);

    /// <summary>
    /// Where a label goes on a route nobody placed it on (a route being dragged): on its longest stretch, beside an upright
    /// one, across a level one, or above a level one too short for it (two chips side by side), where it would hide the line.
    /// </summary>
    public static LabelSpot? DefaultSpot(RenderContext ctx, RoutedLink rc, string label)
    {
        var pts = rc.Points;
        if (pts.Count < 2) return null;
        var best = 0;
        var bestLen = -1.0;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var len = Math.Abs(pts[i + 1].X - pts[i].X) + Math.Abs(pts[i + 1].Y - pts[i].Y);
            if (len > bestLen) (best, bestLen) = (i, len);
        }
        var (p0, p1) = (pts[best], pts[best + 1]);
        var mx = (p0.X + p1.X) / 2;
        var my = (p0.Y + p1.Y) / 2;
        if (Math.Abs(p0.X - p1.X) < 0.5) return new LabelSpot(mx + LookOf(ctx, rc.Link).Width / 2 + 6, my + 4, "start");
        var above = rc.Link.Kind != LinkKind.Cable && bestLen < Draw.LabelWidth(ctx, label, RouteLabel.Size) + 2 * ArrowLen;
        return new LabelSpot(mx, above ? my - 9 : my + 4, "middle");
    }

    /// <summary>
    /// Speed tags where a cable enters a device card, and the cable's own label (drawn over the nodes). A bond's cables have
    /// neither: its first one carries the ring and the bond's label ("LACP · 2 × 10G").
    /// </summary>
    public static SvgEl? Labels(RenderContext ctx, RoutedLink rc)
    {
        var d = new Draw(ctx);
        var c = rc.Link;
        var look = LookOf(ctx, c);
        var g = d.Group("cable-labels");
        // in the editor a label is dragged along its line (the bond's ring with it)
        SvgEl Grip(SvgEl el) => ctx.Options.Editor ? el.A("data-cable", c.Id).A("data-handle", "label") : el;
        if (rc.Bond is { } bond) return g.Add(Grip(BondRing(d, bond, look.Trunk ? ctx.Theme.Trunk : look.Color)));
        if (rc.InBond) return null;
        var any = false;
        foreach (var at in TagSpots(ctx, rc))
        {
            g.Add(d.Label(at.X, at.Y, c.Speed!, look.Trunk ? ctx.Theme.Trunk : look.Color, TagSize, "start", true));
            any = true;
        }
        // placed with the layout (LinkLabels: clear of the other labels, once for links that run together), or left out
        // there; a route being dragged has it on its longest stretch
        var label = ctx.LinkLabel(c);
        var spot = string.IsNullOrWhiteSpace(label) ? null : rc.LabelPlaced ? rc.Label : DefaultSpot(ctx, rc, label);
        if (spot is { } s)
        {
            var upright = s.Anchor != "middle" && c.PortToPort && look.Trunk;
            g.Add(Grip(d.Label(s.X, s.Y, label!, upright ? ctx.Theme.Trunk : ctx.Theme.Muted, RouteLabel.Size, s.Anchor)));
            any = true;
        }
        return any ? g : null;
    }
}
