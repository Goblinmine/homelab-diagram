using System.Globalization;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// A storage pool with details (<see cref="ItemNode.Pool"/>): a header (name, layout summary, how full it is), a usage bar
/// (orange from <see cref="WarnAt"/> %), a drawing per disk grouped by vdev with a bracket and up to three lines under each
/// group (an M.2 stick has them to its right), then the rows (datasets, shares). The same box is a chip in a zone column and
/// a wide card in a device: disks and groups wrap to the next line where the box is narrow, and nothing runs past its edge.
/// </summary>
internal sealed class PoolRenderer(Draw d, DeviceRenderer dev)
{
    /// <summary>From this share used the bar turns orange.</summary>
    public const double WarnAt = 85;

    private const double Pad = 14;
    /// <summary>A disk band's height, the gap between disks, and between wrapped lines of disks.</summary>
    private const double DiskH = 40, DiskGap = 7, DiskLineGap = 8;
    private const double GroupGap = 28, GroupRowGap = 10;
    private const double NvmeW = 96, NvmeH = 20, NvmePitch = 26;
    /// <summary>Room an M.2 group's lines need to its right; with less, they go under the sticks.</summary>
    private const double MinTextRight = 110;
    private const double TitleSize = 12.5, LineSize = 11.5, LinePitch = 15;
    private const double RowH = 21;

    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;

    private static double DiskW(DiskKind k) => k switch { DiskKind.Ssd => 44, DiskKind.Nvme => NvmeW, _ => 30 };

