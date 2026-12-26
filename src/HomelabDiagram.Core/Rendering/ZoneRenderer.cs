using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Zone (e.g. the DMZ): groups flow into columns, chips flow down inside each group.
/// Laid out in two passes: <see cref="Layout"/> measures, <see cref="ZoneLayout.Render"/> draws at a final height.
/// </summary>
internal sealed class ZoneRenderer(Draw d, DeviceRenderer dev)
{
    public const double ColW = 296, ColGap = 14, ChipH = 64, ChipGap = 7;
    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;
    private readonly PoolRenderer _pool = new(d, dev);

    public sealed class ZoneLayout
    {
        public required double Width { get; init; }
        public required double MinHeight { get; init; }
        public required Func<double, double, double, List<HitRegion>, SvgEl> Draw { get; init; }
        public SvgEl Render(double x, double y, double h, List<HitRegion> regions) => Draw(x, y, h, regions);
    }

    /// <summary>A chip's height in a zone column: a pool with details is as tall as its disks and rows need, an item that holds
    /// items as tall as they are.</summary>
    public double ChipHeight(ItemNode g, double w = ColW) =>
        dev.Guests.Holds(g) ? dev.Guests.Chip(g, 0, 0, w, null, null).H : FaceHeight(g, w);

    /// <summary>The height of a chip's frame and header (without the items inside it).</summary>
    private double FaceHeight(ItemNode g, double w) => g.HasPool ? _pool.Height(g, w, card: false) : (g.Rows.Count > 0 ? 46 + g.Rows.Count * 21 + 8 : ChipH) + NicsH(g);

    private static double NicsH(ItemNode g) => g.Interfaces is { Count: > 0 } nics ? nics.Count * DeviceRenderer.NicH + 6 : 0;

