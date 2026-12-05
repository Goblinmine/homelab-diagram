using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// An item that holds items (one level deep): a TrueNAS VM with its pools, a Docker VM with its containers. It is drawn as a
/// guest card: its own header (as any item card or chip), then the items inside it (pool boxes as they draw, other items as
/// chips), then its note as a footer when the note is too long for the header. A wide card directly in a device lays them
/// out in its <see cref="ItemNode.Columns"/>; a chip in a zone column one below the other.
/// </summary>
internal sealed class GuestRenderer(Draw d, DeviceRenderer dev, ZoneRenderer chips)
{
    /// <summary>Inside a wide card: the padding, the gap between items, and the width of a column when there are several.</summary>
    private const double CardPad = 14, CardGap = 8, ColGap = 14;
    /// <summary>Inside a chip in a zone column.</summary>
    private const double ChipPad = 10, ChipGap = ZoneRenderer.ChipGap;
    /// <summary>Lines of the note under the items at most (the last one ends in "…").</summary>
    private const int FooterLines = 3;
    /// <summary>Widest a one-column guest card grows so that its pools show their disk groups side by side.</summary>
    private const double MaxPoolCardW = 760;

    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;
    private readonly PoolRenderer _pool = new(d, dev);

    /// <summary>Is the item drawn as a guest card: it holds items and isn't inside an item itself (items hold items one level
    /// deep; what is deeper isn't drawn, the inventory lists it as a problem).</summary>
    public bool Holds(ItemNode g) => Inside(g).Count > 0;

    /// <summary>The items inside a guest, in order (none for an item inside an item).</summary>
    private List<ItemNode> Inside(ItemNode g)
    {
        var p = Ctx.Project;
        if (g.Parent is { } up && p.Find(up) is ItemNode) return [];
        return [.. p.Children(g.Id).OfType<ItemNode>()];
    }

    /// <summary>How many columns a wide card lays its items out in.</summary>
    private static int ColumnsOf(ItemNode g) => Math.Clamp(g.Columns ?? 1, 1, Commands.Command.MaxItemColumns);

    /// <summary>The width a wide card needs: an item card's, or more for its columns of chips, or (up to
    /// <see cref="MaxPoolCardW"/>) for the pools inside it to show their disk groups side by side, as the old tool drew them.</summary>
    public double CardWidth(ItemNode g, double min)
    {
        if (!Holds(g)) return min;
        var cols = ColumnsOf(g);
        if (cols > 1) return Math.Max(min, 2 * CardPad + cols * ZoneRenderer.ColW + (cols - 1) * ColGap);
        var pools = Inside(g).Where(i => i.HasPool).Select(i => _pool.NaturalWidth(i, card: false) + 2 * CardPad).DefaultIfEmpty(0).Max();
        return Math.Max(min, Math.Min(MaxPoolCardW, pools));
    }

    /// <summary>
    /// The regions of an item that holds nothing yet: its own (to select it, and for links), and where an item dragged onto its
    /// middle goes into it (not on a pool, a share or a Zigbee device, which hold data, not guests, nor on an item inside an item).
    /// </summary>
    public void Regions(ItemNode g, Rect r, List<HitRegion> regions)
    {
        regions.Add(new HitRegion(g.Id, "item", r));
        if (!TakesDrops(g)) return;
        regions.Add(new HitRegion(g.Id + ":into", "into", new Rect(r.X, r.Y + r.H * 0.25, r.W, r.H * 0.5))
        { Slots = [new Slot(r.Y + r.H / 2, 0)], Container = g.Id, Accepts = "item" });
    }

    private bool TakesDrops(ItemNode g) =>
        g.Type.Trim().ToUpperInvariant() is not ("POOL" or "SHARE" or "ZB") && !(g.Parent is { } up && Ctx.Project.Find(up) is ItemNode);

    /// <summary>The wide card in a device, <paramref name="w"/> wide. Adds the regions of the items inside it and where more go
    /// to <paramref name="regions"/> (the card's own region is the caller's).</summary>
    public (SvgEl El, double H) Card(ItemNode g, double x, double y, double w, List<HitRegion>? regions)
    {
        var below = !string.IsNullOrWhiteSpace(g.Note) && d.Width(g.Note, 12.5) > dev.NoteRoom(g, w);
        var headerH = dev.ItemFace(g, x, y, w, 0, below).H;
        var cols = ColumnsOf(g);
        var cw = cols == 1 ? w - 2 * CardPad : (w - 2 * CardPad - (cols - 1) * ColGap) / cols;
        var inner = Items(g, x + CardPad, y + headerH, cw, cols, CardGap, regions);
        var bottom = inner.Bottom;
        var footer = below ? Footer(g, x + CardPad + 4, bottom, w - 2 * CardPad - 8, 12, 16, 18, ref bottom) : null;
        var h = Math.Ceiling(bottom + (footer is null ? CardPad : 12) - y);
        var el = d.Group("item-card guest");
        el.Add(dev.ItemFace(g, x, y, w, h - headerH, below).El);
        el.Add(inner.El);
        el.Add(footer);
        DropRegion(g, new Rect(x, y, w, h), inner, regions);
        Blocks(x, y, w, headerH, inner.Bottom, y + h, regions);
        return (el, h);
    }

