using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Physical device card (folder tab "name · type"; body: icon, model, IP · hostname, OS), with optional
/// port row, SSID list, hardware tiles, services grid, item cards and zones (DMZ, Docker, Storage) inside.
/// </summary>
internal sealed class DeviceRenderer(Draw d)
{
    public const double Tab = 34;
    private const double HwW = 230, HwH = 58, HwGap = 6;
    private const double SvcW = 190, SvcH = 50;
    private const double ItemW = 480;
    /// <summary>Room for the glyph a role draws in the tab (a cloud host's cloud).</summary>
    private const double TabGlyph = 24;
    private const double ColGap = 20;
    /// <summary>Between the services (or the hardware and the services) and the items and zones under them.</summary>
    private const double InsideGap = 18;
    private const double PortPitch = 54;
    /// <summary>Longest field line on a card; longer values end in "…".</summary>
    private const double FieldLineMax = 360;
    /// <summary>Closest a cable enters to a card's left or right end.</summary>
    private const double EdgeEnd = 28;
    /// <summary>Radius of a card's corners: a speed tag stays left of where the right corner starts to round.</summary>
    private const double Corner = 12;

    private RenderContext Ctx => d.Ctx;
    private Themes.Theme T => Ctx.Theme;
    private PoolRenderer? _pool;

    /// <summary>Where the tab's "name · type" text ends (the overlay dots go after it).</summary>
    private double TabTextEnd(string name, string type, string? glyph) =>
        16 + (glyph is null ? 0 : TabGlyph) + d.Width(name, 20, 700) + 7 + d.Width("·", 20, 700) + 7 + d.Width(type, 14, 600);

    /// <summary>The folder tab's width: "name · type", a glyph before it and one dot per overlay network after it.</summary>
    public double TabWidth(string name, string type, string? glyph = null, int overlays = 0) =>
        TabTextEnd(name, type, glyph) + 18 + Draw.DotsWidth(overlays);

    /// <summary>Glyph drawn in the tab before the name: a cloud on cloud hosts (VPS, off-site services).</summary>
    public static string? TabGlyphOf(DeviceNode n) => n.Role == "cloud" ? "glyph-cloud" : null;

    /// <summary>A cluster's NODES line: chips wrap at the card's width, but not before this.</summary>
    private const double NodesWrap = 560;
    private const double NodeChipH = 26, NodeChipMax = 220;

    /// <summary>A cluster's nodes that are in the diagram, in its order: name and icon (its own, else its kind's glyph).</summary>
    private List<(string Name, string Icon)> MembersOf(DeviceNode n)
    {
        if (n.Members is not { Count: > 0 } ids) return [];
        var list = new List<(string, string)>();
        foreach (var id in ids)
            switch (Ctx.Project.Find(id))
            {
                case DeviceNode m: list.Add((m.Name, m.Icons.FirstOrDefault() ?? "glyph-server")); break;
                case ItemNode i: list.Add((i.Name, ZoneRenderer.IconOf(i))); break;
            }
        return list;
    }

    /// <summary>Card body with a folder tab on its top-left edge (a dashed border for a cluster).</summary>
    public SvgEl Folder(double x, double y, double w, double h, double tabW, string fill, string stroke, double sw, string? dash = null)
    {
        var t = y - Tab;
        const double r = Corner, rt = 9, sl = 16;
        string F(double v) => Draw.F(v);
        var path = $"M{F(x)},{F(y + h - r)} L{F(x)},{F(t + rt)} Q{F(x)},{F(t)} {F(x + rt)},{F(t)} L{F(x + tabW - sl)},{F(t)} " +
                   $"C{F(x + tabW - sl / 3)},{F(t)} {F(x + tabW - sl / 3)},{F(y)} {F(x + tabW + sl / 2)},{F(y)} " +
                   $"L{F(x + w - r)},{F(y)} Q{F(x + w)},{F(y)} {F(x + w)},{F(y + r)} L{F(x + w)},{F(y + h - r)} " +
                   $"Q{F(x + w)},{F(y + h)} {F(x + w - r)},{F(y + h)} L{F(x + r)},{F(y + h)} Q{F(x)},{F(y + h)} {F(x)},{F(y + h - r)} Z";
        var e = d.Path(path, fill, stroke, sw);
        if (dash is not null) e.A("stroke-dasharray", dash);
        return e;
    }

    public SvgEl TabTitle(double x, double y, string name, string type, string? glyph = null)
    {
        var e = new SvgEl("text").A("x", x + 16 + (glyph is null ? 0 : TabGlyph)).A("y", y - 10).A("font-family", Draw.Sans).A("fill", T.Text);
        e.Add(Set(new SvgEl("tspan").A("font-size", 20).A("font-weight", "700"), Ctx.Sub(name)));
        e.Add(Set(new SvgEl("tspan").A("dx", 7).A("font-size", 20).A("font-weight", "700").A("fill-opacity", 0.6), "·"));
        e.Add(Set(new SvgEl("tspan").A("dx", 7).A("font-size", 14).A("font-weight", "600"), Ctx.Sub(type)));
        return e;
    }

    private static SvgEl Set(SvgEl e, string text)
    {
        e.Text = text;
        return e;
    }

