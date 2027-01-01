using System.Text;
using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.App.Components;

/// <summary>
/// Links that aren't cables: the link handle on a selected card or chip (drag it to another one, then pick the kind), and
/// re-plugging a selected link by dragging one of its ends onto another port, card or chip.
/// </summary>
public partial class Canvas
{
    // ---- the link handle: from a card or chip to another one
    private string? _linkFrom;
    private int? _fromOutlet;
    private Pt _linkFromPt;
    /// <summary>The card, zone or chip under the pointer while the link handle is dragged.</summary>
    private string? _linkTarget;

    // ---- re-plugging an end of the selected link: where it would go
    private sealed record Replug(string Node, string? Port, Rect Highlight, int? Outlet = null);
    private Replug? _replug;

    /// <summary>Where the link handle of a selected card or chip sits: on its right edge, near the top (clear of the resize handle).</summary>
    private Pt? LinkHandleAt(string id)
    {
        if (State.Project.Find(id) is not { } n || !Command.IsLinkEnd(n) || State.RectOf(id) is not { } r) return null;
        var shift = OffsetOf(TopOf(id));
        var rr = r.Offset(shift.X, shift.Y).Inflate(n.Parent is null ? 6 : 3);
        return new Pt(rr.Right, rr.Y + Math.Min(22, rr.H / 2));
    }

    /// <summary>The deepest card, zone or chip under a point that a link can end on (a group counts as its zone).</summary>
    private string? BoxAt(Pt p)
    {
        foreach (var n in TopDown)
        {
            if (n.Node is AreaNode || !n.Bounds.Contains(p)) continue;
            if (RegionAt(n, p) is { } region)
            {
                var id = region.Id;
                while (State.Project.Find(id) is GroupNode g && g.Parent is { } up) id = up;
                if (State.Project.Find(id) is { } inner && Command.IsLinkEnd(inner)) return id;
            }
            return Command.IsLinkEnd(n.Node) ? n.Node.Id : null;
        }
        return null;
    }

    private PortRef? OutletAt(Pt p)
    {
        if (AnyNodeAt(p) is not { } card) return null;
        foreach (var (number, anchor) in card.Outlets)
            if (anchor.JackHit is { } jack && card.Abs(jack).Contains(p))
                return new PortRef(card.Node.Id) { Outlet = number };
        return null;
    }

    private void StartLinkGesture()
    {
        if (State.Selection.Single is not { } id || LinkHandleAt(id) is not { } at) return;
        _gesture = Gesture.Link;
        _linkFrom = id;
        _linkFromPt = at;
        _linkTarget = null;
        Rerender();
    }

    private void UpdateLinkTarget(Pt p)
    {
        var t = _fromOutlet is null ? BoxAt(p) : AnyNodeAt(p)?.Node is DeviceNode d ? d.Id : null;
        _linkTarget = t == _linkFrom ? null : t;
        Rerender();
    }

