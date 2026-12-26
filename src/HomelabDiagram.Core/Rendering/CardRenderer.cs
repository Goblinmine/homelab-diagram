using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// A card of your own (<see cref="CardNode"/>): the title and the line under it, the text, the table of rows, the boxes in
/// their grid (the links between them are drawn over the card by the link router) and the footer, top to bottom.
/// </summary>
internal sealed class CardRenderer(Draw d)
{
    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;

    /// <summary>Padding; narrowest card; width the text wraps at when nothing else is wider and the card has no width of its own.</summary>
    private const double Pad = 20, MinW = 320, Wrap = 520;
    /// <summary>The text: size and line height.</summary>
    private const double TextSize = 14, TextLine = 21;
    /// <summary>The table: a row with a note, one without, and the gap between rows.</summary>
    private const double RowH = 40, RowPlain = 32, RowGap = 6;
    /// <summary>The grid: room between columns and between rows (for the arrows and their labels), and a box's narrowest and
    /// widest width.</summary>
    public const double GapX = 72, GapY = 64, BoxMin = 170, BoxMax = 320;
    /// <summary>A column or row of the grid without a box (between boxes, or the free ones at the end in the editor).</summary>
    private const double EmptyCol = 120, EmptyRow = 64;

    public NodeLayout Render(CardNode n)
    {
        var p = Ctx.Project;
        var dev = new DeviceRenderer(d);
        var chips = new ZoneRenderer(d, dev);
        var g = d.Group("node card");
        var body = new List<SvgEl?>();
        var regions = new List<HitRegion>();
        var editor = Ctx.Options.Editor;

        // ---- the boxes: their cells, and the width of each column and the height of each row
        var boxes = CardGrid.Boxes(p, n.Id);
        var cells = CardGrid.Cells(p, n);
        var shown = boxes.ToDictionary(b => b.Id, b => CardGrid.Shown(p, b));
        var cols = cells.Count == 0 ? 0 : cells.Values.Max(c => c.Column) + 1;
        var rows = cells.Count == 0 ? 0 : cells.Values.Max(c => c.Row) + 1;
        var colW = Enumerable.Range(0, cols).Select(c =>
        {
            var inCol = boxes.Where(b => cells[b.Id].Column == c).ToList();
            return inCol.Count == 0 ? EmptyCol : Math.Clamp(Math.Ceiling(inCol.Max(b => chips.NaturalWidth(shown[b.Id]))), BoxMin, BoxMax);
        }).ToArray();
        var rowH = Enumerable.Range(0, rows).Select(r =>
        {
            var inRow = boxes.Where(b => cells[b.Id].Row == r).ToList();
            return inRow.Count == 0 ? EmptyRow : inRow.Max(b => chips.ChipHeight(shown[b.Id], colW[cells[b.Id].Column]));
        }).ToArray();
        var gridW = cols == 0 ? 0 : colW.Sum() + GapX * (cols - 1);
        var gridH = rows == 0 ? 0 : rowH.Sum() + GapY * (rows - 1);

        // ---- the table: key column, icon column, the text, and the badges at the end
        var keyW = n.Rows.Any(r => !string.IsNullOrWhiteSpace(r.Key)) ? n.Rows.Max(r => d.Width(r.Key, 13, 600, true)) + 24 : 0;
        var iconW = n.Rows.Any(r => r.Icon is not null) ? 30.0 : 0;
        var textX = 14 + keyW + iconW;
        var badgeColor = new Dictionary<string, string>();
        foreach (var b in n.Rows.SelectMany(r => r.Badges).Where(b => !string.IsNullOrWhiteSpace(b)))
            if (!badgeColor.ContainsKey(b)) badgeColor[b] = T.Badges.Count > 0 ? T.Badges[badgeColor.Count % T.Badges.Count] : T.Link;
        double BadgesW(CardRow r) => r.Badges.Where(b => !string.IsNullOrWhiteSpace(b)).Sum(b => d.Width(b, 11, 600, true) + 14 + 6);
        var tableW = n.Rows.Count == 0 ? 0 : n.Rows.Max(r => textX + Math.Max(d.Width(r.Name, 13.5, 600), d.Width(r.Note, 11.5)) + 24 + BadgesW(r) + 8);

        // ---- the width: the widest part, the text wrapped to it (or to the card's own width)
        var titleW = d.Width(n.Name, 19, 600);
        var others = new[] { titleW, d.Width(n.Note, 12.5), tableW, gridW, d.Width(n.Footer, 12) }.Max();
        var wrapAt = n.W is { } own ? Math.Max(own - 2 * Pad, 80) : Math.Max(Wrap, others);
        var lines = WrapText(n.Text, wrapAt);
        var textW = lines.Count == 0 ? 0 : lines.Max(l => d.Width(l, TextSize));
        var width = Math.Max(Math.Max(n.W ?? 0, MinW), Math.Ceiling(Math.Max(others, textW) + 2 * Pad));
        var inner = width - 2 * Pad;

        // ---- title and the line under it
        body.Add(d.Text(Pad, 34, n.Name, 19, T.Text, 600, maxWidth: inner));
        var y = 50.0;
        if (!string.IsNullOrWhiteSpace(n.Note))
        {
            body.Add(d.Text(Pad, 56, n.Note, 12.5, T.Muted, maxWidth: inner));
            y = 66;
        }
        regions.Add(DeviceRenderer.Block(Pad - 4, 14, Math.Min(Math.Max(titleW, d.Width(n.Note, 12.5)), inner) + 8, y - 12));

        // ---- the text
        if (lines.Count > 0)
        {
            y += 10;
            var top = y;
            foreach (var line in lines)
            {
                body.Add(d.Text(Pad, y + 15, line, TextSize, T.Text, maxWidth: inner));
                y += TextLine;
            }
            regions.Add(DeviceRenderer.Block(Pad - 4, top - 2, Math.Min(textW, inner) + 8, y - top + 4));
        }

        // ---- the table
        if (n.Rows.Count > 0)
        {
            y += 12;
            foreach (var r in n.Rows)
            {
                var h = string.IsNullOrWhiteSpace(r.Note) ? RowPlain : RowH;
                body.Add(d.Rect(Pad, y, inner, h, rx: 8, fill: T.Chip, stroke: T.Border, sw: 1));
                body.Add(d.Text(Pad + 12, y + h / 2 + 4.5, r.Key, 13, T.Text, 600, mono: true, maxWidth: keyW - 16));
                if (r.Icon is not null) body.Add(d.Icon(r.Icon, Pad + 12 + keyW, y + (h - 20) / 2, 20));
                // the badges from the right end, then the text up to them
                var bx = Pad + inner - 12;
                foreach (var b in r.Badges.Where(b => !string.IsNullOrWhiteSpace(b)).Reverse())
                {
                    var (pill, pw) = d.Pill(bx, y + (h - 20) / 2, b, badgeColor[b], 11, mono: true, anchor: "end", h: 20, pad: 7);
                    body.Add(pill);
                    bx -= pw + 6;
                }
                var room = bx - (Pad + textX) - 12;
                if (string.IsNullOrWhiteSpace(r.Note))
                    body.Add(d.Text(Pad + textX, y + h / 2 + 4.5, r.Name, 13.5, T.Text, 600, maxWidth: room));
                else
                {
                    body.Add(d.Text(Pad + textX, y + 17, r.Name, 13.5, T.Text, 600, maxWidth: room));
                    body.Add(d.Text(Pad + textX, y + 32, r.Note, 11.5, T.Muted, maxWidth: room));
                }
                regions.Add(DeviceRenderer.Block(Pad, y, inner, h));
                y += h + RowGap;
            }
            y -= RowGap;
        }

        // ---- the boxes, in their grid (centred), and in the editor the cells a box can be dragged to
        if (boxes.Count > 0)
        {
            y += n.Rows.Count > 0 || lines.Count > 0 ? 24 : 16;
            var left = Pad + Math.Max(0, (inner - gridW) / 2);
            double ColX(int c) => left + colW.Take(c).Sum() + c * GapX;
            double RowY(int r) => y + rowH.Take(r).Sum() + r * GapY;
            foreach (var b in boxes)
            {
                var c = cells[b.Id];
                var (bx, by, bw) = (ColX(c.Column), RowY(c.Row), colW[c.Column]);
                var box = shown[b.Id];
                var (el, bh) = chips.Face(box, bx, by, bw, box.Vlan, border: b.Border);
                body.Add(el);
                regions.Add(new HitRegion(b.Id, "item", new Rect(bx, by, bw, bh)) { Box = true });
            }
            if (editor)
            {
                // every cell, and a free column and row after the last ones: where a box dragged inside the card goes
                var freeX = cols == 0 ? Pad : ColX(cols);
                var freeY = rows == 0 ? y : RowY(rows);
                for (var c = 0; c <= cols; c++)
                    for (var r = 0; r <= rows; r++)
                    {
                        var cx = c < cols ? ColX(c) : freeX;
                        var cy = r < rows ? RowY(r) : freeY;
                        var cw = c < cols ? colW[c] : BoxMin;
                        var ch = r < rows ? rowH[r] : EmptyRow;
                        regions.Add(new HitRegion($"{n.Id}:cell{c}:{r}", "cell", new Rect(cx - GapX / 2, cy - GapY / 2, cw + GapX, ch + GapY))
                        { Container = n.Id, Column = c, Row = r });
                    }
            }
            y += gridH;
        }
        else if (lines.Count == 0 && n.Rows.Count == 0 && editor)
        {
            // an empty card: what can go in it (a table card or a text card has no box area)
            y += 10;
            body.Add(dev.EmptyHint(Pad, y, inner, 52, Ctx.L("add text, rows or boxes in the panel, then drag from a box to another to link them")));
            y += 52;
        }

        // ---- the footer
        if (!string.IsNullOrWhiteSpace(n.Footer))
        {
            y += 26;
            body.Add(d.Text(Pad, y, n.Footer, 12, T.Muted, maxWidth: inner));
            regions.Add(DeviceRenderer.Block(Pad - 4, y - 14, Math.Min(d.Width(n.Footer, 12), inner) + 8, 20));
            y += 4;
        }
        var height = Math.Ceiling(y + Pad);

        g.Add(d.Rect(0, 0, width, height, rx: 14, fill: T.Panel, stroke: T.Border, sw: 1.4));
        g.AddRange(body.OfType<SvgEl>());
        return new NodeLayout
        {
            Node = n,
            Width = width,
            Height = height,
            Element = g,
            Regions = regions,
            Name = new Rect(Pad - 4, 14, Math.Min(titleW, inner) + 8, 28),
        };
    }

    /// <summary>The text in lines no wider than <paramref name="max"/>: its own line breaks kept, long lines broken between words.</summary>
    private List<string> WrapText(string? text, double max)
    {
        var lines = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return lines;
        foreach (var para in text.Replace("\r", "").TrimEnd().Split('\n'))
        {
            var line = "";
            foreach (var word in para.Split(' '))
            {
                var next = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length > 0 && d.Width(next, TextSize) > max)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = next;
            }
            lines.Add(line);
        }
        return lines;
    }
}
