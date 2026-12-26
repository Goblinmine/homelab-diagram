using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Layout;

/// <summary>
/// The boxes of a card (<see cref="CardNode"/>): the items directly inside it, each in a cell of the card's grid. A box without
/// a cell of its own is placed along the arrows between the boxes: below (or, for a card laid out to the right, right of) the
/// boxes its arrows come from, under the middle of them.
/// </summary>
public static class CardGrid
{
    /// <summary>The boxes of the card, in list order.</summary>
    public static List<ItemNode> Boxes(Project p, string card) => [.. p.Children(card).OfType<ItemNode>()];

    /// <summary>Is the node a box in a card (an item directly inside a card)?</summary>
    public static bool IsBox(Project p, Node n) => n is ItemNode { Parent: { } up } && p.Find(up) is CardNode;

    /// <summary>The default name of an item: a box left without a name shows the name of what it stands for.</summary>
    private const string DefaultName = "Item";

    /// <summary>
    /// The box as it is drawn: what it leaves out (name, icons, type and ref, note) comes from the device or item it stands for
    /// (<see cref="ItemNode.Of"/>), and so do the rows of a box without a name of its own (a box called something else is one
    /// part of it). A box that stands for nothing, or for something that is gone, as it is.
    /// </summary>
    public static ItemNode Shown(Project p, ItemNode box)
    {
        if (box.Of is not { } of || of == box.Id || p.Find(of) is not { } target) return box;
        var unnamed = string.IsNullOrWhiteSpace(box.Name) || box.Name == DefaultName;
        return target switch
        {
            ItemNode i => box with
            {
                Name = unnamed ? i.Name : box.Name,
                Icons = box.Icons.Count > 0 ? box.Icons : i.Icons,
                Type = box.Type.Length > 0 || box.Ref is not null ? box.Type : i.Type,
                Ref = box.Ref ?? (box.Type.Length > 0 ? null : i.Ref),
                Note = box.Note ?? i.Note,
                Rows = box.Rows.Count > 0 || !unnamed ? box.Rows : i.Rows,
            },
            DeviceNode d => box with
            {
                Name = unnamed ? d.Name : box.Name,
                Icons = box.Icons.Count > 0 ? box.Icons : d.Icons,
                Type = box.Type.Length > 0 || box.Ref is not null ? box.Type : d.Type,
                Note = box.Note ?? d.Model ?? d.Os,
            },
            _ => unnamed ? box with { Name = target.DisplayName } : box,
        };
    }

    /// <summary>The links between two boxes of the card (a → b), each pair of boxes once per direction.</summary>
    public static List<(string A, string B)> Arrows(Project p, IReadOnlyCollection<ItemNode> boxes)
    {
        var ids = boxes.Select(b => b.Id).ToHashSet();
        return [.. p.Links.Where(l => l.A.Node != l.B.Node && ids.Contains(l.A.Node) && ids.Contains(l.B.Node))
            .Select(l => (l.A.Node, l.B.Node)).Distinct()];
    }

    /// <summary>Every box's cell: its own, else one found along the arrows (never a cell another box has).</summary>
    public static Dictionary<string, GridCell> Cells(Project p, CardNode card)
    {
        var boxes = Boxes(p, card.Id);
        var cells = new Dictionary<string, GridCell>();
        foreach (var b in boxes)
            if (b.Cell is { } c && !cells.Values.Contains(c)) cells[b.Id] = c;
        var open = boxes.Where(b => !cells.ContainsKey(b.Id)).ToList();
        if (open.Count == 0) return cells;
        var right = card.Direction == FlowDirection.Right;
        var arrows = Arrows(p, boxes);
        // in "flow" terms: rank = how far along the arrows, place = across them (down: row and column; right: column and row)
        GridCell Cell(int rank, int place) => right ? new GridCell { Column = rank, Row = place } : new GridCell { Column = place, Row = rank };
        (int Rank, int Place) Flow(GridCell c) => right ? (c.Column, c.Row) : (c.Row, c.Column);

        if (cells.Count == 0)
        {
            // nothing placed yet: layers by the longest way along the arrows, each box under the middle of the boxes before it
            var rank = Ranks(boxes, arrows);
            var places = new Dictionary<string, int>();
            foreach (var layer in Ordered(boxes, arrows, rank))
            {
                var wanted = layer.Select(b =>
                {
                    var from = arrows.Where(a => a.B == b.Id && places.ContainsKey(a.A)).Select(a => places[a.A]).ToList();
                    return (Box: b, Want: from.Count > 0 ? from.Average() : (double?)null);
                }).ToList();
                // in the layer's order, each under the middle of the boxes before it where that is free
                var next = 0;
                foreach (var w in wanted)
                {
                    var at = Math.Max(next, w.Want is { } x ? (int)Math.Round(x, MidpointRounding.AwayFromZero) : next);
                    places[w.Box.Id] = at;
                    next = at + 1;
                }
            }
            foreach (var b in boxes) cells[b.Id] = Cell(rank[b.Id], places[b.Id]);
            return cells;
        }

        // some placed by hand: each other box in the first free cell near where its arrows say
        foreach (var b in open)
        {
            var from = arrows.Where(a => a.B == b.Id && cells.ContainsKey(a.A)).Select(a => Flow(cells[a.A])).ToList();
            var to = arrows.Where(a => a.A == b.Id && cells.ContainsKey(a.B)).Select(a => Flow(cells[a.B])).ToList();
            int r, want;
            if (from.Count > 0) (r, want) = (from.Max(f => f.Rank) + 1, (int)Math.Round(from.Average(f => f.Place)));
            else if (to.Count > 0) (r, want) = (Math.Max(0, to.Min(t => t.Rank) - 1), (int)Math.Round(to.Average(t => t.Place)));
            else (r, want) = (0, cells.Values.Select(c => Flow(c).Place).DefaultIfEmpty(-1).Max() + 1);
            var taken = cells.Values.Select(Flow).Where(f => f.Rank == r).Select(f => f.Place).ToHashSet();
            var place = Enumerable.Range(0, 200).SelectMany(k => k == 0 ? [want] : new[] { want + k, want - k })
                .First(x => x >= 0 && !taken.Contains(x));
            cells[b.Id] = Cell(r, place);
        }
        return cells;
    }

