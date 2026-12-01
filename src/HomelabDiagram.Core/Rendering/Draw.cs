using System.Text;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Text;

namespace HomelabDiagram.Core.Rendering;

/// <summary>Drawing primitives (port of the SVG helper class of the original build.py).</summary>
public sealed class Draw(RenderContext ctx)
{
    public RenderContext Ctx { get; } = ctx;
    private Themes.Theme T => Ctx.Theme;
    public const string Sans = TextMetrics.Sans;
    public const string Mono = TextMetrics.Mono;

    public static string F(double v) => SvgEl.F(v);

    public SvgEl Group(string? cls = null) => new SvgEl("g").A("class", cls);

    public SvgEl Rect(double x, double y, double w, double h, double rx = 10, string? fill = null, string? stroke = null,
        double sw = 1.2, double op = 1, string? dash = null)
    {
        var e = new SvgEl("rect").A("x", x).A("y", y).A("width", Math.Max(0, w)).A("height", Math.Max(0, h)).A("rx", rx)
            .A("fill", fill ?? T.Panel).A("stroke", stroke ?? T.Border).A("stroke-width", sw);
        if (op < 1) e.A("opacity", op);
        if (dash is not null) e.A("stroke-dasharray", dash);
        return e;
    }

    public SvgEl Fill(double x, double y, double w, double h, string fill, double rx = 0) =>
        new SvgEl("rect").A("x", x).A("y", y).A("width", Math.Max(0, w)).A("height", Math.Max(0, h)).A("rx", rx).A("fill", fill);

    /// <summary>Text, after domain substitution. Returns null for empty strings.</summary>
    public SvgEl? Text(double x, double y, string? s, double size = 14, string? fill = null, int weight = 400,
        string anchor = "start", bool mono = false, double ls = 0, double op = 1, double? maxWidth = null)
    {
        var text = Ctx.Sub(s);
        if (text.Length == 0) return null;
        if (maxWidth is { } mw) text = TextMetrics.Ellipsize(text, mw, size, weight, mono);
        var e = new SvgEl("text").A("x", x).A("y", y).A("font-family", mono ? Mono : Sans).A("font-size", size)
            .A("fill", fill ?? T.Text).A("font-weight", weight.ToString());
        if (anchor != "start") e.A("text-anchor", anchor);
        if (op < 1) e.A("opacity", op);
        if (ls != 0) e.A("letter-spacing", ls);
        e.Text = text;
        return e;
    }

    public double Width(string? s, double size, int weight = 400, bool mono = false, double ls = 0) =>
        TextMetrics.Width(Ctx.Sub(s), size, weight, mono, ls);

    public SvgEl Icon(string name, double x, double y, double size)
    {
        var uri = IconStore.DataUri(Ctx.Project, name);
        if (uri is not null)
            return new SvgEl("image").A("x", x).A("y", y).A("width", size).A("height", size).A("href", uri);
        // unknown icon: placeholder tile with the first letter
        var g = Group("icon-missing");
        g.Add(Rect(x + 1, y + 1, size - 2, size - 2, rx: size * 0.22, fill: T.Chip, stroke: T.Faint, sw: 1, dash: "3 2"));
        g.Add(Text(x + size / 2, y + size * 0.66, name.Length > 0 ? name[..1].ToUpperInvariant() : "?", size * 0.5, T.Muted, 600, "middle"));
        return g;
    }

    public SvgEl Path(string d, string? fill = null, string? stroke = null, double sw = 0, double op = 1)
    {
        var e = new SvgEl("path").A("d", d).A("fill", fill ?? "none");
        if (stroke is not null) e.A("stroke", stroke).A("stroke-width", sw);
        if (op < 1) e.A("opacity", op);
        return e;
    }

    public SvgEl Line(IReadOnlyList<Pt> pts, string color, double sw = 3, string? dash = null, double r = 10, double op = 1,
        string cap = "round")
    {
        var e = new SvgEl("path").A("d", Rounded(pts, r)).A("fill", "none").A("stroke", color).A("stroke-width", sw)
            .A("stroke-linecap", cap).A("stroke-linejoin", "round");
        if (op < 1) e.A("opacity", op);
        if (dash is not null) e.A("stroke-dasharray", dash);
        return e;
    }

    /// <summary>Tagged trunk: light cable with a dark core.</summary>
    public SvgEl Trunk(IReadOnlyList<Pt> pts, double sw = 7, double r = 12) =>
        Group().Add(Line(pts, T.Trunk, sw, r: r)).Add(Line(pts, T.Background, sw - 4.4, r: r));

    /// <summary>Rounded pill with text; returns the element and its width.</summary>
    public (SvgEl El, double W) Pill(double x, double y, string s, string color, double size = 12, string? fill = null,
        bool mono = false, string anchor = "start", double? h = null, double pad = 8, string? tcolor = null, int weight = 600)
    {
        var w = Width(s, size, weight, mono) + pad * 2;
        var hh = h ?? size + 10;
        if (anchor == "middle") x -= w / 2;
        else if (anchor == "end") x -= w;
        var g = Group();
        g.Add(Rect(x, y, w, hh, rx: hh / 2, fill: fill ?? color + "22", stroke: color + "88", sw: 1));
        g.Add(Text(x + w / 2, y + hh / 2 + size * 0.36, s, size, tcolor ?? color, weight, "middle", mono));
        return (g, w);
    }

    /// <summary>Width of a <see cref="Label"/>'s knock-out box.</summary>
    public static double LabelWidth(RenderContext ctx, string? s, double size = 12, bool mono = false) =>
        TextMetrics.Width(ctx.Sub(s), size, 500, mono) + 12;