    public NodeLayout Render(DeviceNode n)
    {
        var p = Ctx.Project;
        var g = d.Group("node device");
        var regions = new List<HitRegion>();
        var ports = new Dictionary<string, PortAnchor>();
        const double B = Tab;   // body top
        var glyph = TabGlyphOf(n);
        var overlays = Ctx.OverlaysOf(n);
        var tabW = TabWidth(n.Name, n.Type, glyph, overlays.Count);

        var color = Ctx.VlanColor(n.Vlan, T.TrunkBorder);
        // a cluster isn't a box of its own: its border is dashed, and lighter than a server's
        var stroke = n.IsCluster ? (n.Vlan is null || n.Trunk ? T.Muted : color) : n.Trunk || n.Vlan is null ? T.TrunkBorder : color + "aa";
        var addrColor = n.Vlan is null ? T.Trunk : color;
        var fill = n.Role switch { "switch" => T.SwitchFill, "server" => "#0f151e", _ => T.Panel };
        var sw = n.Role == "server" ? 2 : 1.6;

        // ---- header: icons + model / address / OS / config
        var body = new List<SvgEl?>();
        var icons = n.Icons.Take(3).ToList();
        var ix = 14.0;
        foreach (var ic in icons)
        {
            body.Add(d.Icon(ic, ix, B + 15, 54));
            ix += 58;
        }
        var tx = ix + 8;
        var ip = Dhcp.Shown(n.Ip, n.Dhcp);
        var hasAddr = ip is not null || n.Host is not null || n.Internal is not null;
        // fields marked "show": one muted line each, under the OS / extra line
        var fieldLines = Ctx.ShownFields(n).Select(f => $"{f.Name}: {f.Value}").ToList();
        var lastLine = 0.0;   // baseline of the last header line (body coordinates), when fields add lines
        if (n.Model is not null)
        {
            var dy = n.Os is null && n.Config is null && fieldLines.Count == 0 ? 8 : 0;
            body.Add(d.Text(tx, B + 28 + dy, n.Model, 14, T.Text, 500));
            if (hasAddr) body.Add(d.Addr(tx, B + 48 + dy, ip, n.Host, n.Internal, addrColor));
            body.Add(d.Text(tx, B + 66, n.Os, 12, T.Muted));
            body.Add(d.Text(tx, B + 84, n.Config, 12, T.Faint));
            if (fieldLines.Count > 0)
            {
                var fy = (n.Config is not null ? 84 : n.Os is not null ? 66 : hasAddr ? 48 : 28) + 18.0;
                foreach (var line in fieldLines)
                {
                    body.Add(d.Text(tx, B + fy, line, 12, T.Muted, maxWidth: FieldLineMax));
                    lastLine = fy;
                    fy += 18;
                }
            }
        }
        else
        {
            // no model (self-built, or not filled in yet): no model line; the other lines sit centred next to the icon
            var rows = new List<Func<double, SvgEl?>>();
            if (hasAddr) rows.Add(y => d.Addr(tx, y, ip, n.Host, n.Internal, addrColor));
            if (n.Os is not null) rows.Add(y => d.Text(tx, y, n.Os, 12, T.Muted));
            if (n.Config is not null) rows.Add(y => d.Text(tx, y, n.Config, 12, T.Faint));
            foreach (var line in fieldLines) rows.Add(y => d.Text(tx, y, line, 12, T.Muted, maxWidth: FieldLineMax));
            // centred while they fit next to the icon; more lines start at the model line's height and grow the card
            var top = Math.Max(28, 46 - (rows.Count - 1) * 9.0);
            for (var i = 0; i < rows.Count; i++) body.Add(rows[i](B + top + i * 18));
            if (fieldLines.Count > 0) lastLine = top + (rows.Count - 1) * 18;
        }
        var headerTextW = new[]
        {
            d.Width(n.Model, 14, 500), Draw.AddrWidth(Ctx, ip, n.Host, n.Internal),
            d.Width(n.Os, 12), d.Width(n.Config, 12),
            fieldLines.Count == 0 ? 0 : fieldLines.Max(l => Math.Min(FieldLineMax, d.Width(l, 12))),
        }.Max();
        var headerRight = tx + headerTextW;
        var band = n.Config is not null ? 96.0 : 86.0;
        if (fieldLines.Count > 0) band = Math.Max(band, lastLine + 12);
        var minW = Math.Max(headerRight + 24, tabW + 40);
        // icons and text lines: links into the card keep off them
        regions.Add(Block(8, B + 8, headerRight, band - 12));

        // ---- port row: one row of jacks, or two (each run of one port type fills its own columns); a port may sit in a
        // second row at the bottom of the card instead (a firewall's LAN ports, cabled down to the switch)
        var rowPorts = n.ShowPortRow ? n.Ports : [];
        // a patch panel's jacks are pairs, front and rear: they stay together at the top
        var topPorts = rowPorts.Where(pt => !pt.AtBottom || n.HasPatchPairs).ToList();
        var bottomPorts = rowPorts.Where(pt => pt.AtBottom && !n.HasPatchPairs).ToList();
        var jackRows = PortRows(n);
        if (rowPorts.Count > 0 && n.HasPatchPairs && jackRows == 1)
        {
            var left = Math.Max(headerRight + 36, tabW + 24);
            const double pitch = 78;
            for (int i = 0; i < rowPorts.Count; i += 2)
            {
                var cx = left + (i / 2 + 0.5) * pitch;
                var front = rowPorts[i];
                var rear = rowPorts[i + 1];
                var jack = d.Group("patch-jack");
                jack.Add(d.Text(cx, B + 17, front.Id[1..], 12, T.Muted, 600, "middle", mono: true));
                var upper = PatchFrame(n, front, p.LinkAt(n.Id, front.Id));
                var lower = PatchFrame(n, rear, p.LinkAt(n.Id, rear.Id));
                if (upper == lower)
                    jack.Add(d.Rect(cx - 29, B + 42, 58, 48, rx: 5, fill: upper.Fill, stroke: upper.Stroke, sw: 1.5));
                for (int side = 0; side < 2; side++)
                {
                    var port = side == 0 ? front : rear;
                    var top = B + 42 + side * 24;
                    var ax = cx + (side == 0 ? -JackLane : JackLane);
                    var face = new Rect(cx - 29, top, 58, 24);
                    ports[port.Id] = new PortAnchor(port.Id, new Pt(ax, B), new Pt(ax, 0), true)
                    {
                        Jack = face,
                        FaceHit = new Rect(cx - 35, top - (side == 0 ? 22 : 0), 70, 46)
                    };
                    var half = d.Group(side == 0 ? "patch-front" : "patch-rear");
                    var peer = JackLabel(n, port, out var free);
                    var (faceFill, faceStroke) = side == 0 ? upper : lower;
                    half.Add(new SvgEl("title") { Text = Ctx.Sub($"{port.Label ?? port.Id} · {peer}") });
                    half.Add(upper == lower ? d.Fill(cx - 29, top, 58, 24, "transparent", 0)
                        : d.Rect(cx - 29, top, 58, 24, rx: 3, fill: faceFill, stroke: faceStroke, sw: 1.5));
                    half.Add(d.Text(cx, side == 0 ? top - 6 : top + 51, peer, JackLabelSize,
                        free ? T.Faint : T.Muted, JackLabelWeight, "middle", maxWidth: pitch - 6));
                    jack.Add(half);
                }
                jack.Add(d.Path($"M{Draw.F(cx - 16)},{Draw.F(B + 82)} v-24 h7 v-7 h18 v7 h7 v24 z", T.JackHole)
                    .A("pointer-events", "none"));
                jack.Add(d.Ticks(cx, B + 93, rear.Untagged, rear.Tagged));
                body.Add(jack);
            }
            band = Math.Max(band, 128);
            minW = Math.Max(minW, left + pitch * (rowPorts.Count / 2) + 12);
            regions.Add(Block(left, B + 4, pitch * (rowPorts.Count / 2), 120));
        }
        else if (topPorts.Count > 0)
        {
            band = Math.Max(band, 112) + (jackRows - 1) * JackRowPitch;
            var rowX = Math.Max(headerRight + 36, tabW + 24);
            var px = JackGroup(n, topPorts, rowX, B + 30, below: false, body, ports);
            minW = Math.Max(minW, px + 14);
            regions.Add(Block(rowX - 8, B + 12, px - rowX + 6, 96 + (jackRows - 1) * JackRowPitch));   // jacks, their labels and what they connect to
        }

        var outlets = new Dictionary<int, PortAnchor>();
        if (n.HasPowerRow)
        {
            var groups = n.OutletGroups ?? [];
            var heading = groups.Count > 0 ? 26 : 0;
            band = Math.Max(band, 112 + heading);
            const double w = 48, pitch = w + 10;
            var start = Math.Max(minW + 12, tabW + 24 + (n.ShowPortRow ? 0 : n.Ports.Count * PortPitch));
            var x = start;
            for (var first = 1; first <= n.Outlets;)
            {
                var group = groups.Find(g => g.First == first);
                var last = Math.Clamp(group?.Last ?? first, first, n.Outlets);
                var span = (last - first) * pitch + w;
                var padding = 0.0;
                if (group is not null)
                {
                    if (first > 1) x += 8;
                    var titleWidth = d.Width(group.Title, 12, 600);
                    padding = Math.Max(0, Math.Ceiling((Math.Min(titleWidth, 180) + 12 - span) / 2));
                    var groupWidth = span + 2 * padding;
                    var header = d.Group("outlet-group");
                    header.Add(d.Text(x + groupWidth / 2, B + 19, group.Title, 12, T.Text, 600, "middle", maxWidth: groupWidth - 12));
                    header.Add(d.Line([new(x, B + 30), new(x, B + 26), new(x + groupWidth, B + 26), new(x + groupWidth, B + 30)], T.TrunkBorder, 1.5, r: 2));
                    if (titleWidth > groupWidth - 12) header.Add(new SvgEl("title") { Text = Ctx.Sub(group.Title) });
                    body.Add(header);
                }
                x += padding;
                for (var i = first; i <= last; i++)
                {
                    var jack = new Rect(x, B + 30 + heading, w, JackH);
                    outlets[i] = new PortAnchor(i.ToString(), new Pt(jack.Cx, B), new Pt(jack.Cx, 0), true) { Jack = jack };
                    body.Add(Outlet(n, i, jack));
                    x += pitch;
                }
                x += padding;
                if (group is not null && last < n.Outlets) x += 8;
                first = last + 1;
            }
            minW = x + 14;
            regions.Add(Block(start - 8, B + 12, x - start + 6, 96 + heading));
        }

        var y = B + band;

        // ---- a cluster's nodes: a NODES heading and a chip per member (also on a card that keeps members after Change type)
        var members = MembersOf(n);
        if (members.Count > 0 || (n.IsCluster && Ctx.Options.Editor))
        {
            body.Add(d.Text(18, y + 10, Ctx.L("Nodes").ToUpperInvariant(), 11, T.Faint, 600, ls: 1.2));
            if (members.Count == 0)
            {
                body.Add(d.Text(18, y + 34, Ctx.L("no nodes yet: pick them in the panel"), 12, T.Faint));
                minW = Math.Max(minW, 18 + d.Width(Ctx.L("no nodes yet: pick them in the panel"), 12) + 20);
                y += 48;
            }
            else
            {
                // chips flow left to right and wrap at the card's width (at least NodesWrap)
                var wrap = Math.Max(Math.Max(minW, NodesWrap), n.W ?? 0) - 18;
                double cx = 18, cy = y + 20, right = 0;
                foreach (var (name, icon) in members)
                {
                    var cw = Math.Min(NodeChipMax, 34 + d.Width(name, 12.5, 600) + 10);
                    if (cx > 18 && cx + cw > wrap)
                    {
                        cx = 18;
                        cy += NodeChipH + 6;
                    }
                    body.Add(d.Rect(cx, cy, cw, NodeChipH, rx: 7, fill: T.Chip, stroke: T.Border, sw: 1));
                    body.Add(d.Icon(icon, cx + 8, cy + 5, 16));
                    body.Add(d.Text(cx + 30, cy + 17, name, 12.5, T.Text, 600, maxWidth: cw - 40));
                    right = Math.Max(right, cx + cw);
                    cx += cw + 6;
                }
                regions.Add(Block(14, y, right - 10, cy + NodeChipH - y));
                minW = Math.Max(minW, right + 18);
                y = cy + NodeChipH + 12;
            }
        }

        // ---- interfaces: the addresses besides the main one
        if (n.Interfaces is { Count: > 0 } nics)
        {
            body.Add(d.Text(18, y + 10, Ctx.L("Interfaces").ToUpperInvariant(), 11, T.Faint, 600, ls: 1.2));
            var nicW = InterfacesWidth(nics);
            body.Add(InterfaceRows(nics, 20, y + 20, nicW));
            minW = Math.Max(minW, nicW + 40);
            regions.Add(Block(14, y, nicW + 12, 20 + nics.Count * NicH));
            y += 20 + nics.Count * NicH + 8;
        }

        // ---- SSIDs
        if (n.Ssids.Count > 0)
        {
            body.Add(d.Text(18, y + 10, Ctx.L("SSIDs"), 11, T.Faint, 600, ls: 1.2));
            var tagX = 150.0;
            for (var i = 0; i < n.Ssids.Count; i++)
                tagX = Math.Max(tagX, 36 + d.Width(Ctx.SsidName(n.Ssids[i], i), 13, 500) + 16);
            for (var i = 0; i < n.Ssids.Count; i++)
            {
                var s = n.Ssids[i];
                var sy = y + 20 + i * 17;
                var col = s.Vlan is not null ? Ctx.VlanColor(s.Vlan) : T.Trunk;
                body.Add(new SvgEl("circle").A("cx", 24).A("cy", sy + 5).A("r", 4).A("fill", col));
                body.Add(d.Text(36, sy + 9, Ctx.SsidName(s, i), 13, T.Text, 500));
                if (s.Vlans.Count > 0)
                {
                    body.Add(d.Text(tagX, sy + 9, "PPSK", 11, T.Trunk, 700, mono: true));
                    for (var j = 0; j < s.Vlans.Count; j++)
                        body.Add(new SvgEl("circle").A("cx", tagX + 44 + j * 13).A("cy", sy + 5).A("r", 4.5).A("fill", Ctx.VlanColor(s.Vlans[j])));
                    minW = Math.Max(minW, tagX + 44 + s.Vlans.Count * 13 + 16);
                }
                else if (s.Vlan is not null)
                {
                    body.Add(d.Text(tagX, sy + 9, Ctx.VlanTag(s.Vlan), 12, col, 500, mono: true));
                    minW = Math.Max(minW, tagX + d.Width(Ctx.VlanTag(s.Vlan), 12, 500, true) + 20);
                }
            }
            regions.Add(Block(14, y, Math.Max(tagX + 60, 200), 20 + n.Ssids.Count * 17));
            y += 20 + n.Ssids.Count * 17 + 8;
        }

        // ---- content: hardware | services | items | zones side by side, or the items and zones under the services (the
        // hardware a column on the left) or under both (itemsAt)
        var items = p.Children(n.Id).OfType<ItemNode>().ToList();
        var zones = p.Children(n.Id).OfType<ZoneNode>().ToList();
        var hasContent = n.Hardware.Count > 0 || n.Services.Count > 0 || items.Count > 0 || zones.Count > 0
                         || (Ctx.Options.Editor && n.Role is "server" or "cluster");
        var contentBottom = y;
        if (hasContent)
        {
            var y0 = y + 6;
            var x = 20.0;
            var right = x;
            if (n.Hardware.Count > 0)
            {
                body.Add(d.Text(x + 2, y0 + 12, Ctx.L("Hardware").ToUpperInvariant(), 11.5, T.Hardware, 700, ls: 1.4));
                for (var i = 0; i < n.Hardware.Count; i++)
                {
                    var hy = y0 + 22 + i * (HwH + HwGap);
                    body.Add(HardwareTile(n.Hardware[i], x, hy, HwW));
                    regions.Add(Tile(n, "hardware", i, new Rect(x, hy, HwW, HwH)));
                }
                contentBottom = Math.Max(contentBottom, y0 + 22 + n.Hardware.Count * (HwH + HwGap) - HwGap);
                regions.Add(Block(x, y0, HwW, 22 + n.Hardware.Count * (HwH + HwGap) - HwGap));
                x += HwW + ColGap;
                right = x - ColGap;
            }
            var servicesX = x;
            var servicesBottom = y0;
            if (n.Services.Count > 0)
            {
                var cols = ServiceColumns(n);
                body.Add(d.Text(x + 2, y0 + 12, Ctx.L("Services").ToUpperInvariant(), 11.5, T.Hardware, 700, ls: 1.4));
                for (var i = 0; i < n.Services.Count; i++)
                {
                    var sx = x + i % cols * (SvcW + 9);
                    var sy = y0 + 22 + i / cols * (SvcH + 8);
                    body.Add(ServiceTile(n.Services[i], sx, sy));
                    regions.Add(Tile(n, "service", i, new Rect(sx, sy, SvcW, SvcH)));
                }
                servicesBottom = y0 + 22 + (n.Services.Count + cols - 1) / cols * (SvcH + 8) - 8;
                contentBottom = Math.Max(contentBottom, servicesBottom);
                regions.Add(Block(x, y0, cols * (SvcW + 9) - 9, servicesBottom - y0));
                x += cols * (SvcW + 9) - 9 + ColGap;
                right = x - ColGap;
            }
            // where the items and zones start: beside the services, under them, or under the hardware and the services
            var top = y0;
            var mode = n.ItemsAt ?? ItemsAt.Side;
            if (mode == ItemsAt.BelowServices && n.Services.Count > 0)
            {
                x = servicesX;
                top = servicesBottom + InsideGap;
            }
            else if (mode == ItemsAt.Below && (n.Hardware.Count > 0 || n.Services.Count > 0))
            {
                x = 20;
                top = contentBottom + InsideGap;
            }
            // zones grow to the content beside them; under both, only to the items' list
            var below = top > y0 && mode == ItemsAt.Below;
            var stretch = below ? top : contentBottom;
            // a server without anything inside shows where VMs go (in the editor); other devices show it while an item is dragged
            if (items.Count > 0 || (Ctx.Options.Editor && n.Role is "server" or "cluster" && zones.Count == 0))
            {
                var gy = top;
                var slots = new List<Slot>();
                var siblings = p.Children(n.Id).ToList();
                // one width for the list: an item card's, or more for a guest card with its items in columns
                var listW = items.Aggregate(ItemW, (m, i) => Math.Max(m, Guests.CardWidth(i, ItemW)));
                foreach (var item in items)
                {
                    slots.Add(new Slot(gy - 7, siblings.IndexOf(item)));
                    var at = regions.Count;
                    var (el, h) = ItemCard(item, x, gy, listW, regions);
                    body.Add(el);
                    // its own region before those of the items inside it
                    if (Guests.Holds(item)) regions.Insert(at, new HitRegion(item.Id, "item", new Rect(x, gy, listW, h)));
                    else Guests.Regions(item, new Rect(x, gy, listW, h), regions);
                    gy += h + 14;
                }
                var listBottom = items.Count > 0 ? gy - 14 : gy + 60;
                if (items.Count == 0)
                    body.Add(EmptyHint(x, gy, listW, 60, n.IsCluster ? Ctx.L("drop workloads or zones here") : Ctx.L("drop VMs, containers or apps here")));
                slots.Add(new Slot(items.Count > 0 ? listBottom + 7 : gy + 30, siblings.Count));
                regions.Add(new HitRegion(n.Id + ":items", "itemList", new Rect(x, top, listW, listBottom - top + 7))
                { Slots = slots, Container = n.Id, Accepts = "item" });
                contentBottom = Math.Max(contentBottom, listBottom);
                stretch = Math.Max(stretch, listBottom);
                x += listW + ColGap;
                right = Math.Max(right, x - ColGap);
            }
            var zoneLayouts = zones.Select(z => new ZoneRenderer(d, this).Layout(z)).ToList();
            var zoneH = Math.Max(stretch - top, zoneLayouts.Count > 0 ? zoneLayouts.Max(z => z.MinHeight) : 0);
            foreach (var zl in zoneLayouts)
            {
                body.Add(zl.Render(x, top, zoneH, regions));
                x += zl.Width + ColGap;
                right = Math.Max(right, x - ColGap);
            }
            if (zoneLayouts.Count > 0) contentBottom = Math.Max(contentBottom, top + zoneH);
            minW = Math.Max(minW, right + 20);
        }

        // ---- the port row at the bottom: the jacks that sit under the content (a firewall's LAN ports)
        if (bottomPorts.Count > 0)
        {
            var rowTop = hasContent ? contentBottom + 8 : y;
            var px = JackGroup(n, bottomPorts, 22, rowTop + 26, below: true, body, ports);
            minW = Math.Max(minW, px + 14);
            regions.Add(Block(14, rowTop + 8, px - 14 + 6, 96 + (jackRows - 1) * JackRowPitch));
            contentBottom = rowTop + 92 + (jackRows - 1) * JackRowPitch;
            hasContent = true;
        }

        // ---- ports without a row: anchors along the top edge, right of the tab
        var edgePorts = n.ShowPortRow ? [] : n.Ports;
        var rightRoom = new Dictionary<string, double>();
        var edgeStart = tabW + EdgeEnd;   // top edge: right of the folder tab
        for (var i = 0; i < edgePorts.Count; i++)
        {
            var px = tabW + 34 + i * PortPitch;
            ports[edgePorts[i].Id] = new PortAnchor(edgePorts[i].Id, new Pt(px, B), new Pt(px, 0), false);
            // the cable's speed tag sits right of where the cable enters: it stays left of the rounded corner where the
            // edge has room, and never reaches past the card's side (a very narrow card grows a little for it)
            var tag = Ctx.Project.LinkAt(n.Id, edgePorts[i].Id) is { } cable ? LinkRenderer.TagRoom(Ctx, cable) : 0;
            rightRoom[edgePorts[i].Id] = Math.Max(EdgeEnd, tag + Corner);
            minW = Math.Max(minW, Math.Max(px + 30, edgeStart + tag));
        }

        var width = Math.Max(n.W ?? 0, Math.Ceiling(minW));
        var bodyH = (hasContent ? contentBottom + 20 : y) - B;
        if (n.Ssids.Count == 0 && n.Interfaces is not { Count: > 0 } && !hasContent) bodyH = Math.Max(bodyH, band);
        var height = B + bodyH;

        foreach (var (number, outlet) in outlets)
            outlets[number] = outlet with { Bottom = outlet.Top with { Y = height } };

        foreach (var key in ports.Keys.ToList())
        {
            var a = ports[key] with { Bottom = ports[key].Top with { Y = height } };
            // cables to ports without a row may enter anywhere along the edge (top: right of the folder tab),
            // leaving room for the speed tag on the right; the resting spot moves into that range too
            if (!a.OnRow)
            {
                var right = Math.Max(edgeStart, width - rightRoom[key]);
                var x = Math.Min(a.Top.X, right);
                a = a with
                {
                    Top = a.Top with { X = x },
                    Bottom = a.Bottom with { X = x },
                    SlideTop = (edgeStart, right),
                    SlideBottom = (EdgeEnd, right),
                };
            }
            ports[key] = a;
        }

        g.Add(Folder(0, B, width, bodyH, tabW, fill, stroke, sw, n.IsCluster ? "9 6" : null));
        if (glyph is not null) g.Add(d.Icon(glyph, 14, B - Tab + 8, 20));
        g.Add(Ctx.Link(n, TabTitle(0, B, n.Name, n.Type, glyph)));
        if (overlays.Count > 0) g.Add(d.OverlayDots(TabTextEnd(n.Name, n.Type, glyph) + 10, B - Tab / 2, overlays));
        g.AddRange(body.OfType<SvgEl>());
        return new NodeLayout { Node = n, Width = width, Height = height, Element = g, Ports = ports, Outlets = outlets, Regions = regions, BodyTop = B, TabW = tabW, Name = new Rect(0, 0, tabW, B) };
    }

