using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// Places top-level nodes that have no position yet (e.g. in a file an AI wrote): panels in a left column,
/// the network in tiers (internet → ISP box → firewall → switch → devices → servers), each tier centred.
/// Nodes that already have a position are left alone; new ones go below them.
/// </summary>
public static class AutoPlace
{
    private const double Margin = 40, RowGap = 90, NodeGap = 48, PanelGap = 32;

    public static int Tier(Node n) => n switch
    {
        InternetNode => 0,
        DeviceNode d => d.Role switch
        {
            "isp" => 1,
            "firewall" => 2,
            "switch" => 3,
            "server" or "nas" => 5,
            _ => 4,
        },
        _ => -1,   // panels: left column
    };

    /// <summary>Move commands for every unplaced top-level node (empty when all have positions).</summary>
    public static ImmutableList<Command> Commands(Project p)
    {
        var unplaced = p.TopLevel.Where(n => n.X is null || n.Y is null).ToList();
        if (unplaced.Count == 0) return [];
        var ctx = new RenderContext(p, new RenderOptions { Editor = true });
        var size = unplaced.ToDictionary(n => n.Id, n =>
        {
            var l = NodeRenderer.Render(ctx, n);
            return (l.Width, l.Height);
        });

        var placed = p.TopLevel.Where(n => n.X is not null && n.Y is not null).ToList();
        var startY = Margin;
        if (placed.Count > 0)
        {
            var bottoms = placed.Select(n => n.Y!.Value + NodeRenderer.Render(ctx, n).Height);
            startY = bottoms.Max() + RowGap;
        }

        var cmds = ImmutableList.CreateBuilder<Command>();
        // left column: title, VLAN table, legend
        var panels = unplaced.Where(n => Tier(n) < 0)
            .OrderBy(n => n switch { TitleNode => 0, VlanTableNode => 1, _ => 2 }).ToList();
        var py = startY;
        var leftW = 0.0;
        foreach (var n in panels)
        {
            cmds.Add(new MoveNode { Id = n.Id, X = Margin, Y = py });
            py += size[n.Id].Height + (n is TitleNode ? PanelGap / 2 : PanelGap);
            leftW = Math.Max(leftW, size[n.Id].Width);
        }

        var rows = unplaced.Where(n => Tier(n) >= 0).GroupBy(Tier).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        if (rows.Count == 0) return cmds.ToImmutable();
        var mainX = panels.Count > 0 ? Margin + leftW + 80 : Margin;
        double RowWidth(List<Node> r) => r.Sum(n => size[n.Id].Width) + NodeGap * (r.Count - 1);
        var maxW = rows.Max(RowWidth);
        var y = startY + (panels.Any(n => n is TitleNode) ? 0 : 0);
        foreach (var row in rows)
        {
            var x = mainX + (maxW - RowWidth(row)) / 2;
            var rowH = 0.0;
            foreach (var n in row)
            {
                cmds.Add(new MoveNode { Id = n.Id, X = Math.Round(x), Y = Math.Round(y) });
                x += size[n.Id].Width + NodeGap;
                rowH = Math.Max(rowH, size[n.Id].Height);
            }
            y += rowH + RowGap + (row.Count > 2 ? 40 : 0);
        }
        return cmds.ToImmutable();
    }

    /// <summary>Moves for arranging every top-level node from scratch (as if the file had no positions).</summary>
    public static Batch ArrangeAll(Project p)
    {
        var cleared = p with { Nodes = [.. p.Nodes.Select(n => n.Parent is null ? n with { X = null, Y = null } : n)] };
        return new Batch { Commands = Commands(cleared), Name = "Arrange" };
    }

    public static Project Apply(Project p)
    {
        var cmds = Commands(p);
        if (cmds.IsEmpty) return p;
        var r = new Batch { Commands = cmds, Name = "Arrange" }.Apply(p);
        return r.Project ?? p;
    }
}