    /// <summary>Text on a line, with a background knock-out.</summary>
    public SvgEl Label(double x, double y, string s, string? color = null, double size = 12, string anchor = "middle",
        bool mono = false, string? bg = null)
    {
        var w = LabelWidth(Ctx, s, size, mono);
        var bx = anchor == "middle" ? x - w / 2 : anchor == "start" ? x : x - w;
        return Group()
            .Add(Fill(bx, y - size - 2, w, size + 9, bg ?? T.Background, 5))
            .Add(Text(bx + w / 2, y + 1, s, size, color ?? T.Muted, 500, "middle", mono));
    }

    /// <summary>Distance between overlay dots, and their radius.</summary>
    public const double DotPitch = 12, DotR = 4.5;

    /// <summary>Room the overlay dots after a name take (0 without any).</summary>
    public static double DotsWidth(int count, double pitch = DotPitch) => count == 0 ? 0 : 6 + count * pitch;

    /// <summary>One dot per overlay network (Tailscale, ZeroTier…) the node is a member of, from <paramref name="x"/> (the first
    /// dot's left edge) along the line at <paramref name="cy"/>.</summary>
    public SvgEl OverlayDots(double x, double cy, IReadOnlyList<Vlan> overlays, double r = DotR, double pitch = DotPitch)
    {
        var g = Group("overlays");
        for (var i = 0; i < overlays.Count; i++)
            g.Add(new SvgEl("circle").A("cx", x + r + i * pitch).A("cy", cy).A("r", r).A("fill", overlays[i].Color)
                .Add(new SvgEl("title") { Text = Ctx.Sub(overlays[i].Name) }));
        return g;
    }

    /// <summary>VLAN indicator bars for a port: tall = untagged, short = tagged. up = grows upwards.</summary>
    public SvgEl? Ticks(double cx, double y, string? untagged, IReadOnlyList<string> tagged, bool up = false)
    {
        var keys = (untagged is null ? [] : new[] { untagged }).Concat(tagged).ToList();
        if (keys.Count == 0) return null;
        var g = Group();
        var x0 = cx - keys.Count * 7 / 2.0;
        for (var j = 0; j < keys.Count; j++)
        {
            var hh = keys[j] == untagged && j == 0 ? 8 : 5;
            g.Add(Fill(x0 + j * 7, up ? y - hh : y, 5, hh, Ctx.VlanColor(keys[j]), 1));
        }
        return g;
    }

    /// <summary>Address line: IP · hostname, in the VLAN colour (a public hostname is blue).</summary>
    public SvgEl Addr(double x, double y, string? ip, string? host, string? @internal, string color, double size = 12, double? maxWidth = null)
    {
        var g = Group();
        var cw = size * 0.6;   // Fira Code advance
        var dx = x;
        if (!string.IsNullOrEmpty(ip))
        {
            g.Add(Text(x, y, ip, size, color, 500, mono: true));
            dx = x + Ctx.Sub(ip).Length * cw + cw * 0.6;
        }
        var (name, ncol) = Ctx.Hostname(host, @internal);
        if (name is not null)
        {
            if (!string.IsNullOrEmpty(ip))
            {
                g.Add(Text(dx, y, "·", size, T.Muted, 400, mono: true));
                dx += cw * 1.6;
            }
            var rest = maxWidth is { } mw ? Math.Max(20, mw - (dx - x)) : (double?)null;
            g.Add(Text(dx, y, name, size, ncol ?? color, 400, mono: true, op: ncol is null ? 0.85 : 1, maxWidth: rest));
        }
        return g;
    }

    public static double AddrWidth(RenderContext ctx, string? ip, string? host, string? @internal, double size = 12)
    {
        var cw = size * 0.6;
        var w = string.IsNullOrEmpty(ip) ? 0 : ctx.Sub(ip).Length * cw;
        var (name, _) = ctx.Hostname(host, @internal);
        if (name is not null) w += (string.IsNullOrEmpty(ip) ? 0 : cw * 2.2) + ctx.Sub(name).Length * cw;
        return w;
    }

    /// <summary>Orthogonal polyline with rounded corners.</summary>
    public static string Rounded(IReadOnlyList<Pt> pts, double r)
    {
        if (pts.Count == 0) return "";
        var sb = new StringBuilder();
        sb.Append('M').Append(F(pts[0].X)).Append(',').Append(F(pts[0].Y));
        for (var i = 1; i < pts.Count - 1; i++)
        {
            var (p0, p1, p2) = (pts[i - 1], pts[i], pts[i + 1]);
            var l1 = Math.Max(Math.Abs(p1.X - p0.X), Math.Abs(p1.Y - p0.Y));
            var l2 = Math.Max(Math.Abs(p2.X - p1.X), Math.Abs(p2.Y - p1.Y));
            var rr = Math.Min(r, Math.Min(l1 / 2, l2 / 2));
            var ax = l1 > 0 ? p1.X - (p1.X - p0.X) / l1 * rr : p1.X;
            var ay = l1 > 0 ? p1.Y - (p1.Y - p0.Y) / l1 * rr : p1.Y;
            var bx = l2 > 0 ? p1.X + (p2.X - p1.X) / l2 * rr : p1.X;
            var by = l2 > 0 ? p1.Y + (p2.Y - p1.Y) / l2 * rr : p1.Y;
            sb.Append(" L").Append(F(ax)).Append(',').Append(F(ay))
              .Append(" Q").Append(F(p1.X)).Append(',').Append(F(p1.Y)).Append(' ').Append(F(bx)).Append(',').Append(F(by));
        }
        if (pts.Count > 1) sb.Append(" L").Append(F(pts[^1].X)).Append(',').Append(F(pts[^1].Y));
        return sb.ToString();
    }
}