    /// <summary>The chip in a zone column, <paramref name="w"/> wide, with the items inside it one below the other.</summary>
    public (SvgEl El, double H) Chip(ItemNode g, double x, double y, double w, string? zoneVlan, List<HitRegion>? regions)
    {
        var below = !string.IsNullOrWhiteSpace(g.Note) && d.Width(g.Note, 11.5) > chips.NoteRoom(g, w);
        var headerH = chips.Face(g, x, y, w, zoneVlan, 0, below).H;
        var inner = Items(g, x + ChipPad, y + headerH, w - 2 * ChipPad, 1, ChipGap, regions);
        var bottom = inner.Bottom;
        var footer = below ? Footer(g, x + ChipPad + 4, bottom, w - 2 * ChipPad - 8, 11.5, 15, 17, ref bottom) : null;
        var h = Math.Ceiling(bottom + ChipPad - y);
        var el = d.Group("chip guest");
        el.Add(chips.Face(g, x, y, w, zoneVlan, h - headerH, below).El);
        el.Add(inner.El);
        el.Add(footer);
        DropRegion(g, new Rect(x, y, w, h), inner, regions);
        Blocks(x, y, w, headerH, inner.Bottom, y + h, regions);
        return (el, h);
    }

    /// <summary>Links to the items inside keep off the guest's header and footer text: they leave through its sides.</summary>
    private static void Blocks(double x, double y, double w, double headerH, double innerBottom, double bottom, List<HitRegion>? regions)
    {
        if (regions is null) return;
        regions.Add(DeviceRenderer.Block(x + 8, y + 6, w - 16, headerH - 12));
        if (bottom - innerBottom > 20) regions.Add(DeviceRenderer.Block(x + 8, innerBottom + 6, w - 16, bottom - innerBottom - 12));
    }

    private sealed record Laid(SvgEl El, double Bottom, List<Slot> Slots, Rect Area);

    /// <summary>
    /// The items inside, from (<paramref name="x"/>, <paramref name="top"/>): in <paramref name="cols"/> columns of
    /// <paramref name="cw"/>, row by row, each row as tall as its tallest. Their regions go to <paramref name="regions"/>.
    /// </summary>
    private Laid Items(ItemNode g, double x, double top, double cw, int cols, double gap, List<HitRegion>? regions)
    {
        var el = d.Group("inside");
        var kids = Inside(g);
        var siblings = Ctx.Project.Children(g.Id).ToList();
        var slots = new List<Slot>();
        var vlan = g.Vlan;
        var y = top;
        for (var row = 0; row * cols < kids.Count; row++)
        {
            var rowH = 0.0;
            for (var c = 0; c < cols && row * cols + c < kids.Count; c++)
            {
                var kid = kids[row * cols + c];
                var kx = x + c * (cw + ColGap);
                var kh = chips.ChipHeight(kid, cw);
                if (c == 0) slots.Add(new Slot(y - gap / 2, siblings.IndexOf(kid)));
                el.Add(chips.Chip(kid, kx, y, cw, vlan));
                if (regions is not null) Regions(kid, new Rect(kx, y, cw, kh), regions);
                rowH = Math.Max(rowH, kh);
            }
            y += rowH + gap;
        }
        var bottom = y - gap;
        slots.Add(new Slot(bottom + gap / 2, siblings.Count));
        return new Laid(el, bottom, slots, new Rect(x, top, cols * cw + (cols - 1) * ColGap, bottom - top));
    }

    /// <summary>Where items dragged onto the guest go: from below the top of its header down to its bottom, at the slot nearest
    /// the pointer (above the first item, between two, after the last).</summary>
    private static void DropRegion(ItemNode g, Rect card, Laid inner, List<HitRegion>? regions) =>
        regions?.Add(new HitRegion(g.Id + ":items", "itemList", new Rect(card.X, card.Y + 16, card.W, card.H - 24))
        { Slots = inner.Slots, Container = g.Id, Accepts = "item" });

    /// <summary>
    /// The note under the items, wrapped to the guest's width (at most <see cref="FooterLines"/> lines). The type it starts with
    /// is left out: the header shows it. Moves <paramref name="bottom"/> to below the last line.
    /// </summary>
    private SvgEl? Footer(ItemNode g, double x, double after, double w, double size, double pitch, double first, ref double bottom)
    {
        var text = g.Note!.Trim();
        if (g.TypeLabel is { } type && text.StartsWith(type, StringComparison.OrdinalIgnoreCase))
            text = text[type.Length..].TrimStart(' ', '·', ',', ';', ':', '-', '–', '—');
        if (text.Length == 0) return null;
        var lines = Wrap(text, w, size);
        var el = d.Group("footer");
        for (var k = 0; k < lines.Count; k++)
            el.Add(d.Text(x, after + first + k * pitch, lines[k], size, T.Muted, maxWidth: w));
        bottom = after + first + (lines.Count - 1) * pitch + 4;
        return el;
    }

    /// <summary>Words into lines no wider than <paramref name="w"/>; what doesn't fit the last line stays on it (cut with "…").</summary>
    private List<string> Wrap(string text, double w, double size)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length == 0 || d.Width(next, size) <= w || lines.Count == FooterLines - 1) line = next;
            else
            {
                lines.Add(line);
                line = word;
            }
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }
}