    /// <summary>
    /// The boxes in layers (by <paramref name="rank"/>), each layer in an order that crosses few arrows: sorted a few times by
    /// where the boxes their arrows come from sit, then by where the boxes they lead to sit (list order breaks ties).
    /// </summary>
    private static List<List<ItemNode>> Ordered(List<ItemNode> boxes, List<(string A, string B)> arrows, Dictionary<string, int> rank)
    {
        var layers = boxes.GroupBy(b => rank[b.Id]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        var index = boxes.Select((b, i) => (b.Id, i)).ToDictionary(t => t.Id, t => t.i);
        var pos = new Dictionary<string, double>();
        foreach (var layer in layers)
            for (var i = 0; i < layer.Count; i++) pos[layer[i].Id] = i;
        void Sort(List<ItemNode> layer, Func<string, IEnumerable<string>> near)
        {
            var key = layer.ToDictionary(b => b.Id, b => near(b.Id).Where(pos.ContainsKey).Select(id => pos[id]).DefaultIfEmpty(pos[b.Id]).Average());
            layer.Sort((x, y) => key[x.Id] != key[y.Id] ? key[x.Id].CompareTo(key[y.Id]) : index[x.Id].CompareTo(index[y.Id]));
            for (var i = 0; i < layer.Count; i++) pos[layer[i].Id] = i;
        }
        for (var round = 0; round < 4; round++)
        {
            for (var r = 1; r < layers.Count; r++)
                Sort(layers[r], id => arrows.Where(a => a.B == id && rank[a.A] < rank[id]).Select(a => a.A));
            for (var r = layers.Count - 2; r >= 0; r--)
                Sort(layers[r], id => arrows.Where(a => a.A == id && rank[a.B] > rank[id]).Select(a => a.B));
        }
        return layers;
    }

    /// <summary>
    /// How far along the arrows each box is: 0 for a box no arrow leads to, else one more than the farthest box an arrow comes
    /// from. Arrows that close a circle (a box that answers the one asking) don't count.
    /// </summary>
    private static Dictionary<string, int> Ranks(List<ItemNode> boxes, List<(string A, string B)> arrows)
    {
        // the arrows that close a circle: found by walking along the arrows from each box in list order
        var state = new Dictionary<string, int>();   // 1 = on the walk, 2 = done
        var back = new HashSet<(string, string)>();
        var order = new List<string>();
        void Walk(string v)
        {
            state[v] = 1;
            foreach (var a in arrows.Where(a => a.A == v))
            {
                if (state.TryGetValue(a.B, out var s)) { if (s == 1) back.Add(a); continue; }
                Walk(a.B);
            }
            state[v] = 2;
            order.Add(v);
        }
        // boxes no arrow leads to first, so a circle is broken at the arrow that comes back to them
        foreach (var b in boxes.OrderBy(b => arrows.Any(a => a.B == b.Id) ? 1 : 0))
            if (!state.ContainsKey(b.Id)) Walk(b.Id);
        order.Reverse();
        var rank = boxes.ToDictionary(b => b.Id, _ => 0);
        foreach (var v in order)
            foreach (var a in arrows.Where(a => a.A == v && !back.Contains(a)))
                rank[a.B] = Math.Max(rank[a.B], rank[v] + 1);
        return rank;
    }
}
