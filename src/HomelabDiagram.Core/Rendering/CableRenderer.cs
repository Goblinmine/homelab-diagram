using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Cables: width = link speed; trunks (tagged VLANs) are light with a dark core; access links use the VLAN colour.
/// Solid = physical, dotted = logical / over the internet, dashed grey = console.
/// </summary>
public static class CableRenderer
{
    public sealed record Look(bool Trunk, string Color, double Width);

    public static Look LookOf(RenderContext ctx, Cable c)
    {
        var t = ctx.Theme;
        var pa = PortOf(ctx.Project, c.A);
        var pb = PortOf(ctx.Project, c.B);
        var trunk = (pa?.Tagged.Count ?? 0) > 0 || (pb?.Tagged.Count ?? 0) > 0;
        var vlan = pa?.Untagged ?? pb?.Untagged;
        var color = trunk ? t.Trunk : vlan is not null ? ctx.VlanColor(vlan) : t.Unknown;
        return new Look(trunk, color, trunk ? t.TrunkWidth(c.Speed) : t.SpeedWidth(c.Speed));
    }

    private static Port? PortOf(Project p, PortRef r) => p.Find(r.Node) switch
    {
        DeviceNode d => d.Ports.Find(x => x.Id == r.Port),
        InternetNode i => i.Ports.Find(x => x.Id == r.Port),
        _ => null,
    };

    /// <summary>The cable itself (drawn under the nodes).</summary>
    public static SvgEl Render(RenderContext ctx, RoutedCable rc)
    {
        var d = new Draw(ctx);
        var t = ctx.Theme;
        var c = rc.Cable;
        var look = LookOf(ctx, c);
        var g = d.Group("cable").A("data-cable", c.Id);
        var pts = rc.Points;
        switch (c.Style)
        {
            case CableStyle.Console:
                g.Add(d.Line(pts, t.Muted, 2, "5 5", cap: "butt"));
                break;
            case CableStyle.Logical:
                g.Add(d.Line(pts, look.Trunk ? t.Faint : look.Color, 1.8, "2 5", r: 0));
                break;
            default:
                g.Add(d.Line(pts, t.Background, look.Width + 6, cap: "butt"));   // knock-out where cables cross
                g.Add(look.Trunk ? d.Trunk(pts, look.Width) : d.Line(pts, look.Color, look.Width));
                break;
        }
        if (ctx.Options.Editor)
            g.Add(d.Line(pts, "transparent", Math.Max(14, look.Width + 8)).A("class", "cable-hit"));
        return g;
    }

    private const double TagSize = 11, TagGap = 5;

    /// <summary>
    /// How far a physical cable's speed tag reaches right of the cable's centre line (0 for other kinds and for an
    /// unknown speed, which have none). Uses the trunk width, the wider of the two, so the room doesn't depend on the other end's ports.
    /// </summary>
    public static double TagRoom(RenderContext ctx, Cable c) =>
        c.Style != CableStyle.Physical || string.IsNullOrEmpty(c.Speed) ? 0 : ctx.Theme.TrunkWidth(c.Speed) / 2 + TagGap + Draw.LabelWidth(ctx, c.Speed, TagSize, true);

    /// <summary>Speed tags where a cable enters a device card, and the cable's own label (drawn over the nodes).</summary>
    public static SvgEl? Labels(RenderContext ctx, RoutedCable rc)
    {
        var d = new Draw(ctx);
        var c = rc.Cable;
        var look = LookOf(ctx, c);
        var g = d.Group("cable-labels");
        var any = false;
        if (c.Style == CableStyle.Physical)
            foreach (var end in new[] { rc.A, rc.B })
            {
                // right of the cable, just outside the card; the card keeps room for it (DeviceRenderer, edge ports).
                // No tag for an unknown (empty) speed.
                if (end.OnRow || string.IsNullOrEmpty(c.Speed) || ctx.Project.Find(end.NodeId) is not DeviceNode) continue;
                var y = end.FromAbove ? end.Point.Y - 9 : end.Point.Y + 20;
                g.Add(d.Label(end.Point.X + look.Width / 2 + TagGap, y, c.Speed, look.Trunk ? ctx.Theme.Trunk : look.Color, TagSize, "start", true));
                any = true;
            }
        if (!string.IsNullOrWhiteSpace(c.Label) && rc.Points.Count >= 2)
        {
            var best = 0;
            var bestLen = -1.0;
            for (var i = 0; i < rc.Points.Count - 1; i++)
            {
                var len = Math.Abs(rc.Points[i + 1].X - rc.Points[i].X) + Math.Abs(rc.Points[i + 1].Y - rc.Points[i].Y);
                if (len > bestLen) (best, bestLen) = (i, len);
            }
            var (p0, p1) = (rc.Points[best], rc.Points[best + 1]);
            var vertical = Math.Abs(p0.X - p1.X) < 0.5;
            var mx = (p0.X + p1.X) / 2;
            var my = (p0.Y + p1.Y) / 2;
            g.Add(vertical ? d.Label(mx + look.Width / 2 + 6, my + 4, c.Label!, look.Trunk ? ctx.Theme.Trunk : ctx.Theme.Muted, 11.5, "start")
                           : d.Label(mx, my + 4, c.Label!, ctx.Theme.Muted, 11.5));
            any = true;
        }
        return any ? g : null;
    }
}