    /// <summary>
    /// Lays out and draws one group of port-row jacks (the row at the top, or the one at the bottom), from <paramref name="x"/>
    /// with the first row's jacks at <paramref name="jackY"/>, and sets their anchors (the bottom anchors' y is set once the
    /// card's height is known). Returns the x right of the last jack.
    /// </summary>
    private double JackGroup(DeviceNode n, List<Port> group, double x, double jackY, bool below, List<SvgEl?> body, Dictionary<string, PortAnchor> ports)
    {
        var rows = PortRows(n);
        var px = x;
        var jacks = new List<(Port Port, double Cx, double W, int Row)>();
        for (var start = 0; start < group.Count;)
        {
            var type = group[start].Type;
            var custom = Ctx.Project.PortTypeOf(group[start])?.Id;
            var count = 1;
            if (n.HasPatchPairs) count = group.Count;
            else while (start + count < group.Count && group[start + count].Type == type
                   && Ctx.Project.PortTypeOf(group[start + count])?.Id == custom) count++;
            var jw = n.HasPatchPairs ? 48.0 : Ctx.Project.FindPortType(custom)?.JackW
                     ?? type switch { PortType.Sfp => 60.0, PortType.Coax or PortType.Other => 44.0, _ => 48.0 };
            if (start > 0) px += 12;
            var cols = (count + rows - 1) / rows;
            for (var i = 0; i < count; i++)
            {
                // down the columns (1 above 2), or along the rows (the first half on top)
                var (col, row) = rows == 1 ? (i, 0) : n.PortOrder == PortOrder.Rows ? (i % cols, i / cols) : (i / rows, i % rows);
                var port = group[start + i];
                var cx = px + col * (jw + 10) + jw / 2;
                jacks.Add((port, cx, jw, row));
                // two jacks one above the other: their cables reach the card's edge side by side
                var ax = rows == 1 ? cx : cx + (row == 0 ? -JackLane : JackLane);
                ports[port.Id] = new PortAnchor(port.Id, new Pt(ax, Tab), new Pt(ax, 0), true)   // bottom set below
                {
                    Jack = new Rect(cx - jw / 2, jackY + row * JackRowPitch, jw, JackH),
                    Below = below,
                    LeavesUp = rows == 2 && n.PortRowSides ? row == 0 : null,
                };
            }
            px += cols * (jw + 10);
            start += count;
        }
        // links that leave on the side of their row: nothing to keep apart, so each meets the edge in line with its jack. Two
        // jacks whose links can still come from one side keep their lanes: a bond (its cables stay together), a route by hand
        if (rows == 2 && n.PortRowSides)
            foreach (var column in jacks.GroupBy(j => j.Cx))
            {
                var links = column.Select(j => Ctx.Project.LinkAt(n.Id, j.Port.Id)).OfType<Link>().ToList();
                if (links.Any(l => l.Manual) || (links.Count == 2 && links[0].Bond is { } bond && bond == links[1].Bond)) continue;
                foreach (var j in column)
                    ports[j.Port.Id] = ports[j.Port.Id] with { Top = new Pt(j.Cx, Tab), Bottom = new Pt(j.Cx, 0) };
            }
        // Outline only matching ends. A reordered or incomplete panel must not imply false pairs.
        if (n.Template == "patch-panel" && rows == 2)
        {
            foreach (var pair in jacks.GroupBy(j => j.Cx))
            {
                var top = pair.First();
                var bottom = pair.Last();
                if (top.Row != 0 || bottom.Row != 1 || !top.Port.Id.StartsWith('s') ||
                    bottom.Port.Id != "d" + top.Port.Id[1..]) continue;
                body.Add(d.Fill(top.Cx - top.W / 2 - 3, jackY - 20, top.W + 6,
                    JackRowPitch + 98, T.Faint, 6).A("fill-opacity", "0.08")
                    .A("stroke", T.Faint).A("stroke-opacity", "0.4")
                    .A("pointer-events", "none").A("class", "patch-pair"));
            }
        }
        for (var r = 0; r < rows; r++)
        {
            var inRow = jacks.Where(j => j.Row == r).OrderBy(j => j.Cx).Select(j => (j.Port, j.Cx, j.W)).ToList();
            var room = LabelRoom(n, inRow);
            for (var i = 0; i < inRow.Count; i++) body.Add(Jack(n, inRow[i].Port, inRow[i].Cx, jackY + r * JackRowPitch, inRow[i].W, room[i]));
        }
        return px;
    }

