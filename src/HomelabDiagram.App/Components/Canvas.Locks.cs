using System.Runtime.CompilerServices;
using System.Text;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Components;

/// <summary>
/// Locked objects on the canvas. A locked card, area, note or panel takes the pointer only on its name (or the lock badge of a
/// panel without one), on what is inside it (zones, groups, items) and on its ports; everywhere else a press passes through to
/// what lies behind or on it (a cable, a card in a locked area, the empty canvas, where a box selection starts). The browser
/// does the same: the canvas draws the body without pointer events and transparent shapes over the parts that stay live
/// (<see cref="LockMarkup"/>), so both agree. Its name selects it, but dragging from there doesn't move it.
/// </summary>
public partial class Canvas
{
    /// <summary>The locked node whose name was pressed (it is selected; a drag from there does nothing).</summary>
    private string? _lockedPress;

    private static bool IsLocked(NodeLayout n) => Locks.IsLocked(n.Node);

    /// <summary>Does the node take a press at <paramref name="p"/>? Anywhere on it, or on a locked one only its live parts.</summary>
    private static bool Hits(NodeLayout n, Pt p) =>
        IsLocked(n) ? LiveRects(n).Any(r => r.Contains(new Pt(p.X - n.X, p.Y - n.Y))) : n.Bounds.Contains(p);

    /// <summary>The topmost node under the point, locked or not (a cable dropped on a card goes into it either way).</summary>
    private NodeLayout? AnyNodeAt(Pt p) => TopDown.FirstOrDefault(n => n.Bounds.Contains(p));

    /// <summary>The lock mark (local): right of the name, or in the top-right corner of a panel without one (right of the title).</summary>
    private static Rect LockMark(NodeLayout n) => n.Name is { } name
        ? new Rect(name.Right + (n.Node is DeviceNode ? 6 : 2), name.Cy - 10, 20, 20)
        : n.Node is TitleNode ? new Rect(n.Width + 8, 8, 20, 20)
        : new Rect(n.Width - 34, 14, 20, 20);

    /// <summary>Its name with the lock mark: a press there selects a locked node.</summary>
    private static Rect NameHit(NodeLayout n)
    {
        var mark = LockMark(n).Inflate(4);
        return n.Name is { } name ? Rect.Union(name, mark) : mark;
    }

    /// <summary>The parts of a locked node that still take the pointer, in its own coordinates: name and lock, zones, groups and
    /// items, ports (the same spots <see cref="PortAt"/> takes).</summary>
    private static IEnumerable<Rect> LiveRects(NodeLayout n)
    {
        yield return NameHit(n);
        foreach (var r in n.Regions)
            if (r.Kind is "zone" or "group" or "item") yield return r.Rect;
        foreach (var a in n.Ports.Values)
        {
            if (a.OnRow) yield return new Rect(a.Top.X - 26, n.BodyTop + 22, 52, 52);
            else
            {
                yield return new Rect(a.Top.X - 14, a.Top.Y - 14, 28, 28);
                yield return new Rect(a.Bottom.X - 14, a.Bottom.Y - 14, 28, 28);
            }
        }
    }

    private static readonly ConditionalWeakTable<SvgEl, string> LockMarkups = new();

    /// <summary>
    /// What the canvas draws over a locked node (editor only, never exported): transparent shapes on the parts that still take
    /// the pointer, and a small lock next to its name. Null for a node that isn't locked. Cached per drawing.
    /// </summary>
    private string? LockMarkup(NodeLayout n)
    {
        if (!IsLocked(n)) return null;
        var t = State.Layout.Ctx.Theme;
        return LockMarkups.GetValue(n.Element, _ =>
        {
            string F(double v) => SvgEl.F(v);
            var sb = new StringBuilder();
            foreach (var r in LiveRects(n).Skip(1))
                sb.Append($"<rect class=\"lock-live\" x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" fill=\"transparent\"/>");
            var hit = NameHit(n);
            var m = LockMark(n);
            sb.Append("<g class=\"lock-name\">")
              .Append($"<rect x=\"{F(hit.X)}\" y=\"{F(hit.Y)}\" width=\"{F(hit.W)}\" height=\"{F(hit.H)}\" fill=\"transparent\"/>")
              .Append($"<rect x=\"{F(m.X)}\" y=\"{F(m.Y)}\" width=\"20\" height=\"20\" rx=\"5\" fill=\"{t.Chip}\" stroke=\"{t.Border}\" stroke-width=\"1\"/>")
              .Append($"<rect x=\"{F(m.X + 5.5)}\" y=\"{F(m.Y + 9)}\" width=\"9\" height=\"7\" rx=\"1.5\" fill=\"{t.Muted}\"/>")
              .Append($"<path d=\"M{F(m.X + 7.5)},{F(m.Y + 9)} V{F(m.Y + 7)} a2.5,2.5 0 0 1 5,0 V{F(m.Y + 9)}\" fill=\"none\" stroke=\"{t.Muted}\" stroke-width=\"1.6\"/>")
              .Append("</g>");
            return sb.ToString();
        });
    }

    /// <summary>A press on a locked node's name or one of its ports: it is selected (done already), nothing moves.</summary>
    private void PressLocked(NodeLayout n)
    {
        _lockedPress = n.Node.Id;
        _gesture = Gesture.None;
    }

    /// <summary>Released after a press on a locked node: a click on one of its ports opens the port; a drag says why nothing moved.</summary>
    private void ReleaseLocked(bool moved)
    {
        var id = _lockedPress;
        _lockedPress = null;
        if (id is null) return;
        if (moved) SayLocked([id]);
        else if (_pressedPort is { } port && !_toggleOnClick) State.FocusPort(port.Node, port.Port);
    }

    /// <summary>Something locked didn't move (a drag from its name, the arrow keys): say why, in the status bar.</summary>
    private void SayLocked(IEnumerable<string> ids)
    {
        var locked = ids.Select(State.Project.Find).FirstOrDefault(Locks.IsLocked);
        if (locked is not null)
            State.Notify(L["“{0}” is locked. Unlock it to move it (Ctrl+Shift+L).", Locks.NameOf(State.Project, locked)]);
    }

    /// <summary>Ctrl+Shift+L and the context menu: lock the selected cards, areas, notes and panels, or unlock them when all are locked.</summary>
    private void ToggleLock()
    {
        var ids = State.Selection.Nodes.Where(id => State.Project.Find(id) is { Parent: null }).ToList();
        if (ids.Count == 0) return;
        State.SetLocked(ids, ids.Any(id => !Locks.IsLocked(State.Project, id)));
    }

    /// <summary>A locked node whose body a press at <paramref name="p"/> passed through (the topmost one under it), or null.</summary>
    private NodeLayout? LockedUnder(Pt p) => AnyNodeAt(p) is { } n && IsLocked(n) && !Hits(n, p) ? n : null;
}