    /// <summary>Dropped on another card or chip: a short menu of kinds at the drop point, the template's default first in focus.</summary>
    private void FinishLinkGesture(Pt p)
    {
        if (_fromOutlet is { } outlet && _linkFrom is { } source)
        {
            if (AnyNodeAt(p)?.Node is DeviceNode target && target.Id != source)
            {
                var result = State.Dispatch(new Connect
                {
                    Link = new Link { Id = "", Kind = LinkKind.Power, A = new(source) { Outlet = outlet }, B = new(target.Id) },
                });
                if (result.Ok && result.Created.LastOrDefault() is { } id) State.SelectCable(id);
            }
            else State.SelectNode(source);
            return;
        }
        if (_linkFrom is not { } from || _linkTarget is not { } to) return;
        if (State.Project.Find(from) is not { } a || State.Project.Find(to) is not { } b) return;
        var preferred = Template.DefaultLink(State.Project, a, b);
        _ = InvokeAsync(async () =>
        {
            var pos = await Js.Invoke<LocalPoint>("toLocal", p.X, p.Y);
            var items = LinkKinds.ForHandle.Where(k => Command.CanEnd(k.Kind, a) && Command.CanEnd(k.Kind, b)).Select(k => (MenuItem?)new MenuItem(L[k.Name], null,
                () => AddLink(k.Kind, from, to), Default: k.Kind == preferred)).ToList();
            // the project's own link types (console links in their look), where a console link can go
            if (Command.CanEnd(LinkKind.Console, a) && Command.CanEnd(LinkKind.Console, b))
                items.AddRange(State.Project.LinkTypes.Select(t => (MenuItem?)new MenuItem(t.Name, null, () => AddLink(LinkKind.Console, from, to, t.Id))));
            // at the drop point, kept inside the visible canvas (the menu is about 240 × 200 px)
            var x = Math.Max(8, Math.Min(pos.X, pos.W - 248));
            var y = Math.Max(8, Math.Min(pos.Y, pos.H - 208));
            _menu = new MenuState(x, y, items, L["Link {0} to {1} as…", a.DisplayName, b.DisplayName]);
            _focusMenu = true;
            Rerender();
        });
    }

    private Task AddLink(LinkKind kind, string from, string to, string? type = null)
    {
        // a cable takes a free port at each end, or a new one, in the same undo step
        Command c;
        if (kind == LinkKind.Cable) c = Connections.NewCable(State.Project, from, to);
        else
        {
            var made = Connections.NewLink(State.Project, kind, from, to);
            c = type is null ? made : made with { Link = made.Link with { Type = type } };
        }
        var r = State.Dispatch(c);
        if (r.Ok && r.Created.LastOrDefault() is { } id) State.SelectCable(id);
        return Task.CompletedTask;
    }

    // ---- re-plug

    /// <summary>
    /// Where the dragged end of a link would go at <paramref name="p"/>: a free port (a cable keeps to ports), another card (a cable
    /// takes its first free port), or for the other kinds another card, zone or chip. Null over the end's own card (a cable's end
    /// then slides along it) or over nothing.
    /// </summary>
    private Replug? ReplugAt(Pt p, Link link, string end)
    {
        var mine = end == "a" ? link.A : link.B;
        if (link.Kind == LinkKind.Power && end == "a" && OutletAt(p) is { Outlet: { } number } output)
        {
            var card = State.Layout.Nodes[output.Node];
            return State.Project.PowerAt(output.Node, number) is null && card.Outlets[number].JackFrame is { } frame
                ? new Replug(output.Node, null, card.Abs(frame), number) : null;
        }
        if (link.A.Outlet is null && PortAt(p, onlyFree: true) is { } hit && !(hit.Node.Node.Id == mine.Node && hit.Anchor.PortId == mine.Port)
            && !(link.Kind == LinkKind.Power && end == "a" && hit.Node.Node is DeviceNode { HasPowerRow: true }))
        {
            var r = hit.Anchor.JackFrame is { } frame
                ? hit.Node.Abs(frame)
                : new Rect(hit.Node.Abs(hit.Anchor.Top).X - 10, hit.Node.Abs(hit.Anchor.Top).Y - 10, 20, 20);
            return new Replug(hit.Node.Node.Id, hit.Anchor.PortId, r);
        }
        if (link.Kind == LinkKind.Cable)
            return NodeAt(p) is { Node: DeviceNode or InternetNode } card && card.Node.Id != mine.Node
                ? new Replug(card.Node.Id, null, card.Bounds.Inflate(6)) : null;
        var box = BoxAt(p);
        // power only plugs into a device: over a chip, the card it is on
        if (box is not null && State.Project.Find(box) is { } bn && !Command.CanEnd(link.Kind, bn)) box = NodeAt(p) is { Node: { } top } && Command.CanEnd(link.Kind, top) ? top.Id : null;
        if (box is null || box == mine.Node || State.RectOf(box) is not { } rect) return null;
        return new Replug(box, null, rect.Inflate(State.Project.Find(box)?.Parent is null ? 6 : 3));
    }

