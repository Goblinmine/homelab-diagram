using System.Collections.Immutable;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// The boxes of a card (<see cref="CardNode"/>): moving one to another cell of the card's grid, and giving all of them back to
/// the editor, which lays them out along their arrows. Both are one step of <see cref="SetNodeProps"/> on the boxes' cells.
/// </summary>
public static class Cards
{
    private static string N(string english) => english;

    /// <summary>
    /// Moves a box to a cell of its card (0-based). A box already there takes the moved box's old cell. Every box of the card
    /// keeps the cell it is drawn in now (those the editor placed get it written down, so nothing else moves), and rows and
    /// columns left empty close up. Null when the box isn't in a card or nothing changes.
    /// </summary>
    public static Batch? PlaceBox(Project p, string box, int column, int row)
    {
        if (p.Find(box) is not ItemNode moved || moved.Parent is not { } cardId || p.Find(cardId) is not CardNode card) return null;
        var cells = CardGrid.Cells(p, card);
        if (!cells.TryGetValue(box, out var from)) return null;
        var to = new GridCell { Column = Math.Clamp(column, 0, Command.MaxCell), Row = Math.Clamp(row, 0, Command.MaxCell) };
        if (to == from) return null;
        if (cells.FirstOrDefault(c => c.Key != box && c.Value == to).Key is { } other) cells[other] = from;
        cells[box] = to;
        cells = Compact(cells);
        return Write(p, card, cells, N("Move {0}"), moved.DisplayName);
    }

    /// <summary>Gives every box of the card back to the editor, which lays them out along their arrows. Null when none has a cell.</summary>
    public static Batch? Arrange(Project p, string cardId)
    {
        if (p.Find(cardId) is not CardNode card) return null;
        var cmds = CardGrid.Boxes(p, cardId).Where(b => b.Cell is not null)
            .Select(b => (Command)new SetNodeProps { Id = b.Id, Props = new JsonObject { ["cell"] = null } }).ToImmutableList();
        return cmds.Count == 0 ? null : new Batch { Commands = cmds, Name = N("Arrange {0}"), NameArgs = [card.DisplayName] };
    }

    /// <summary>The cells with the empty rows and columns between them taken out.</summary>
    private static Dictionary<string, GridCell> Compact(Dictionary<string, GridCell> cells)
    {
        var cols = cells.Values.Select(c => c.Column).Distinct().Order().Select((c, i) => (c, i)).ToDictionary(t => t.c, t => t.i);
        var rows = cells.Values.Select(c => c.Row).Distinct().Order().Select((r, i) => (r, i)).ToDictionary(t => t.r, t => t.i);
        return cells.ToDictionary(kv => kv.Key, kv => new GridCell { Column = cols[kv.Value.Column], Row = rows[kv.Value.Row] });
    }

    private static Batch? Write(Project p, CardNode card, Dictionary<string, GridCell> cells, string name, string arg)
    {
        var cmds = CardGrid.Boxes(p, card.Id).Where(b => cells.ContainsKey(b.Id) && b.Cell != cells[b.Id])
            .Select(b => (Command)new SetNodeProps
            {
                Id = b.Id,
                Props = new JsonObject { ["cell"] = new JsonObject { ["column"] = cells[b.Id].Column, ["row"] = cells[b.Id].Row } },
            }).ToImmutableList();
        return cmds.Count == 0 ? null : new Batch { Commands = cmds, Name = name, NameArgs = [arg] };
    }
}
