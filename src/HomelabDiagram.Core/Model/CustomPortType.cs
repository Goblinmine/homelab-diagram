using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

/// <summary>How wide a jack of a port type is drawn: one of the built-in jacks' widths, so port rows stay even.</summary>
public enum JackWidth
{
    /// <summary>44 px, like a coax or other jack.</summary>
    [JsonStringEnumMemberName("narrow")] Narrow,
    /// <summary>48 px, like an RJ45 jack.</summary>
    [JsonStringEnumMemberName("normal")] Normal,
    /// <summary>60 px, like an SFP cage.</summary>
    [JsonStringEnumMemberName("wide")] Wide,
}

/// <summary>
/// A kind of port the user defines for their project: HDMI, USB-C, an audio jack, a terminal block… A port with
/// <see cref="Port.CustomType"/> set to its id is drawn with this picture of the opening inside the jack (the editor still draws
/// the frame in the port's network colour and the network marks under it), and a drag from it makes the link
/// <see cref="Link"/> names. Defined once in the project (<c>portTypes</c>) and shared through template files (<c>portTypes</c>
/// there). The port keeps its <see cref="Port.Type"/> for older versions, which draw it as that jack.
/// </summary>
public sealed record CustomPortType
{
    /// <summary>Most characters the picture may have: a jack's opening is a few shapes (a photo is shrunk on upload).</summary>
    public const int MaxSvgLength = 100 * 1024;

    /// <summary>Key the ports name in their <c>portType</c> ("hdmi", "usb-c").</summary>
    public required string Id { get; init; }
    /// <summary>What it is called: a port's Type list, the port types in the Project tab ("HDMI").</summary>
    public required string Name { get; init; }
    public JackWidth Width { get; init; } = JackWidth.Normal;
    /// <summary>
    /// The opening as an SVG document, drawn as an image fitted into the jack. <c>currentColor</c> in it takes the theme's colour
    /// for jack openings; other colours stay as they are.
    /// </summary>
    public required string Svg { get; init; }
    /// <summary>
    /// What a drag from a port of this type makes: left out, a network cable (as from an RJ45 port); else a console link, of the
    /// project's link type with this key when there is one ("console" for a plain console link). Such a port takes no network
    /// cable: a cable dropped on its card goes into another port.
    /// </summary>
    public string? Link { get; init; }

    /// <summary>Does a drag from such a port make a console link rather than a network cable?</summary>
    [JsonIgnore] public bool MakesConsole => Link is not null;

    /// <summary>The jack's width in px.</summary>
    [JsonIgnore] public double JackW => Width switch { JackWidth.Narrow => 44, JackWidth.Wide => 60, _ => 48 };

    /// <summary>
    /// The picture as drawn: <c>currentColor</c> replaced by <paramref name="hole"/> (the theme's colour for openings), and the SVG
    /// namespace added when the file leaves it out, without which a browser draws an SVG image as nothing.
    /// </summary>
    public string Picture(string hole)
    {
        var svg = Svg.Replace("currentColor", hole, StringComparison.OrdinalIgnoreCase);
        var start = svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        var end = start < 0 ? -1 : svg.IndexOf('>', start);
        if (end > start && !svg[start..end].Contains("xmlns=", StringComparison.Ordinal))
            svg = svg.Insert(start + 4, " xmlns=\"http://www.w3.org/2000/svg\"");
        return svg;
    }

    /// <summary>Why this port type can't be used (English), or null when it is fine: an id, a name, an SVG picture, a known width.</summary>
    public ErrorText? Problem()
    {
        if (!Commands.Ids.IsValid(Id)) return new ErrorText("the port type key '{0}' must be letters, digits, - _ and . (at most 64)", Id);
        if (string.IsNullOrWhiteSpace(Name)) return new ErrorText("the port type '{0}' has no name", Id);
        if (!Enum.IsDefined(Width)) return new ErrorText("the port type '{0}' has an unknown width (narrow, normal or wide)", Id);
        if (string.IsNullOrWhiteSpace(Svg) || !Svg.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return new ErrorText("the port type '{0}' has no SVG picture", Id);
        if (Svg.Length > MaxSvgLength) return new ErrorText("the picture of the port type '{0}' is larger than {1} KB", Id, MaxSvgLength / 1024);
        if (Link is not null && !Commands.Ids.IsValid(Link)) return new ErrorText("'{0}' is not a link type key", Link);
        return null;
    }
}
