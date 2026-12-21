using System.Text;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Export;

public sealed record ExportOptions
{
    public bool Redacted { get; init; } = true;
    public double Padding { get; init; } = 40;
    public bool DotGrid { get; init; } = true;
    /// <summary>font-family/weight → WOFF2 bytes to embed, so the file renders the same everywhere.</summary>
    public IReadOnlyList<FontFile> Fonts { get; init; } = [];
    /// <summary>Only this part of the diagram, in diagram coordinates (<see cref="SvgExporter.RegionOf"/>: some cards with a
    /// margin); null = the whole diagram with <see cref="Padding"/> around it. Everything is still drawn, so what lies in the
    /// region around those cards shows too.</summary>
    public Rect? Region { get; init; }
}

public sealed record FontFile(string Family, int Weight, byte[] Woff2)
{
    /// <summary>The Fira fonts an export embeds, by file name without extension (App/wwwroot/fonts).</summary>
    public static readonly IReadOnlyList<(string Family, int Weight, string File)> Files =
    [
        ("Fira Sans", 400, "FiraSans-Regular"), ("Fira Sans", 500, "FiraSans-Medium"), ("Fira Sans", 600, "FiraSans-SemiBold"),
        ("Fira Sans", 700, "FiraSans-Bold"), ("Fira Code", 400, "FiraCode-Regular"), ("Fira Code", 500, "FiraCode-Medium"),
    ];
}

/// <summary>Standalone SVG of the whole diagram: background, cables, nodes, labels; icons as data URIs.</summary>
public static class SvgExporter
{
    public static string Export(Project p, ExportOptions? options = null)
    {
        options ??= new ExportOptions();
        var layout = new LayoutCache().Build(p, new RenderOptions { Redacted = options.Redacted, Editor = false });
        return Export(layout, options);
    }

    public static string Export(DiagramLayout layout, ExportOptions options)
    {
        var t = layout.Ctx.Theme;
        var b = options.Region ?? layout.Bounds.Inflate(options.Padding);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{SvgEl.F(b.W)}\" height=\"{SvgEl.F(b.H)}\" ")
          .Append($"viewBox=\"0 0 {SvgEl.F(b.W)} {SvgEl.F(b.H)}\">");
        sb.Append("<defs>");
        if (options.Fonts.Count > 0)
        {
            sb.Append("<style>");
            foreach (var f in options.Fonts)
                sb.Append($"@font-face{{font-family:'{f.Family}';font-weight:{f.Weight};src:url(data:font/woff2;base64,")
                  .Append(Convert.ToBase64String(f.Woff2)).Append(") format('woff2');}");
            sb.Append("</style>");
        }
        sb.Append($"<pattern id=\"dots\" width=\"24\" height=\"24\" patternUnits=\"userSpaceOnUse\"><circle cx=\"1.5\" cy=\"1.5\" r=\"1.3\" fill=\"{t.Grid}\"/></pattern>");
        sb.Append("</defs>");
        sb.Append($"<rect width=\"100%\" height=\"100%\" fill=\"{t.Background}\"/>");
        if (options.DotGrid) sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"url(#dots)\"/>");
        sb.Append($"<g transform=\"translate({SvgEl.F(-b.X)},{SvgEl.F(-b.Y)})\">");
        WriteScene(layout, sb);
        sb.Append("</g></svg>");
        return sb.ToString();
    }

    /// <summary>
    /// The part of the diagram that shows some nodes: the cards that hold them (a nested node counts as its top-level card) and
    /// the routes of the links between those cards, with <paramref name="margin"/> around. Null when none of them is drawn.
    /// </summary>
    public static Rect? RegionOf(DiagramLayout layout, IEnumerable<string> ids, double margin = 48)
    {
        var p = layout.Ctx.Project;
        var cards = ids.Select(id => DiagramLayout.TopLevelOf(p, id)).Where(layout.Nodes.ContainsKey).ToHashSet();
        Rect? r = null;
        foreach (var id in cards) r = r is { } x ? Rect.Union(x, layout.Nodes[id].Bounds) : layout.Nodes[id].Bounds;
        if (r is not { } region) return null;
        foreach (var l in layout.Links)
            if (cards.Contains(DiagramLayout.TopLevelOf(p, l.Link.A.Node)) && cards.Contains(DiagramLayout.TopLevelOf(p, l.Link.B.Node)))
                foreach (var pt in l.Points) region = Rect.Union(region, new Rect(pt.X, pt.Y, 0, 0));
        return region.Inflate(margin);
    }

    /// <summary>The areas, then links between cards, then the cards, then links to something inside a card, then the labels
    /// of all links (on top, so no line runs through one), in diagram coordinates (the canvas draws in the same order).</summary>
    public static void WriteScene(DiagramLayout layout, StringBuilder sb)
    {
        void Node(NodeLayout n)
        {
            sb.Append($"<g transform=\"translate({SvgEl.F(n.X)},{SvgEl.F(n.Y)})\">");
            n.Element.WriteTo(sb);
            sb.Append("</g>");
        }
        foreach (var n in layout.Backdrops) Node(n);
        foreach (var c in layout.Links.Where(l => !l.Over)) LinkRenderer.Render(layout.Ctx, c).WriteTo(sb);
        foreach (var n in layout.Cards) Node(n);
        foreach (var c in layout.Links.Where(l => l.Over)) LinkRenderer.Render(layout.Ctx, c).WriteTo(sb);
        foreach (var c in layout.Links) LinkRenderer.Labels(layout.Ctx, c)?.WriteTo(sb);
    }
}