    public ZoneLayout Layout(ZoneNode z)
    {
        var p = Ctx.Project;
        var cols = Math.Max(1, z.Columns);
        var width = 32 + cols * ColW + (cols - 1) * ColGap;
        var siblings = p.Children(z.Id).ToList();
        // a column holds groups (heading + chips) and loose chips, in list order
        var items = siblings.Where(n => n is GroupNode or ItemNode).ToList();
        var top = string.IsNullOrWhiteSpace(z.Note) ? 46.0 : 56.0;
        int ColumnOf(Node n) => Math.Clamp(n switch { GroupNode g => g.Column, ItemNode i => i.Column, _ => 0 }, 0, cols - 1);
        var byCol = Enumerable.Range(0, cols).Select(c => items.Where(n => ColumnOf(n) == c).ToList()).ToList();
        var emptyHint = items.Count == 0 && Ctx.Options.Editor;

        double GroupHeight(GroupNode g)
        {
            var chips = p.Children(g.Id).OfType<ItemNode>().ToList();
            var h = 22 + chips.Sum(c => ChipHeight(c) + ChipGap);
            if (chips.Count == 0 && Ctx.Options.Editor) h += 40 + ChipGap;
            return h + 14;
        }

        double ItemHeight(Node n) => n is GroupNode g ? GroupHeight(g) : ChipHeight((ItemNode)n) + ChipGap;
        var colHeights = byCol.Select(list => list.Sum(ItemHeight)).ToList();
        var minH = Math.Max(110, top + colHeights.DefaultIfEmpty(0).Max() + (emptyHint ? 60 : 6));

        return new ZoneLayout
        {
            Width = width,
            MinHeight = minH,
            Draw = (zx, zy, zh, regions) =>
            {
                var color = Ctx.VlanColor(z.Vlan, T.TrunkBorder);
                var el = d.Group("zone");
                el.Add(d.Rect(zx, zy, width, zh, rx: 14, fill: color + "0d", stroke: color + "88", sw: 1.5));
                var pillW = 0.0;
                if (z.Vlan is not null)
                {
                    var (pill, pw) = d.Pill(zx + width - 14, zy + 16, Ctx.VlanTag(z.Vlan), color, 10.5, mono: true, h: 19, pad: 6, anchor: "end");
                    el.Add(pill);
                    pillW = pw;
                }
                el.Add(d.Text(zx + 18, zy + 31, string.IsNullOrWhiteSpace(z.Note) ? z.Name : z.Note, 12.5, T.Muted,
                    maxWidth: width - 50 - pillW));
                regions.Add(new HitRegion(z.Id, "zone", new Rect(zx, zy, width, zh)));
                // the heading and the network pill: links into the zone keep off them
                regions.Add(DeviceRenderer.Block(zx + 14, zy + 16,
                    Math.Min(d.Width(string.IsNullOrWhiteSpace(z.Note) ? z.Name : z.Note, 12.5), width - 50 - pillW) + 8, 22));
                if (pillW > 0) regions.Add(DeviceRenderer.Block(zx + width - 14 - pillW, zy + 14, pillW, 23));
                if (emptyHint)
                    el.Add(dev.EmptyHint(zx + 16, zy + top, ColW, 40, Ctx.L("drop VMs, containers, apps or groups here")));

                for (var c = 0; c < cols; c++)
                {
                    var x = zx + 16 + c * (ColW + ColGap);
                    var y = zy + top;
                    var colSlots = new List<Slot>();
                    foreach (var item in byCol[c])
                    {
                        colSlots.Add(new Slot(y - ChipGap / 2, siblings.IndexOf(item)));
                        if (item is ItemNode loose)
                        {
                            var (chip, lh) = Placed(loose, x, y, ColW, z.Vlan, regions);
                            el.Add(chip);
                            y += lh + ChipGap;
                            continue;
                        }
                        var grp = (GroupNode)item;
                        var gTop = y;
                        el.Add(d.Text(x + 2, y + 12, grp.Name.ToUpperInvariant(), 11.5, T.Hardware, 700, ls: 1.4, maxWidth: ColW - 4));
                        regions.Add(DeviceRenderer.Block(x, y, Math.Min(ColW, d.Width(grp.Name.ToUpperInvariant(), 11.5, 700, ls: 1.4) + 6), 16));
                        y += 22;
                        var chips = p.Children(grp.Id).OfType<ItemNode>().ToList();
                        var slots = new List<Slot>();
                        for (var i = 0; i < chips.Count; i++)
                        {
                            slots.Add(new Slot(y - ChipGap / 2, i));
                            var (chip, h) = Placed(chips[i], x, y, ColW, z.Vlan, regions);
                            el.Add(chip);
                            y += h + ChipGap;
                        }
                        if (chips.Count == 0 && Ctx.Options.Editor)
                        {
                            el.Add(dev.EmptyHint(x, y, ColW, 40, Ctx.L("drop VMs, containers or apps here")));
                            y += 40 + ChipGap;
                        }
                        slots.Add(new Slot(y - ChipGap / 2, chips.Count));
                        regions.Add(new HitRegion(grp.Id, "group", new Rect(x, gTop, ColW, y - gTop))
                        { Slots = slots, Container = grp.Id, Accepts = "item" });
                        y += 14;
                    }
                    var last = byCol[c].Count > 0 ? siblings.IndexOf(byCol[c][^1]) + 1 : siblings.Count;
                    colSlots.Add(new Slot(y - ChipGap / 2, last));
                    regions.Add(new HitRegion($"{z.Id}:col{c}", "zoneColumn", new Rect(x - ColGap / 2, zy + top - 10, ColW + ColGap, zh - top + 4))
                    { Slots = colSlots, Column = c, Container = z.Id, Accepts = "group item" });
                }
                return el;
            },
        };
    }

    /// <summary>Right-hand id column of a chip: "CT 149", ".49" (without an IP, ".149" from a numeric ref, or "DHCP"); a VLAN bar when it
    /// differs from the zone's.</summary>
    private void ChipIds(SvgEl el, ItemNode g, double x, double y, double w, double h, string? zoneVlan)
    {
        if (g.TypeLabel is { } id)
        {
            var node = g.ClusterNode is null ? "" : $" · {g.ClusterNode}";
            el.Add(d.Text(x + w - 12, y + 21, $"{id}{node}", 12, T.Faint, 500, "end", mono: true));
        }
        el.Add(d.Text(x + w - 12, y + 37, Commands.Dhcp.Shown(Search.ShownIp(Ctx.Project, g), g.Dhcp), 11, T.Faint, 500, "end", mono: true));
        if (g.Vlan is not null && g.Vlan != zoneVlan)
            el.Add(d.Fill(x, y + 8, 4, h - 16, Ctx.VlanColor(g.Vlan), 2));
    }

    private double IdsWidth(ItemNode g)
    {
        var a = g.TypeLabel is { } id ? d.Width($"{id}{(g.ClusterNode is null ? "" : $" · {g.ClusterNode}")}", 12, 500, true) : 0;
        var b = d.Width(Commands.Dhcp.Shown(Search.ShownIp(Ctx.Project, g), g.Dhcp), 11, 500, true);
        return Math.Max(a, b) + 20;
    }