    private void CommitReplug(string linkId, string end)
    {
        if (_replug is not { } t || State.Project.FindLink(linkId) is not { } link) return;
        var bonded = BondOf(linkId) is not null;
        var r = State.Dispatch(Connections.Replug(State.Project, link, end, t.Node, t.Port, t.Outlet));
        if (!r.Ok) return;
        State.SelectCable(linkId);
        // a cable of a bond plugged into another card left the bond (undo puts it back)
        if (bonded && BondOf(linkId) is null) State.Notify(L["Plugged into another card: the cable left the bond."], undoable: true);
        else State.NotifyPlugged(linkId, end);
    }

    // ---- overlay

    /// <summary>The link handle, the line drawn from it, and the drop target.</summary>
    private void AppendLinkGesture(StringBuilder sb, string sel)
    {
        string F(double v) => SvgEl.F(v);
        const string target = "#3fb950";
        if (_gesture == Gesture.None && State.Selection.Single is { } id && LinkHandleAt(id) is { } h)
        {
            sb.Append($"<g class=\"handle link-handle\" data-handle=\"link\" style=\"cursor:crosshair\"><title>{System.Security.SecurityElement.Escape(L["Drag to another card or chip to link them (power, Wi-Fi, tunnel, flow)"])}</title>")
              .Append($"<circle cx=\"{F(h.X)}\" cy=\"{F(h.Y)}\" r=\"14\" fill=\"transparent\"/>")
              .Append($"<circle cx=\"{F(h.X)}\" cy=\"{F(h.Y)}\" r=\"8\" fill=\"{sel}\" stroke=\"#0b0f15\" stroke-width=\"2\" vector-effect=\"non-scaling-stroke\"/>")
              .Append($"<path d=\"M{F(h.X - 3)},{F(h.Y)} H{F(h.X + 3)} M{F(h.X)},{F(h.Y - 3)} V{F(h.Y + 3)}\" stroke=\"#0b0f15\" stroke-width=\"1.6\" stroke-linecap=\"round\" vector-effect=\"non-scaling-stroke\"/>")
              .Append("</g>");
        }
        if (_gesture == Gesture.Link && _linkFrom is not null)
        {
            var end = _cursor;
            if (_linkTarget is { } t && State.RectOf(t) is { } tr)
            {
                var r = tr.Inflate(State.Project.Find(t)?.Parent is null ? 6 : 3);
                sb.Append($"<rect x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" rx=\"12\" fill=\"{target}\" fill-opacity=\"0.08\" stroke=\"{target}\" stroke-width=\"2\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
            }
            sb.Append($"<path d=\"M{F(_linkFromPt.X)},{F(_linkFromPt.Y)} L{F(end.X)},{F(end.Y)}\" fill=\"none\" stroke=\"{sel}\" stroke-width=\"2.5\" stroke-dasharray=\"6 4\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
        }
        if (_gesture == Gesture.Segment && _replug is { } rp)
        {
            var r = rp.Highlight;
            sb.Append($"<rect x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" rx=\"10\" fill=\"{target}\" fill-opacity=\"0.08\" stroke=\"{target}\" stroke-width=\"2\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
            // from the dragged cable's other end (a bond's: the grabbed cable's, not its first one's)
            if ((_endOf?.Cable ?? _segmentCable) is { } replugged && State.Layout.Links.FirstOrDefault(l => l.Link.Id == replugged) is { } rl
                && (_endOf is { } grabbed ? $"end:{grabbed.End}" : _routePart) is { } part)
            {
                var fixedEnd = part == "end:a" ? rl.B.Point : rl.A.Point;
                sb.Append($"<path d=\"M{F(fixedEnd.X)},{F(fixedEnd.Y)} L{F(_cursor.X)},{F(_cursor.Y)}\" fill=\"none\" stroke=\"{target}\" stroke-width=\"2.5\" stroke-dasharray=\"6 4\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
            }
        }
    }
}
