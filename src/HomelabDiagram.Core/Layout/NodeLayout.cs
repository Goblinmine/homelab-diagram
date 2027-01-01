using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>Where a cable may attach to a port, in the node's local coordinates.</summary>
public sealed record PortAnchor(string PortId, Pt Top, Pt Bottom, bool OnRow)
{
    /// <summary>Local x range a cable may enter the top edge at (edge ports slide towards their peer). Null = fixed.</summary>
    public (double Min, double Max)? SlideTop { get; init; }
    /// <summary>Same for the bottom edge.</summary>
    public (double Min, double Max)? SlideBottom { get; init; }
    /// <summary>The port's jack on a port row (local). Null for a port on the card's edge.</summary>
    public Rect? Jack { get; init; }
    /// <summary>The jack sits in the port row at the bottom of its card: a cable to a card beside it leaves downwards.</summary>
    public bool Below { get; init; }
    /// <summary>The edge the port's links leave at, whichever side the other end is on (true: the top, false: the bottom): a
    /// jack in a port row of two rows whose links leave on the side of their row. Null: the edge facing the other end.</summary>
    public bool? LeavesUp { get; init; }
    /// <summary>Where a click or a dropped cable counts as the jack: the jack and its label above.</summary>
    public Rect? JackHit => FaceHit ?? (Jack is { } j ? new Rect(j.X - 2, j.Y - 8, j.W + 4, j.H + 16) : null);
    public Rect? FaceHit { get; init; }
    /// <summary>The frame drawn round a selected or highlighted jack.</summary>
    public Rect? JackFrame => Jack is { } j ? new Rect(j.X - 5, j.Y - 4, j.W + 10, j.H + 8) : null;
}

/// <summary>An insert position inside a container: draw the marker at <see cref="Y"/>, insert at child <see cref="Index"/>.</summary>
public readonly record struct Slot(double Y, int Index);

/// <summary>
/// Clickable / droppable part of a node (local coordinates): a nested node (zone, group, guest), a
/// drop area (a zone column, a device's guest list) or a tile that can be dragged within its list (a service, a hardware part).
/// </summary>
public sealed record HitRegion(string Id, string Kind, Rect Rect)
{
    /// <summary>Container regions: where children can be dropped.</summary>
    public IReadOnlyList<Slot> Slots { get; init; } = [];
    /// <summary>Zone column number for kind "zoneColumn".</summary>
    public int Column { get; init; } = -1;
    /// <summary>The node that owns the slots (container id).</summary>
    public string? Container { get; init; }
    /// <summary>Child kinds the slots accept, space separated ("group guest").</summary>
    public string? Accepts { get; init; }
    /// <summary>A device's service or hardware tile (kind "service" / "hardware", <see cref="Container"/> = the device): its
    /// place in the device's list. -1 for other regions.</summary>
    public int Index { get; init; } = -1;

    /// <summary>A box in a card (kind "item"): links between boxes of one card reach it from any side, as a card.</summary>
    public bool Box { get; init; }
    /// <summary>A cell of a card's grid (kind "cell", <see cref="Container"/> = the card): its row; its column is <see cref="Column"/>.</summary>
    public int Row { get; init; } = -1;

    public bool Takes(string kind) => Accepts is not null && Accepts.Split(' ').Contains(kind);
}

/// <summary>Laid-out top-level node: its size, drawing, port anchors and nested regions, all local to (X, Y).</summary>
public sealed class NodeLayout
{
    public required Node Node { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required SvgEl Element { get; init; }
    public Dictionary<string, PortAnchor> Ports { get; init; } = [];
    public Dictionary<int, PortAnchor> Outlets { get; init; } = [];
    public PortAnchor? Anchor(PortRef end) => end.Outlet is { } outlet ? Outlets.GetValueOrDefault(outlet)
        : end.Port is { } port ? Ports.GetValueOrDefault(port) : null;
    public List<HitRegion> Regions { get; init; } = [];
    /// <summary>Body top (below a folder tab); cables from above end here.</summary>
    public double BodyTop { get; init; }
    /// <summary>Width of the folder tab on the top-left edge (devices; 0 = none): links without a port touch the top edge right of it.</summary>
    public double TabW { get; init; }
    /// <summary>Where the node's name is drawn (local): a card's tab, an area's or a note's name, the internet's name. A click
    /// there still selects a locked node. Null for the panels without one (title, network table, legend).</summary>
    public Rect? Name { get; init; }

    public double X => Node.X ?? 0;
    public double Y => Node.Y ?? 0;
    public Rect Bounds => new(X, Y, Width, Height);

    /// <summary>Same layout for a node that only moved.</summary>
    public NodeLayout WithNode(Node n) => new()
    {
        Node = n,
        Width = Width,
        Height = Height,
        Element = Element,
        Ports = Ports,
        Outlets = Outlets,
        Regions = Regions,
        BodyTop = BodyTop,
        TabW = TabW,
        Name = Name,
    };

    public Pt Abs(Pt local) => new(local.X + X, local.Y + Y);
    public Rect Abs(Rect local) => local.Offset(X, Y);
}
