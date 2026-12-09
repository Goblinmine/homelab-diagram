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
        new(LinkKind.Console, N("Console (HDMI + USB)"), N("Console")),
    ];

    /// <summary>The kinds the link handle's menu offers: all but the console (a network cable between two cards takes a free
    /// or a new port at each end).</summary>
    public static IEnumerable<Entry> ForHandle => All.Where(e => e.Kind != LinkKind.Console);

    public static string Name(LinkKind k) => All.First(e => e.Kind == k).Name;
    public static string Short(LinkKind k) => All.First(e => e.Kind == k).Short;

    /// <summary>The file's word for a kind ("cable", "power"…).</summary>
    public static string Key(LinkKind k) => LinkRenderer.Key(k);

    public static LinkKind? Parse(string? key) => All.Select(e => e.Kind).Cast<LinkKind?>().FirstOrDefault(k => Key(k!.Value) == key);

    /// <summary>The kinds the project has links of (in menu order), with how many: the Layers menu and the export offer these.</summary>
    public static IReadOnlyList<(Entry Kind, int Count)> InUse(Project p) =>
        [.. All.Select(e => (e, p.Links.Count(l => l.Kind == e.Kind))).Where(t => t.Item2 > 0)];

    /// <summary>The command that shows or hides one kind of link.</summary>
    public static HomelabDiagram.Core.Commands.SetLayers Toggle(Project p, LinkKind kind, bool show)
    {
        var hidden = (p.HiddenLayers ?? []).Where(k => k != kind).ToList();
        if (!show) hidden.Add(kind);
        return new HomelabDiagram.Core.Commands.SetLayers { Hidden = [.. hidden] };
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
