using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Routing;

namespace HomelabDiagram.App.Components;

/// <summary>
/// A link's label dragged along its line (a bond's ring with its label along the bundle): the label follows the pointer's
/// nearest point on the line and is stored as a share of the route (<see cref="Link.LabelAt"/>), one undo step per drag.
/// </summary>
public partial class Canvas
{
    /// <summary>The link whose label is dragged (the one that carries it), where on its line it is now (null until it moved),
    /// and how far the pointer was from the line when it was grabbed.</summary>
    private string? _labelLink;
    private double? _labelAt;
    private Pt _labelGrab;

    private void StartLabel(string id, Pt p)
    {
        State.SelectCable(id);
        if (Routed(id) is not { Points.Count: >= 2 } rc) return;
        _gesture = Gesture.Label;
        _labelLink = id;
        _labelAt = null;
        var (onLine, _) = RouteLabel.At(rc.Points, RouteLabel.Fraction(rc.Points, p) * RouteLabel.Length(rc.Points));
        _labelGrab = new Pt(p.X - onLine.X, p.Y - onLine.Y);
    }

    private void MoveLabel(Pt p)
    {
        if (_labelLink is null || Routed(_labelLink) is not { } rc) return;
        _labelAt = RouteLabel.Fraction(rc.Points, new Pt(p.X - _labelGrab.X, p.Y - _labelGrab.Y));
        Rerender();
    }

    private void CommitLabel()
    {
        if (_labelLink is not null && _labelAt is { } at) State.Dispatch(new MoveLinkLabel { Id = _labelLink, At = at });
    }

    /// <summary>The label being dragged, drawn where it is now (with the link's line, which is left out of the cache meanwhile).</summary>
    private RoutedLink? LiveLabel()
    {
        if (_gesture != Gesture.Label || _labelAt is not { } at || _labelLink is null || Routed(_labelLink) is not { } rc) return null;
        rc = rc with { Link = rc.Link with { LabelAt = at } };
        return rc.Bond is { } ring
            ? rc with { Bond = ring.Slide(at * RouteLabel.Length(rc.Points), [.. State.Layout.Cards.Select(n => n.Bounds.Inflate(6))]) }
            : RouteLabel.Place(State.Layout.Ctx, rc, LabelCards());
    }

    /// <summary>The cards a label moved by hand keeps clear of (as in the layout).</summary>
    private List<(string Id, Rect Rect)> LabelCards() => [.. State.Layout.Cards.Select(n => (n.Node.Id, n.Bounds.Inflate(2)))];

    /// <summary>The link that carries the label of this one: a bond's first cable, else the link itself.</summary>
    private string LabelOwner(string id) => BondOf(id)?.Members[0].Id ?? id;

    private bool LabelMoved(string id) => State.Project.FindLink(LabelOwner(id))?.LabelAt is not null;

    private Task ResetLabel(string id) => Run(new MoveLinkLabel { Id = LabelOwner(id), At = null });
}
