using System.Text;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Components;

/// <summary>
/// Selected ports. A click on a port selects it (with its card; the port's row opens in the panel); Shift or Ctrl adds ports of
/// the same card or takes one out. Delete then deletes the ports and their cables instead of the card, Esc lets go of them,
/// and a right-click on a port offers to delete it. A locked card's ports are selected and deleted like any others.
/// </summary>
public partial class Canvas
{
    /// <summary>Shift or Ctrl was held when the port was pressed.</summary>
    private bool _portAdd;

    /// <summary>A click (no drag) on a port. Its row opens in the panel, unless it is added to ports already selected there (rows
    /// only light up then, so the panel doesn't fill with open details).</summary>
    private void ClickPort(PortRef port)
    {
        if (port.Port is { } id) State.SelectPort(port.Node, id, add: _portAdd, reveal: !_portAdd || State.Selection.Single != port.Node);
    }

    /// <summary>The selected ports, outlined in the selection colour (a jack on the port row, or the dots of a port on the edge).</summary>
    private void AppendSelectedPorts(StringBuilder sb, string color)
    {
        if (State.Selection.Single is not { } id || !State.Layout.Nodes.TryGetValue(id, out var n)) return;
        var shift = OffsetOf(id);
        string F(double v) => SvgEl.F(v);
        foreach (var portId in State.SelectedPorts)
        {
            if (!n.Ports.TryGetValue(portId, out var a)) continue;
            if (a.JackFrame is { } frame)
            {
                var r = n.Abs(frame).Offset(shift.X, shift.Y);
                sb.Append($"<rect class=\"port-sel\" x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" rx=\"8\" fill=\"{color}\" fill-opacity=\"0.16\" stroke=\"{color}\" stroke-width=\"2.5\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
            }
            else
                foreach (var pt in new[] { n.Abs(a.Top), n.Abs(a.Bottom) })
                    sb.Append($"<circle class=\"port-sel\" cx=\"{F(pt.X + shift.X)}\" cy=\"{F(pt.Y + shift.Y)}\" r=\"8\" fill=\"{color}\" fill-opacity=\"0.35\" stroke=\"{color}\" stroke-width=\"2.5\" vector-effect=\"non-scaling-stroke\" pointer-events=\"none\"/>");
        }
    }

    /// <summary>The menu of a right-clicked port: delete it, or all the selected ports when it is one of them.</summary>
    private string PortMenu((NodeLayout Node, PortAnchor Anchor) hit, List<MenuItem?> items)
    {
        var node = hit.Node.Node.Id;
        if (State.Selection.Single != node || !State.SelectedPorts.Contains(hit.Anchor.PortId)) State.SelectPort(node, hit.Anchor.PortId);
        var picked = State.SelectedPorts.Count;
        items.Add(new(picked > 1 ? L["Delete {0} ports", picked] : L["Delete port"], "Del", () => { State.DeleteSelection(); return Task.CompletedTask; }, Danger: true));
        var ports = hit.Node.Node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };
        var label = ports.FirstOrDefault(x => x.Id == hit.Anchor.PortId) is { } port ? port.Label ?? port.Id : hit.Anchor.PortId;
        return picked > 1 ? L["{0} ports of {1}", picked, hit.Node.Node.DisplayName] : L["Port {0} of {1}", label, hit.Node.Node.DisplayName];
    }
}