    // the name under a jack: its short text, else what the cable leads to, else "free"
    private const double JackLabelSize = 10.5;
    private const int JackLabelWeight = 500;

    private string JackLabel(DeviceNode n, Port port, out bool free)
    {
        var end = Ctx.Project.LinkAt(n.Id, port.Id)?.Other(n.Id, port.Id);
        var peer = end is null ? null : Ctx.Project.Find(end.Node);
        free = peer is null && port.Short is null;
        // a cable to another port of this card: that port, not the card's own name
        var name = peer == n && end?.Port is { } id ? "→ " + (n.Ports.Find(x => x.Id == id)?.Label ?? id) : peer?.DisplayName;
        return port.Short ?? name ?? Ctx.L("free");
    }

    /// <summary>A jack's height; from one row of jacks to the next (a jack, its network ticks, the name under it and the
    /// next row's port labels); and how far left (upper row) or right (lower row) of its jack's middle a cable meets the
    /// card's edge when the port row has two rows.</summary>
    private const double JackH = 36, JackRowPitch = 100, JackLane = 9;

    /// <summary>How many rows a device's port row has (1 or 2).</summary>
    public static int PortRows(DeviceNode n) => Math.Clamp(n.PortRows ?? 1, 1, Commands.Command.MaxPortRows);

