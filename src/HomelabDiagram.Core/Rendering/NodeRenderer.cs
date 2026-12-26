using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>Lays out and draws one top-level node (with everything nested in it), in local coordinates.</summary>
public static class NodeRenderer
{
    public static NodeLayout Render(RenderContext ctx, Node n)
    {
        var d = new Draw(ctx);
        return n switch
        {
            DeviceNode dev => new DeviceRenderer(d).Render(dev),
            InternetNode i => new PanelRenderer(d).Internet(i),
            TitleNode t => new PanelRenderer(d).Title(t),
            VlanTableNode v => new PanelRenderer(d).VlanTable(v),
            LegendNode l => new PanelRenderer(d).Legend(l),
            NoteNode t => new PanelRenderer(d).Note(t),
            AreaNode a => new PanelRenderer(d).Area(a),
            CardNode c => new CardRenderer(d).Render(c),
            _ => Placeholder(d, n),
        };
    }

    private static NodeLayout Placeholder(Draw d, Node n) => new()
    {
        Node = n,
        Width = 200,
        Height = 60,
        Element = d.Group().Add(d.Rect(0, 0, 200, 60, fill: d.Ctx.Theme.Panel, stroke: d.Ctx.Theme.Faint, dash: "4 4"))
            .Add(d.Text(100, 34, $"{n.Kind} must be inside a container", 12, d.Ctx.Theme.Muted, 400, "middle")),
    };

    /// <summary>Folder-tab width for "name · type" (used by the UI for hit testing the tab).</summary>
    public static double TabWidth(RenderContext ctx, DeviceNode n) =>
        new DeviceRenderer(new Draw(ctx)).TabWidth(n.Name, n.Type, DeviceRenderer.TabGlyphOf(n), ctx.OverlaysOf(n).Count);
}