    /// <summary>"48 % used · 44.2 TiB free · 85.6 TiB usable" (the parts that are set); null with none.</summary>
    public string? UsedText(PoolInfo pool)
    {
        var parts = new List<string>();
        if (pool.UsedPercent is { } pct)
            parts.Add(string.Format(CultureInfo.InvariantCulture, Ctx.L("{0} % used"), Math.Round(Math.Clamp(pct, 0, 100), 1)));
        if (!string.IsNullOrWhiteSpace(pool.Free)) parts.Add(string.Format(CultureInfo.InvariantCulture, Ctx.L("{0} free"), pool.Free.Trim()));
        if (!string.IsNullOrWhiteSpace(pool.Usable)) parts.Add(string.Format(CultureInfo.InvariantCulture, Ctx.L("{0} usable"), pool.Usable.Trim()));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>A vdev's third line: its note, else how many disks may fail ("1 disk may fail", "no redundancy").</summary>
    public string? NoteLine(PoolVdev v) =>
        !string.IsNullOrWhiteSpace(v.Note) ? v.Note.Trim()
        : v.DisksMayFail switch
        {
            null => null,
            0 => Ctx.L("no redundancy"),
            1 => Ctx.L("1 disk may fail"),
            var n => string.Format(CultureInfo.InvariantCulture, Ctx.L("{0} disks may fail"), n),
        };

    /// <summary>The lines under (or beside) a group of disks: "data · RAIDZ1", "7× Seagate Exos 16 TB", "1 disk may fail".</summary>
    private List<(string Text, bool Title)> Lines(PoolVdev v)
    {
        var lines = new List<(string, bool)>();
        if (v.Title is { } t) lines.Add((t, true));
        if (v.ModelLine is { } m) lines.Add((m, false));
        if (NoteLine(v) is { } n) lines.Add((n, false));
        return lines;
    }

    private double LineWidth((string Text, bool Title) l) => l.Title ? d.Width(l.Text, TitleSize, 500) : d.Width(l.Text, LineSize);

    private SvgEl? LineText(double x, double y, (string Text, bool Title) l, double max) =>
        l.Title ? d.Text(x, y, l.Text, TitleSize, T.Text, 500, maxWidth: max) : d.Text(x, y, l.Text, LineSize, T.Muted, maxWidth: max);

    /// <summary>How wide the box is with its header on one line and its disk groups side by side, nothing wrapped.</summary>
    public double NaturalWidth(ItemNode g, bool card)
    {
        var pool = g.Pool ?? new PoolInfo();
        var header = d.Width(g.Name, card ? 17 : 15.5, 700) + Draw.DotsWidth(Ctx.OverlaysOf(g).Count)
                     + (pool.Summary is { } s ? d.Width(s, 12.5) + 10 : 0) + (UsedText(pool) is { } u ? d.Width(u, 12) + 16 : 0);
        double groups = 0;
        foreach (var v in pool.Vdevs)
        {
            var lines = Lines(v);
            var textW = lines.Count == 0 ? 0 : lines.Max(LineWidth);
            var n = Math.Clamp(v.Count, 1, Commands.Command.MaxDisks);
            var gw = v.Disk == DiskKind.Nvme ? NvmeW + (lines.Count == 0 ? 0 : 8 + textW) : Math.Max(n * (DiskW(v.Disk) + DiskGap) - DiskGap, textW);
            groups += (groups > 0 ? GroupGap : 0) + gw;
        }
        return Math.Ceiling(Math.Max(header, groups) + 2 * Pad);
    }

    /// <summary>Height of the pool box at width <paramref name="w"/> (a chip, or a wide card in a device).</summary>
    public double Height(ItemNode g, double w, bool card) => Box(g, 0, 0, w, card, null).H;

    /// <summary>
    /// The pool box at (<paramref name="x"/>, <paramref name="y"/>), <paramref name="w"/> wide: a wide card in a device
    /// (<paramref name="card"/>: the item card's frame and name size) or a chip in a zone (with a network bar on the left when
    /// its network differs from <paramref name="zoneVlan"/>). Returns the element and its height. The frame is
    /// <paramref name="extra"/> taller (items inside the pool go there); the height returned is without it.
    /// </summary>
    public (SvgEl El, double H) Box(ItemNode g, double x, double y, double w, bool card, string? zoneVlan, double extra = 0)
    {
        var pool = g.Pool ?? new PoolInfo();
        var body = new List<SvgEl?>();
        var inner = w - 2 * Pad;
        var left = x + Pad;

        // ---- header: name (and overlay dots), layout summary, how full; what doesn't fit goes to a second line
        var nameSize = card ? 17 : 15.5;
        var baseY = y + 25;
        var overlays = Ctx.OverlaysOf(g);
        var dots = Draw.DotsWidth(overlays.Count);
        var summary = pool.Summary;
        var used = UsedText(pool);
        var nameW = d.Width(g.Name, nameSize, 700);
        var sumW = summary is null ? 0 : d.Width(summary, 12.5) + 10;
        var usedW = used is null ? 0 : d.Width(used, 12) + 16;
        var more = new List<string>();   // lines under the name
        double nameMax;
        if (nameW + dots + sumW + usedW <= inner)
        {
            nameMax = nameW;
            if (used is not null) body.Add(d.Text(x + w - Pad, baseY, used, 12, T.Muted, anchor: "end"));
        }
        else
        {
            // the use goes to its own line; the summary stays after the name while it fits there, else it goes first on that
            // line, or on a line of its own when both don't fit on one
            nameMax = Math.Min(nameW, inner - dots);
            var room = inner - nameMax - dots - 10;
            if (summary is not null && d.Width(summary, 12.5) > room)
            {
                if (used is not null && d.Width($"{summary} · {used}", 12) <= inner) used = $"{summary} · {used}";
                else more.Add(summary);
                summary = null;
            }
            if (used is not null) more.Add(used);
        }
        body.Add(d.Text(left, baseY, g.Name, nameSize, T.Text, 700, maxWidth: nameMax));
        var afterName = left + Math.Min(nameW, nameMax);
        if (overlays.Count > 0) body.Add(d.OverlayDots(afterName + 6, baseY - nameSize * 0.33, overlays));
        if (summary is not null)
            body.Add(d.Text(afterName + dots + 10, baseY, summary, 12.5, T.Muted, maxWidth: x + w - Pad - (afterName + dots + 10)));
        var bottom = baseY + 4;
        for (var k = 0; k < more.Count; k++)
        {
            body.Add(d.Text(left, baseY + 19 + k * 17, more[k], 12, T.Muted, maxWidth: inner));
            bottom = baseY + 19 + k * 17 + 4;
        }

        // ---- usage bar
        if (pool.UsedPercent is { } pct)
        {
            var barY = bottom + 6;
            var share = Math.Clamp(double.IsNaN(pct) ? 0 : pct, 0, 100);
            body.Add(d.Fill(left, barY, inner, 8, T.UsageTrack, 4));
            if (share > 0)
                body.Add(d.Fill(left, barY, Math.Max(inner * share / 100, 8), 8, share >= WarnAt ? T.UsageWarn : T.DiskAccent, 4));
            bottom = barY + 8;
        }

        // ---- disk groups: left to right, a group that doesn't fit starts the next row
        if (pool.Vdevs.Count > 0)
        {
            var rowTop = bottom + 12;
            double gx = 0, rowH = 0;
            foreach (var v in pool.Vdevs)
            {
                var lines = Lines(v);
                var textW = lines.Count == 0 ? 0 : lines.Max(LineWidth);
                var n = Math.Clamp(v.Count, 1, Commands.Command.MaxDisks);
                var dw = DiskW(v.Disk);
                var nvme = v.Disk == DiskKind.Nvme;
                // M.2 sticks lie one above the other with their lines to the right, where there is room for them
                var beside = nvme && (lines.Count == 0 || inner - NvmeW - 8 >= MinTextRight);
                var perLine = nvme ? 1 : Math.Max(1, (int)Math.Floor((inner + DiskGap) / (dw + DiskGap)));
                var diskLines = (n + perLine - 1) / perLine;
                var blockW = Math.Min(n, perLine) * (dw + DiskGap) - DiskGap;
                var blockH = nvme ? Math.Max(DiskH, 20 + n * NvmePitch - (NvmePitch - NvmeH)) : diskLines * DiskH + (diskLines - 1) * DiskLineGap;
                double gw, gh;
                if (beside)
                {
                    gw = NvmeW + (lines.Count == 0 ? 0 : 8 + Math.Min(textW, inner - NvmeW - 8));
                    gh = Math.Max(blockH, blockH / 2 + (lines.Count - 1) * LinePitch / 2 + 8);
                }
                else
                {
                    gw = Math.Max(blockW, Math.Min(textW, inner));
                    gh = blockH + (lines.Count == 0 ? 12 : 28 + (lines.Count - 1) * LinePitch + 4);
                }
                if (gx > 0 && gx + gw > inner)
                {
                    gx = 0;
                    rowTop += rowH + GroupRowGap;
                    rowH = 0;
                }
                var gx0 = left + gx;
                var group = d.Group("vdev");
                for (var i = 0; i < n; i++)
                {
                    if (nvme) group.Add(Nvme(gx0, rowTop + 10 + i * NvmePitch));
                    else
                    {
                        var dx = gx0 + i % perLine * (dw + DiskGap);
                        var dy = rowTop + i / perLine * (DiskH + DiskLineGap);
                        group.Add(v.Disk == DiskKind.Ssd ? Ssd(dx, dy) : Hdd(dx, dy));
                    }
                }
                if (beside)
                {
                    var tx = gx0 + NvmeW + 8;
                    var ty = rowTop + blockH / 2 - (lines.Count - 1) * LinePitch / 2 + 4;
                    for (var k = 0; k < lines.Count; k++) group.Add(LineText(tx, ty + k * LinePitch, lines[k], left + inner - tx));
                }
                else
                {
                    // a bracket under the disks, the lines under it
                    var by = rowTop + blockH + 8;
                    group.Add(d.Line([new Pt(gx0, by), new Pt(gx0, by + 4), new Pt(gx0 + blockW, by + 4), new Pt(gx0 + blockW, by)],
                        T.DiskEdge, 1.2, r: 0, cap: "butt"));
                    for (var k = 0; k < lines.Count; k++)
                        group.Add(LineText(gx0, by + 20 + k * LinePitch, lines[k], left + inner - gx0));
                }
                body.Add(group);
                gx += gw + GroupGap;
                rowH = Math.Max(rowH, gh);
            }
            bottom = rowTop + rowH;
        }

        // ---- the note, then the rows (datasets, shares)
        if (!string.IsNullOrWhiteSpace(g.Note))
        {
            body.Add(d.Text(left, bottom + 18, g.Note, 11.5, T.Muted, maxWidth: inner));
            bottom += 22;
        }
        if (g.Rows.Count > 0)
        {
            var ry = bottom + 10;
            body.Add(d.Fill(left, bottom + 5, inner, 1, T.Border));
            // notes in the same column as on other items; names at the box's edge when no row has an icon to make room for
            var notesX = card ? x + 178 : x + 140;
            var rx = g.Rows.All(r => r.Icon is null) ? left - 24 : card ? x + 18 : x + 14;
            for (var k = 0; k < g.Rows.Count; k++)
                body.Add(dev.Row(g.Rows[k], rx, ry + k * RowH, notesX - rx, x + w - Pad - rx));
            bottom = ry + g.Rows.Count * RowH - 4;
        }
        var h = Math.Ceiling(bottom + 12 - y);

        var el = d.Group(card ? "item-card pool" : "chip pool");
        if (card)
            el.Add(d.Rect(x, y, w, h + extra, rx: 12, fill: T.Panel, stroke: Ctx.VlanColor(g.Vlan, T.TrunkBorder) + "99", sw: 1.5));
        else
        {
            el.Add(d.Rect(x, y, w, h + extra, rx: 9, fill: extra > 0 ? T.Panel : T.Chip, stroke: T.Border, sw: 1));
            if (g.Vlan is not null && g.Vlan != zoneVlan) el.Add(d.Fill(x, y + 8, 4, h + extra - 16, Ctx.VlanColor(g.Vlan), 2));
        }
        el.AddRange(body.OfType<SvgEl>());
        return (el, h);
    }

    /// <summary>A 3.5" hard disk, 30 × 40: a platter and a label slot.</summary>
    private SvgEl Hdd(double x, double y) =>
        d.Group()
            .Add(d.Rect(x, y, 30, DiskH, rx: 4, fill: T.Disk, stroke: T.DiskEdge, sw: 1.2))
            .Add(new SvgEl("circle").A("cx", x + 15).A("cy", y + 16).A("r", 9).A("fill", "none").A("stroke", T.DiskAccent).A("stroke-width", 1.6))
            .Add(new SvgEl("circle").A("cx", x + 15).A("cy", y + 16).A("r", 2).A("fill", T.DiskAccent))
            .Add(d.Fill(x + 8, y + 31, 14, 3, T.DiskEdge, 1));

    /// <summary>A 2.5" SSD, 44 × 28 in the 40 px band: a label and a connector.</summary>
    private SvgEl Ssd(double x, double y) =>
        d.Group()
            .Add(d.Rect(x, y + 6, 44, 28, rx: 3, fill: T.Disk, stroke: T.DiskEdge, sw: 1.2))
            .Add(d.Fill(x + 6, y + 12, 20, 16, T.DiskAccent, 2).A("fill-opacity", 0.33))
            .Add(d.Fill(x + 30, y + 12, 8, 16, T.DiskEdge, 1));

    /// <summary>An M.2 stick, 96 × 20 (<paramref name="y"/> is its top): three chips and the notch.</summary>
    private SvgEl Nvme(double x, double y)
    {
        var g = d.Group().Add(d.Rect(x, y, NvmeW, NvmeH, rx: 2, fill: T.Disk, stroke: T.DiskEdge, sw: 1.2));
        for (var k = 0; k < 3; k++) g.Add(d.Fill(x + 8 + k * 22, y + 4, 16, 12, T.DiskAccent, 1).A("fill-opacity", 0.33));
        return g.Add(d.Fill(x + 88, y + 5, 4, 10, T.Background, 1));
    }
}