    /// <summary>
    /// The width each jack's name may take, so that names never run into each other: the room up to the neighbouring jacks
    /// (less a gap), or, for a name that doesn't fit, the room left by short names on both sides ("free").
    /// </summary>
    private double[] LabelRoom(DeviceNode n, List<(Port Port, double Cx, double W)> jacks)
    {
        const double gap = 6;
        var count = jacks.Count;
        var natural = jacks.Select(j => d.Width(JackLabel(n, j.Port, out _), JackLabelSize, JackLabelWeight)).ToArray();
        var share = new double[count];
        for (var i = 0; i < count; i++)
        {
            var left = i > 0 ? jacks[i].Cx - jacks[i - 1].Cx : jacks[i].W + 10;
            var right = i < count - 1 ? jacks[i + 1].Cx - jacks[i].Cx : jacks[i].W + 10;
            share[i] = Math.Min(left, right) - gap;
        }
        var drawn = natural.Select((w, i) => Math.Min(w, share[i])).ToArray();
        var room = new double[count];
        for (var i = 0; i < count; i++)
        {
            room[i] = share[i];
            if (natural[i] <= share[i]) continue;
            // names are centred: a long one grows only as far as the nearer neighbouring name allows
            var left = i > 0 ? jacks[i].Cx - jacks[i - 1].Cx - drawn[i - 1] / 2 - gap : share[i] / 2;
            var right = i < count - 1 ? jacks[i + 1].Cx - jacks[i].Cx - drawn[i + 1] / 2 - gap : share[i] / 2;
            room[i] = Math.Max(share[i], 2 * Math.Min(left, right));
        }
        return room;
    }