    /// <summary>A chip's name, with a small dot after it per overlay network the item is a member of.</summary>
    private SvgEl? Name(ItemNode g, double x, double y, double max)
    {
        var overlays = Ctx.OverlaysOf(g);
        if (overlays.Count == 0) return d.Text(x, y, g.Name, 14.5, T.Text, 600, maxWidth: max);
        var room = max - Draw.DotsWidth(overlays.Count, 10);
        return d.Group()
            .Add(d.Text(x, y, g.Name, 14.5, T.Text, 600, maxWidth: room))
            .Add(d.OverlayDots(x + Math.Min(d.Width(g.Name, 14.5, 600), room) + 6, y - 5, overlays, 4, 10));
    }

    /// <summary>The item's first icon, or the glyph of its type when it has none.</summary>
    public static string IconOf(ItemNode g) => g.Icons.Count > 0 ? g.Icons[0] : Templates.Template.ItemGlyph(g.Type);

    /// <summary>A chip drawn at its place in a column, with its region (and those of the items inside it, and where items can be
    /// dropped into it); returns the element and its height.</summary>
    private (SvgEl El, double H) Placed(ItemNode g, double x, double y, double w, string? zoneVlan, List<HitRegion> regions)
    {
        if (dev.Guests.Holds(g))
        {
            var at = regions.Count;
            var guest = dev.Guests.Chip(g, x, y, w, zoneVlan, regions);
            // its own region before those of the items inside it
            regions.Insert(at, new HitRegion(g.Id, "item", new Rect(x, y, w, guest.H)));
            return guest;
        }
        var h = ChipHeight(g, w);
        dev.Guests.Regions(g, new Rect(x, y, w, h), regions);
        return (Chip(g, x, y, w, zoneVlan), h);
    }

    public SvgEl Chip(ItemNode g, double x, double y, double w, string? zoneVlan) =>
        dev.Guests.Holds(g) ? dev.Guests.Chip(g, x, y, w, zoneVlan, null).El : Face(g, x, y, w, zoneVlan).El;

    /// <summary>
    /// The chip's frame and header: icons, name, note, host, the id column, the rows. The frame is <paramref name="extra"/>
    /// taller than the header (the items inside a guest go there), and darker then, like a card; <paramref name="noteBelow"/>:
    /// the note is drawn under them instead. Returns the element and the header's height.
    /// </summary>
    internal (SvgEl El, double H) Face(ItemNode g, double x, double y, double w, string? zoneVlan, double extra = 0, bool noteBelow = false,
        BoxBorder? border = null)
    {
        if (g.HasPool) return _pool.Box(g, x, y, w, card: false, zoneVlan, extra);
        var el = d.Group("chip");
        var fill = extra > 0 || border == BoxBorder.Dotted ? T.Panel : T.Chip;
        // a box in a card: dashed, or dotted for something outside the lab
        var (stroke, sw, dash) = border switch
        {
            BoxBorder.Dashed => (g.Vlan is not null ? Ctx.VlanColor(g.Vlan) + "cc" : T.Muted + "aa", 1.3, "5 4"),
            BoxBorder.Dotted => (T.Muted + "aa", 1.2, "2 4"),
            _ => (T.Border, 1.0, (string?)null),
        };
        if (border == BoxBorder.Dashed && g.Vlan is not null) fill = Ctx.VlanColor(g.Vlan) + "16";
        var note = noteBelow ? null : g.Note;
        if (g.Rows.Count > 0)
        {
            var h = FaceHeight(g, w);
            el.Add(d.Rect(x, y, w, h + extra, rx: 9, fill: fill, stroke: stroke, sw: sw, dash: dash));
            var idsW = IdsWidth(g);
            // rows without icons of their own (a pool's shares): the item's icon goes in the header instead
            var tx = x + 14;
            if (g.Rows.All(r => r.Icon is null))
            {
                el.Add(d.Icon(IconOf(g), x + 12, y + 12, 26));
                tx = x + 46;
            }
            el.Add(Name(g, tx, y + 22, x + w - tx - 6 - idsW));
            el.Add(d.Text(tx, y + 38, note, 11.5, T.Muted, maxWidth: x + w - tx - 6 - idsW));
            ChipIds(el, g, x, y, w, h + extra, zoneVlan);
            if (NicsH(g) > 0) el.Add(dev.InterfaceRows(g.Interfaces!, x + 14, y + 48, w - 26));
            for (var k = 0; k < g.Rows.Count; k++)
                el.Add(dev.Row(g.Rows[k], x + 14, y + 50 + NicsH(g) + k * 21, 126, w - 26));
            if (g.Docker) el.Add(dev.DockerBadge(x + 2, y + 2));
            return (el, h);
        }
        el.Add(d.Rect(x, y, w, ChipH + NicsH(g) + extra, rx: 9, fill: fill, stroke: stroke, sw: sw, dash: dash));
        var nx = NameX(g, x);
        var icons = g.Icons.Count > 0 ? g.Icons.Take(4).ToList() : [IconOf(g)];
        if (icons.Count == 4)
            for (var k = 0; k < 4; k++) el.Add(d.Icon(icons[k], x + 12 + k % 2 * 23, y + 13 + k / 2 * 21, 19));
        else
        {
            var isz = icons.Count <= 1 ? 32 : 26;
            var ix = x + 10;
            foreach (var ic in icons)
            {
                el.Add(d.Icon(ic, ix, y + (ChipH - isz) / 2, isz));
                ix += isz + 4;
            }
        }
        var avail = x + w - nx - IdsWidth(g);
        el.Add(Name(g, nx, y + 21, avail));
        el.Add(d.Text(nx, y + 37, note, 11.5, T.Muted, maxWidth: avail));
        var (name, ncol) = Ctx.Hostname(g.Host, g.Internal);
        if (name is not null)
        {
            var lan = g.Exposure == "local";
            var hostMax = x + w - nx - 12 - (lan ? 36 : 0);
            el.Add(d.Text(nx, y + 54, name, 11.5, ncol ?? T.Muted, 500, mono: true, maxWidth: hostMax));
            if (lan)
            {
                var hw = Math.Min(d.Width(name, 11.5, 500, true), hostMax);
                el.Add(d.Pill(nx + hw + 8, y + 44, "LAN", T.Muted, 9.5, mono: true, pad: 4, h: 14).El);
            }
        }
        var faceH = ChipH + NicsH(g);
        ChipIds(el, g, x, y, w, faceH + extra, zoneVlan);
        if (NicsH(g) > 0) el.Add(dev.InterfaceRows(g.Interfaces!, x + 14, y + 62, w - 26));
        if (g.Docker) el.Add(dev.DockerBadge(x + 2, y + 2));
        return (el, faceH);
    }

