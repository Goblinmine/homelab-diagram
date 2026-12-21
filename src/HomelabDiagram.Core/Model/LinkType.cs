using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

/// <summary>How a link type's line is drawn.</summary>
public enum LinePattern
{
    [JsonStringEnumMemberName("solid")] Solid,
    [JsonStringEnumMemberName("dashed")] Dashed,
    [JsonStringEnumMemberName("dotted")] Dotted,
    [JsonStringEnumMemberName("dashDot")] DashDot,
    [JsonStringEnumMemberName("longDash")] LongDash,
}

/// <summary>What a link type draws at one end of its line.</summary>
public enum LinkEndMark
{
    [JsonStringEnumMemberName("none")] None,
    [JsonStringEnumMemberName("arrow")] Arrow,
    [JsonStringEnumMemberName("dot")] Dot,
    [JsonStringEnumMemberName("plug")] Plug,
}

/// <summary>
/// A kind of link the user defines for their project: HDMI, USB, audio, a fieldbus… A link of kind console with
/// <see cref="Link.Type"/> set to its id is drawn in this look and gets a legend row and a Layers switch of its own; it ends on
/// any card, zone or item, with or without a port, as a console link does. Defined once in the project (<c>linkTypes</c>) and
/// shared through template files (<c>linkTypes</c> there).
/// </summary>
public sealed record LinkType
{
    /// <summary>Most a link type's line may be wide: thinner than a 1 Gbit/s cable, so only network cables look thick.</summary>
    public const double MaxWidth = 2.2;
    public const double MinWidth = 1;

    /// <summary>Key the links name in their <c>type</c> ("hdmi", "usb", "audio").</summary>
    public required string Id { get; init; }
    /// <summary>What it is called: the Kind menus, the legend row, Layers ("HDMI").</summary>
    public required string Name { get; init; }
    /// <summary>The line's colour (#rrggbb).</summary>
    public string Color { get; init; } = "#8d9aab";
    public LinePattern Pattern { get; init; } = LinePattern.Dashed;
    /// <summary>Line width in px, from <see cref="MinWidth"/> to <see cref="MaxWidth"/>.</summary>
    public double Width { get; init; } = 2;
    /// <summary>What is drawn where the link starts (end a).</summary>
    public LinkEndMark Start { get; init; } = LinkEndMark.None;
    /// <summary>What is drawn where the link ends (end b).</summary>
    public LinkEndMark End { get; init; } = LinkEndMark.None;

    /// <summary>A mark at either end makes the link directed: its panel offers Reverse direction.</summary>
    [JsonIgnore] public bool Directed => Start != End;

    /// <summary>Why this link type can't be used (English), or null when it is fine: an id, a name, a colour, a width in range.</summary>
    public ErrorText? Problem()
    {
        if (!Commands.Ids.IsValid(Id)) return new ErrorText("the link type key '{0}' must be letters, digits, - _ and . (at most 64)", Id);
        if (string.IsNullOrWhiteSpace(Name)) return new ErrorText("the link type '{0}' has no name", Id);
        if (!Themes.Theme.IsColor(Color)) return new ErrorText("'{0}' is not a colour (use #rrggbb)", Color);
        if (!double.IsFinite(Width) || Width < MinWidth || Width > MaxWidth)
            return new ErrorText("a link type's width is {0} to {1} px (only network cables are thicker)", MinWidth, MaxWidth);
        if (!Enum.IsDefined(Pattern) || !Enum.IsDefined(Start) || !Enum.IsDefined(End)) return new ErrorText("the link type '{0}' has an unknown line or end", Id);
        return null;
    }
}