    private SvgEl Jack(DeviceNode n, Port port, double cx, double y, double w, double labelRoom)
    {
        var g = d.Group("jack");
        var cable = Ctx.Project.LinkAt(n.Id, port.Id);
        var x = cx - w / 2;
        const double h = JackH;
        if (Ctx.Project.PortTypeOf(port) is { } custom)
        {
            // the user's picture of the opening, in a frame like the others: a network colour, or the colour of the link type plugged in
            string jf, js;
            if (custom.MakesConsole)
                (jf, js) = cable is null ? (T.JackFree, T.TrunkBorder) : (T.JackFree, Ctx.Project.TypeOf(cable)?.Color ?? T.Muted);
            else
                (jf, js) = PatchFrame(n, port, cable);
            g.Add(d.Rect(x, y, w, h, rx: 5, fill: jf, stroke: js, sw: 1.4));
            g.Add(new SvgEl("image").A("x", x + 5).A("y", y + 5).A("width", w - 10).A("height", h - 10)
                .A("href", IconStore.SvgUri(custom.Picture(T.JackHole))));
            g.Add(d.Ticks(cx, y + 41, port.Untagged, port.Tagged));
        }
        else if (port.Type == PortType.Coax)
        {
            g.Add(d.Rect(x, y, w, h, rx: 5, fill: T.JackTrunk, stroke: T.Trunk, sw: 1.4));
            g.Add(new SvgEl("circle").A("cx", cx).A("cy", y + 18).A("r", 11).A("fill", T.JackHole).A("stroke", "#5a6b82").A("stroke-width", 2));
            g.Add(new SvgEl("circle").A("cx", cx).A("cy", y + 18).A("r", 2.5).A("fill", T.Trunk));
        }
        else
        {
            var (jf, js) = PatchFrame(n, port, cable);
            g.Add(d.Rect(x, y, w, h, rx: 5, fill: jf, stroke: js, sw: 1.4));
            if (port.Type == PortType.Sfp)
                g.Add(d.Fill(x + 8, y + 9, w - 16, h - 18, T.JackHole, 2));
            else if (port.Type == PortType.Other)
                g.Add(d.Fill(x + 10, y + 12, w - 20, h - 24, T.JackHole, 3));
            else
                g.Add(d.Path($"M{Draw.F(x + 10)},{Draw.F(y + h - 8)} v-14 h6 v-5 h{Draw.F(w - 32)} v5 h6 v14 z", T.JackHole));
            g.Add(d.Ticks(cx, y + 41, port.Untagged, port.Tagged));
        }
        var below = JackLabel(n, port, out var free);
        return LabelJack(g, cx, y, port.Label ?? port.Id, below, free, labelRoom);
    }

    private SvgEl Outlet(DeviceNode n, int number, Rect jack)
    {
        var link = Ctx.Project.PowerAt(n.Id, number);
        var peer = link is null ? null : Ctx.Project.Find(link.B.Node)?.DisplayName ?? link.B.Node;
        var g = d.Group("jack");
        var color = link is null ? T.TrunkBorder : T.Power;
        g.Add(d.Rect(jack.X, jack.Y, jack.W, jack.H, rx: 5, fill: T.JackFree, stroke: color, sw: 1.4));
        g.Add(d.Path($"M{Draw.F(jack.Cx - 15)},{Draw.F(jack.Y + 28)} v-14 l6,-6 h18 l6,6 v14 z", T.JackHole));
        foreach (var dx in new[] { -8, 0, 8 })
            g.Add(d.Fill(jack.Cx + dx - 1.5, jack.Y + (dx == 0 ? 11 : 17), 3, 8, color, 1));
        return LabelJack(g, jack.Cx, jack.Y, number.ToString(), peer ?? Ctx.L("free"), link is null, jack.W + 4);
    }

    private SvgEl LabelJack(SvgEl g, double cx, double y, string label, string below, bool free, double labelRoom)
    {
        g.Add(d.Text(cx, y - 7, label, 11, T.Muted, 500, "middle", mono: true));
        g.Add(d.Text(cx, y + 73, below, JackLabelSize, free ? T.Faint : T.Muted, JackLabelWeight, "middle", maxWidth: labelRoom));
        // a name cut short: the whole of it in the jack's tooltip
        if (d.Width(below, JackLabelSize, JackLabelWeight) > labelRoom)
            g.Add(new SvgEl("title") { Text = $"{Ctx.Sub(label)}: {Ctx.Sub(below)}" });
        return g;
    }

