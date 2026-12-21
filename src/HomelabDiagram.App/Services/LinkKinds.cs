using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using static HomelabDiagram.App.Resources.Text;

namespace HomelabDiagram.App.Services;

/// <summary>What the editor calls the kinds of links (English, translated where shown), in menu order.</summary>
public static class LinkKinds
{
    public sealed record Entry(LinkKind Kind, string Name, string Short);

    /// <summary>Every kind: a network cable first, then the kinds the link handle offers, then the console.</summary>
    public static readonly IReadOnlyList<Entry> All =
    [
        new(LinkKind.Cable, N("Network cable"), N("Cable")),
        new(LinkKind.Power, N("Power"), N("Power")),
        new(LinkKind.Wireless, N("Wi-Fi"), N("Wi-Fi")),
        new(LinkKind.Tunnel, N("Tunnel / VPN"), N("Tunnel")),
        new(LinkKind.Powerline, N("Powerline"), N("Powerline")),
        new(LinkKind.Flow, N("Flow / depends on"), N("Flow")),
        new(LinkKind.Console, N("Console (HDMI, USB)"), N("Console")),
    ];

    /// <summary>The kinds the link handle's menu offers: all but the console (a network cable between two cards takes a free
    /// or a new port at each end).</summary>
    public static IEnumerable<Entry> ForHandle => All.Where(e => e.Kind != LinkKind.Console);

    public static string Name(LinkKind k) => All.First(e => e.Kind == k).Name;
    public static string Short(LinkKind k) => All.First(e => e.Kind == k).Short;

    /// <summary>The file's word for a kind ("cable", "power"…).</summary>
    public static string Key(LinkKind k) => LinkRenderer.Key(k);

    public static LinkKind? Parse(string? key) => All.Select(e => e.Kind).Cast<LinkKind?>().FirstOrDefault(k => Key(k!.Value) == key);

    // ---- link types in the Kind menus: their entries are "type:" and the link type's key, the kinds' their key

    /// <summary>The Kind menu value of a link type ("type:hdmi").</summary>
    public static string TypeChoice(string id) => "type:" + id;

    /// <summary>The link type key in a Kind menu value made by <see cref="TypeChoice"/>, else null (a kind).</summary>
    public static string? TypeOfChoice(string? value) => value?.StartsWith("type:", StringComparison.Ordinal) == true ? value[5..] : null;

    /// <summary>What a link's Kind menu shows: its link type, else its kind.</summary>
    public static string Choice(Project p, Link l) => p.TypeOf(l) is { } t ? TypeChoice(t.Id) : Key(l.Kind);

    /// <summary>
    /// The Kind menu: the kinds that fit (<paramref name="fits"/>), each translated, with the project's link types after the
    /// console when a console link fits (their names are the user's own, not translated).
    /// </summary>
    public static IEnumerable<(string Value, string Text)> Choices(Project p, Func<LinkKind, bool> fits, Func<string, string> translate)
    {
        foreach (var e in All.Where(e => fits(e.Kind)))
        {
            yield return (Key(e.Kind), translate(e.Name));
            if (e.Kind == LinkKind.Console)
                foreach (var t in p.LinkTypes) yield return (TypeChoice(t.Id), t.Name);
        }
    }

    /// <summary>What a link is called: its link type's name, else its kind's (translated).</summary>
    public static string NameOf(Project p, Link l, Func<string, string> translate) => p.TypeOf(l)?.Name ?? translate(Name(l.Kind));

    /// <summary>Its link type's name, else its kind's short name (translated): the lists of a card's links.</summary>
    public static string ShortOf(Project p, Link l, Func<string, string> translate) => p.TypeOf(l)?.Name ?? translate(Short(l.Kind));

    // ---- Layers: one switch per kind, and one per link type

    /// <summary>One switch in Layers and the export: a kind (<see cref="Kind"/>) or a link type (<see cref="Type"/>).</summary>
    public sealed record Layer(LinkKind? Kind, LinkType? Type, int Count, bool Shown)
    {
        /// <summary>The kind's English name (translate it), or the link type's own name.</summary>
        public string Name => Type?.Name ?? All.First(e => e.Kind == Kind).Name;
    }

    /// <summary>The kinds and link types the project has links of (in menu order), with how many: Layers and the export offer these.</summary>
    public static IReadOnlyList<Layer> Layers(Project p)
    {
        var list = new List<Layer>();
        foreach (var e in All)
        {
            var n = p.Links.Count(l => l.Kind == e.Kind && p.TypeOf(l) is null);
            if (n > 0) list.Add(new Layer(e.Kind, null, n, p.Shows(e.Kind)));
            if (e.Kind != LinkKind.Console) continue;
            foreach (var t in p.LinkTypes)
                if (p.Links.Count(l => p.TypeOf(l) == t) is > 0 and var m) list.Add(new Layer(null, t, m, p.ShowsType(t.Id)));
        }
        return list;
    }

    /// <summary>The command that shows or hides one kind of link, or one link type.</summary>
    public static HomelabDiagram.Core.Commands.SetLayers Toggle(Project p, Layer layer, bool show)
    {
        var hidden = (p.HiddenLayers ?? []).Where(k => k != layer.Kind).ToList();
        if (!show && layer.Kind is { } kind) hidden.Add(kind);
        var types = (p.HiddenLinkTypes ?? []).Where(t => t != layer.Type?.Id).ToList();
        if (!show && layer.Type is { } type) types.Add(type.Id);
        return new HomelabDiagram.Core.Commands.SetLayers { Hidden = [.. hidden], HiddenTypes = [.. types] };
    }

    /// <summary>An inline SVG sample of a link type's line, for the menus (Layers, the export, the link types list).</summary>
    public static string TypeSample(LinkType t)
    {
        var (dash, cap) = HomelabDiagram.Core.Rendering.LinkRenderer.Dash(t.Pattern, t.Width);
        // a project file is read without the checks a command makes: only a real colour goes into the markup
        var color = HomelabDiagram.Core.Themes.Theme.IsColor(t.Color) ? t.Color : "#8d9aab";
        var w = t.Width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dashAttr = dash is null ? "" : $" stroke-dasharray=\"{dash}\"";
        return $"<svg class=\"type-sample\" viewBox=\"0 0 28 8\" aria-hidden=\"true\"><path d=\"M1 4 H27\" stroke=\"{color}\" stroke-width=\"{w}\" stroke-linecap=\"{cap}\" fill=\"none\"{dashAttr}/></svg>";
    }

    /// <summary>A short sample of the line in the Layers menu: (CSS class, colour).</summary>
    public static (string Class, string Color) Sample(LinkKind k, HomelabDiagram.Core.Themes.Theme t) => k switch
    {
        LinkKind.Cable => ("", t.Trunk),
        LinkKind.Console => ("dashed", t.Muted),
        LinkKind.Tunnel => ("dotted thin", t.Muted),
        LinkKind.Wireless => ("dotted", t.Muted),
        LinkKind.Power => ("thin", t.Power),
        LinkKind.Powerline => ("dashdot", t.Muted),
        _ => ("thin", t.Flow),
    };
}