    /// <summary>
    /// How wide a chip wants to be to show all of its text (a box in a card): the name with its overlay dots, the note, the host
    /// line and the id column, or its rows.
    /// </summary>
    internal double NaturalWidth(ItemNode g)
    {
        if (g.HasPool) return _pool.NaturalWidth(g, card: false);
        var dots = Draw.DotsWidth(Ctx.OverlaysOf(g).Count, 10);
        var text = Math.Max(d.Width(g.Name, 14.5, 600) + dots, d.Width(g.Note, 11.5));
        if (g.Rows.Count > 0)
        {
            var tx = g.Rows.All(r => r.Icon is null) ? 46 : 14;
            var rows = g.Rows.Max(r =>
            {
                var after = !string.IsNullOrWhiteSpace(r.Host) ? d.Width(Ctx.Fqdn(r.Host!), 11, 500, true) : d.Width(r.Note, 11.5);
                return after > 0 ? 14 + 126 + after : 14 + 24 + d.Width(r.Name, 12.5, 600);
            });
            return Math.Max(tx + text + 6 + IdsWidth(g), rows + 12);
        }
        var (host, _) = Ctx.Hostname(g.Host, g.Internal);
        var hostW = host is null ? 0 : d.Width(host, 11.5, 500, true) + (g.Exposure == "local" ? 36 : 0) + 12 - IdsWidth(g);
        return NameX(g, 0) + Math.Max(text, hostW) + IdsWidth(g) + 4;
    }

    /// <summary>Where a plain chip's name starts: right of its icons.</summary>
    private static double NameX(ItemNode g, double x)
    {
        var icons = g.Icons.Count > 0 ? Math.Min(4, g.Icons.Count) : 1;
        if (icons == 4) return x + 68;
        var isz = icons <= 1 ? 32 : 26;
        return x + 10 + icons * (isz + 4) + 6;
    }

    /// <summary>Room for the note on a chip <paramref name="w"/> wide (its name's room: the id column takes the rest).</summary>
    internal double NoteRoom(ItemNode g, double w)
    {
        if (g.HasPool) return double.MaxValue;
        var tx = g.Rows.Count > 0 ? g.Rows.All(r => r.Icon is null) ? 46 : 14 : NameX(g, 0);
        return w - tx - IdsWidth(g) - (g.Rows.Count > 0 ? 6 : 0);
    }
}