    /// <summary>Keep the colour choice on the physical jack, independent of its two cable styles.</summary>
    private (string Fill, string Stroke) PatchFrame(DeviceNode node, Port port, Link? cable)
    {
        if (node.Template != "patch-panel" || port.Id.Length < 2 || port.Id[0] is not ('s' or 'd'))
            return FrameColors(port, cable);
        var isFront = port.Id[0] == 's';
        var other = node.Ports.Find(x => x.Id == (isFront ? "d" : "s") + port.Id[1..]);
        var custom = (isFront ? port : other)?.PatchColor;
        if (custom != null && (node.JackColors == JackColorMode.Custom ||
            node.JackColors == JackColorMode.Split && isFront))
            return (custom + "99", custom);

        // Use a known network on the opposite end when this side is unassigned.
        // Conflicting assignments remain visible on their own halves.
        Port? Network(Port end, Link? link)
        {
            if (end.IsTrunk || end.Untagged != null) return end;
            if (link?.Other(node.Id, end.Id) is not { } peer || Ctx.Project.Find(peer.Node) is not DeviceNode device)
                return null;
            return device.Ports.Find(x => x.Id == peer.Port && (x.IsTrunk || x.Untagged != null));
        }
        var network = Network(port, cable) ??
            (other == null ? null : Network(other, Ctx.Project.LinkAt(node.Id, other.Id)));
        if (network is null) return FrameColors(port, cable);
        if (network.IsTrunk) return (T.JackTrunk, T.Trunk);
        var vlan = Ctx.VlanColor(network.Untagged);
        return (vlan + "55", vlan);
    }

    private (string Fill, string Stroke) FrameColors(Port port, Link? cable)
    {
        var unt = port.Untagged;
        var tagged = port.Tagged.Count > 0;
        if (cable is null) return (T.JackFree, unt is not null && !tagged ? Ctx.VlanColor(unt) : tagged ? T.Trunk : T.TrunkBorder);
        if (unt is null && !tagged) return (T.Unknown + "44", T.Unknown);
        if (!tagged) return (Ctx.VlanColor(unt) + "55", Ctx.VlanColor(unt));
        return (T.JackTrunk, T.Trunk);
    }

    private SvgEl HardwareTile(HardwareItem hw, double x, double y, double w)
    {
        var g = d.Group();
        g.Add(d.Rect(x, y, w, HwH, rx: 11, fill: T.HardwareTile, stroke: T.HardwareTileBorder, sw: 1.2));
        g.Add(d.Fill(x + 1, y + 12, 4, HwH - 24, T.Hardware, 2));
        if (hw.Icon is not null) g.Add(d.Icon(hw.Icon, x + 12, y + 15, 28));
        g.Add(d.Text(x + 50, y + 17, hw.Label, 10, T.Hardware, 700, ls: 1.3));
        var vw = d.Width(hw.Value, 15.5, 700);
        var vs = vw > 0 ? Math.Min(15.5, 15.5 * (w - 62) / vw) : 15.5;   // shrink long part names to fit
        g.Add(d.Text(x + 50, y + 35, hw.Value, Math.Round(vs, 2), T.Text, 700));
        var sw_ = d.Width(hw.Sub, 10.5);
        var ss = sw_ > 0 ? Math.Min(10.5, 10.5 * (w - 60) / sw_) : 10.5;
        g.Add(d.Text(x + 50, y + 50, hw.Sub, Math.Round(ss, 2), T.Muted));
        return g;
    }

    /// <summary>How many columns the services are drawn in: the device's own number (1–4), else up to 3; never more than
    /// there are services.</summary>
    public static int ServiceColumns(DeviceNode n) =>
        Math.Max(1, Math.Min(n.ServiceColumns is { } c ? Math.Clamp(c, 1, Commands.Command.MaxServiceColumns) : 3, n.Services.Count));

    /// <summary>A service or hardware tile: dragged to another place in its list on the canvas (not a link obstacle of its
    /// own: the block around the tiles is).</summary>
    private static HitRegion Tile(DeviceNode n, string kind, int index, Rect r) =>
        new($"{n.Id}:{kind}:{index}", kind, r) { Container = n.Id, Index = index };

    private SvgEl ServiceTile(Service s, double x, double y)
    {
        var g = d.Group();
        g.Add(d.Rect(x, y, SvcW, SvcH, rx: 9, fill: T.Chip, stroke: T.Border, sw: 1));
        if (s.Icon is not null) g.Add(d.Icon(s.Icon, x + 9, y + 12, 26));
        g.Add(d.Text(x + 44, y + 22, s.Name, 14, T.Text, 600, maxWidth: SvcW - 50));
        g.Add(d.Text(x + 44, y + 39, s.Note, 11.5, T.Muted, maxWidth: SvcW - 50));
        return g;
    }

    /// <summary>Id of the regions that mark text, tiles and jacks on a card (kind "block"): links keep off them.</summary>
    public const string BlockId = "\u0001block";

    /// <summary>A part of a card that links into it must not cross: its header lines, the port row, tiles, a zone's heading.</summary>
    public static HitRegion Block(double x, double y, double w, double h) => new(BlockId, "block", new Rect(x, y, Math.Max(0, w), Math.Max(0, h)));

    public SvgEl EmptyHint(double x, double y, double w, double h, string text) =>
        d.Group("hint")
            .Add(d.Rect(x, y, w, h, rx: 9, fill: "none", stroke: T.Faint, sw: 1, dash: "4 4"))
            .Add(d.Text(x + w / 2, y + h / 2 + 4, text, 11.5, T.Faint, 400, "middle"));

    /// <summary>Draws the items inside an item (a VM's pools, a Docker VM's containers).</summary>
    internal GuestRenderer Guests => _guests ??= new GuestRenderer(d, this, new ZoneRenderer(d, this));
    private GuestRenderer? _guests;

    /// <summary>
    /// Item card directly inside a device (an item outside any zone): a VM, a container, an app, a pool… An item that holds
    /// items is a guest card with them inside; <paramref name="regions"/> then takes theirs (and where more can be dropped).
    /// </summary>
    public (SvgEl El, double H) ItemCard(ItemNode gst, double x, double y, double w, List<HitRegion>? regions = null)
    {
        if (Guests.Holds(gst)) return Guests.Card(gst, x, y, w, regions);
        return ItemFace(gst, x, y, w);
    }

