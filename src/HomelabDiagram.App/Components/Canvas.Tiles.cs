using System.Text;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Components;

/// <summary>
/// A device's service and hardware tiles on the canvas: dragged to another place in their list (a line between the tiles shows
/// where it goes; one undo step), clicked to open their entry in the panel. Elsewhere on the card a drag moves the card.
/// </summary>
public partial class Canvas
{
    /// <summary>The tile pressed (without Shift or Ctrl): its device, kind ("service" or "hardware") and place in the list.</summary>
    private (string Device, string Kind, int Index)? _tile;

    /// <summary>Where the dragged tile goes: before the tile at <c>Index</c>, and the line in the gap there (diagram coordinates).
    /// Null over its own place or away from the tiles.</summary>
    private (int Index, Pt A, Pt B, Rect Tiles)? _tileDrop;

    /// <summary>How far from its tiles a dragged tile still finds a place among them.</summary>
    private const double TileReach = 32;

    /// <summary>The service or hardware tile under the point on a card, or null.</summary>
    private static HitRegion? TileAt(NodeLayout n, Pt p)
    {
        var local = new Pt(p.X - n.X, p.Y - n.Y);
        return n.Regions.FirstOrDefault(r => r.Kind is "service" or "hardware" && r.Rect.Contains(local));
    }

    /// <summary>A card's tiles of one kind, in list order.</summary>
    private static List<HitRegion> TilesOf(NodeLayout n, string kind) => [.. n.Regions.Where(r => r.Kind == kind).OrderBy(r => r.Index)];

    /// <summary>A press on a tile: remembered for the click; with another tile in its list, a drag moves it among them.</summary>
    private bool PressTile(NodeLayout node, Pt p)
    {
        if (TileAt(node, p) is not { } tile) return false;
        _tile = (node.Node.Id, tile.Kind, tile.Index);
        if (TilesOf(node, tile.Kind).Count < 2) return false;
        _gesture = Gesture.Tile;
        return true;
    }

    private void UpdateTileDrop(Pt p)
    {
        _tileDrop = null;
        if (_tile is not { } t || !State.Layout.Nodes.TryGetValue(t.Device, out var n)) return;
        var tiles = TilesOf(n, t.Kind);
        if (t.Index >= tiles.Count) return;
        var rects = tiles.Select(r => r.Rect).ToList();
        // over its own place (or beside it) nothing changes: no line
        if (TileDrop.At(rects, new Pt(p.X - n.X, p.Y - n.Y), TileReach) is { } d && d.Index != t.Index && d.Index != t.Index + 1)
            _tileDrop = (d.Index, n.Abs(d.A), n.Abs(d.B), n.Abs(rects.Aggregate(Rect.Union)));
        var own = n.Abs(tiles[t.Index].Rect);
        _ghost = new Rect(p.X - (_start.X - own.X), p.Y - (_start.Y - own.Y), own.W, own.H);
        Rerender();
    }

    private void CommitTileDrop()
    {
        if (_tile is { } t && _tileDrop is { } d) State.MoveTile(t.Device, t.Kind, t.Index, d.Index);
    }

    /// <summary>While a tile is dragged: its ghost under the pointer, and where it goes (the tiles' frame and a line between them).</summary>
    private void AppendTileDrag(StringBuilder sb, string sel)
    {
        if (_gesture != Gesture.Tile) return;
        string F(double v) => SvgEl.F(v);
        if (_tileDrop is { } d)
        {
            var r = d.Tiles.Inflate(8);
            sb.Append($"<rect x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" rx=\"10\" fill=\"{sel}\" fill-opacity=\"0.06\" stroke=\"{sel}\" stroke-opacity=\"0.5\" pointer-events=\"none\"/>");
        }
        if (_ghost is { } g)
            sb.Append($"<rect x=\"{F(g.X)}\" y=\"{F(g.Y)}\" width=\"{F(g.W)}\" height=\"{F(g.H)}\" rx=\"9\" fill=\"{sel}\" fill-opacity=\"0.12\" stroke=\"{sel}\" stroke-dasharray=\"5 4\" pointer-events=\"none\"/>");
        // the line on top, so the ghost never hides it
        if (_tileDrop is { } at)
            sb.Append($"<line x1=\"{F(at.A.X)}\" y1=\"{F(at.A.Y)}\" x2=\"{F(at.B.X)}\" y2=\"{F(at.B.Y)}\" stroke=\"{sel}\" stroke-width=\"3\" stroke-linecap=\"round\" pointer-events=\"none\"/>");
    }
}