    /// <summary>
    /// The item card's frame and header: icon, name, network pill, address, the note (or the type), the rows. The frame is
    /// <paramref name="extra"/> taller than the header (a guest card's items go there); <paramref name="noteBelow"/>: the note
    /// is drawn under them instead, and the type takes its line. Returns the element and the header's height.
    /// </summary>
    internal (SvgEl El, double H) ItemFace(ItemNode gst, double x, double y, double w, double extra = 0, bool noteBelow = false)
    {
        if (gst.HasPool) return (_pool ??= new PoolRenderer(d, this)).Box(gst, x, y, w, card: true, null, extra);
        var g = d.Group("item-card");
        var col = Ctx.VlanColor(gst.Vlan, T.TrunkBorder);
        var nicsH = gst.Interfaces is { Count: > 0 } nics ? nics.Count * NicH + 6 : 0;
        var h = 84 + nicsH + (gst.Rows.Count > 0 ? 8 + gst.Rows.Count * 21 : 0);
        g.Add(d.Rect(x, y, w, h + extra, rx: 12, fill: T.Panel, stroke: col + "99", sw: 1.5));
        g.Add(d.Icon(ZoneRenderer.IconOf(gst), x + 16, y + 14, 34));
        if (gst.Docker) g.Add(DockerBadge(x + 2, y + 2));
        var pillW = 0.0;
        if (gst.Vlan is not null)
        {
            var (pill, pw) = d.Pill(x + w - 14, y + 16, Ctx.VlanTag(gst.Vlan), col, 10.5, mono: true, h: 19, pad: 6, anchor: "end");
            g.Add(pill);
            pillW = pw + 10;
        }
        g.Add(d.Text(x + 60, y + 32, gst.Name, 17, T.Text, 600, maxWidth: w - 74 - pillW - Draw.DotsWidth(Ctx.OverlaysOf(gst).Count)));
        if (Ctx.OverlaysOf(gst) is { Count: > 0 } ov)
            g.Add(d.OverlayDots(x + 60 + Math.Min(d.Width(gst.Name, 17, 600), w - 74 - pillW - Draw.DotsWidth(ov.Count)) + 8, y + 26, ov));
        g.Add(d.Addr(x + 60, y + 51, Dhcp.Shown(gst.Ip, gst.Dhcp), gst.Host, gst.Internal, col, maxWidth: w - 74));
        // the note, else the type ("CT 101", "DOCKER"); with a note, the type goes to the right unless the note starts with it
        var note = noteBelow ? gst.TypeLabel : gst.Note ?? gst.TypeLabel;
        var typeW = 0.0;
        if (!noteBelow && gst.Note is not null && gst.TypeLabel is { } type && !gst.Note.StartsWith(type, StringComparison.OrdinalIgnoreCase))
        {
            g.Add(d.Text(x + w - 14, y + 69, type, 12, T.Faint, 500, "end", mono: true));
            typeW = d.Width(type, 12, 500, true) + 12;
        }
        g.Add(d.Text(x + 60, y + 69, note, 12.5, T.Muted, maxWidth: w - 74 - typeW));
        if (nicsH > 0) g.Add(InterfaceRows(gst.Interfaces!, x + 60, y + 81, w - 74));
        for (var k = 0; k < gst.Rows.Count; k++)
            g.Add(Row(gst.Rows[k], x + 18, y + 84 + nicsH + k * 21, 160, w - 36));
        return (g, h);
    }

    /// <summary>Room for the note on an item card <paramref name="w"/> wide (the type at the right takes some, unless the note
    /// starts with it).</summary>
    internal double NoteRoom(ItemNode gst, double w)
    {
        var typeW = gst.Note is not null && gst.TypeLabel is { } type && !gst.Note.StartsWith(type, StringComparison.OrdinalIgnoreCase)
            ? d.Width(type, 12, 500, true) + 12 : 0;
        return w - 74 - typeW;
    }

    /// <summary>Height of an interface's line.</summary>
    public const double NicH = 18;
    private const double NicGap = 16;

    private double NicNameW(IReadOnlyList<NetInterface> nics) => nics.Max(i => d.Width(i.Name, 12.5, 500));
    private double NicIpW(IReadOnlyList<NetInterface> nics) => nics.Max(i => Draw.AddrWidth(Ctx, Dhcp.Shown(i.Ip, i.Dhcp), null, null));
    private double NicTagW(IReadOnlyList<NetInterface> nics) => nics.Max(i => i.Vlan is null ? 0 : d.Width(Ctx.VlanTag(i.Vlan), 11.5, 500, true));

    /// <summary>How wide the interfaces' lines are with every column in full.</summary>
    public double InterfacesWidth(IReadOnlyList<NetInterface> nics)
    {
        var host = nics.Max(i => Draw.AddrWidth(Ctx, null, null, i.Internal));
        var tag = NicTagW(nics);
        return 14 + NicNameW(nics) + NicGap + NicIpW(nics) + (host > 0 ? NicGap + host : 0) + (tag > 0 ? NicGap + tag : 0);
    }

    /// <summary>
    /// A line per interface in columns: a dot in its network's colour, name, address, local name, network. Where
    /// <paramref name="w"/> is too narrow (a chip) the local names are left out, and long names end in "…".
    /// </summary>
    public SvgEl InterfaceRows(IReadOnlyList<NetInterface> nics, double x, double y, double w)
    {
        var g = d.Group("interfaces");
        var (ipW, tagW) = (NicIpW(nics), NicTagW(nics));
        var nameMax = Math.Max(30, w - 14 - NicGap - ipW - (tagW > 0 ? NicGap + tagW : 0));
        var ipX = x + 14 + Math.Min(NicNameW(nics), nameMax) + NicGap;
        var hosts = InterfacesWidth(nics) <= w + 0.5;
        for (var k = 0; k < nics.Count; k++)
        {
            var i = nics[k];
            var by = y + k * NicH + 11;
            var col = Ctx.VlanColor(i.Vlan, T.Trunk);
            g.Add(new SvgEl("circle").A("cx", x + 4).A("cy", by - 4).A("r", 3.5).A("fill", col));
            g.Add(d.Text(x + 14, by, i.Name, 12.5, T.Text, 500, maxWidth: nameMax));
            g.Add(d.Addr(ipX, by, Dhcp.Shown(i.Ip, i.Dhcp), null, null, col));
            if (hosts && i.Internal is not null) g.Add(d.Addr(ipX + ipW + NicGap, by, null, null, i.Internal, col));
            if (i.Vlan is not null) g.Add(d.Text(x + w, by, Ctx.VlanTag(i.Vlan), 11.5, col, 500, "end", mono: true));
        }
        return g;
    }

    /// <summary>One row of an item: an app, a dataset or a share (icon, name, then its public host or a note).</summary>
    public SvgEl Row(ItemRow a, double x, double y, double hostDx, double w)
    {
        var g = d.Group();
        if (a.Icon is not null) g.Add(d.Icon(a.Icon, x, y, 17));
        g.Add(d.Text(x + 24, y + 13, a.Name, 12.5, T.Text, 600, maxWidth: hostDx - 30));
        if (!string.IsNullOrWhiteSpace(a.Host))
            g.Add(d.Text(x + hostDx, y + 13, Ctx.Fqdn(a.Host!), 11, T.Link, 500, mono: true, maxWidth: w - hostDx));
        else
            g.Add(d.Text(x + hostDx, y + 13, a.Note, 11.5, T.Muted, maxWidth: w - hostDx));
        return g;
    }

    /// <summary>Small Docker whale on a corner = this item runs its apps as Docker containers.</summary>
    public SvgEl DockerBadge(double x, double y)
    {
        var g = d.Group();
        g.Add(new SvgEl("circle").A("cx", x).A("cy", y).A("r", 12).A("fill", T.Panel).A("stroke", "#2f6fb0").A("stroke-width", 1.2));
        g.Add(d.Icon("glyph-docker", x - 8.5, y - 8.5, 17));
        return g;
    }
}
