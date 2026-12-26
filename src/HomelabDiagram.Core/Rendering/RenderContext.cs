using System.Text.RegularExpressions;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Themes;

namespace HomelabDiagram.Core.Rendering;

public sealed record RenderOptions
{
    /// <summary>Hide the real domain and SSID names (as configured in the project's redaction settings).</summary>
    public bool Redacted { get; init; } = true;
    /// <summary>Editor view: draws hints such as empty-group drop areas that an export leaves out.</summary>
    public bool Editor { get; init; }
    /// <summary>Translates the diagram's built-in texts ("HARDWARE", "SSIDs", legend rows…). Null = English.
    /// Keep one instance per language: it is part of the layout cache key.</summary>
    public Func<string, string>? Localize { get; init; }
}

/// <summary>Everything a renderer needs: project, theme, options, VLAN lookup and text substitution.</summary>
public sealed class RenderContext
{
    public Project Project { get; }
    public Theme Theme { get; }
    public RenderOptions Options { get; }
    private readonly Dictionary<string, Vlan> _vlans;

    public RenderContext(Project project, RenderOptions? options = null, Theme? theme = null)
    {
        Project = project;
        Options = options ?? new RenderOptions();
        Theme = theme ?? Theme.Load(project.Theme).With(project.ThemeColors);
        _vlans = project.Vlans.ToDictionary(v => v.Id);
    }

    private Redactor? _redactor;
    /// <summary>Hides the domain and public IPs in redacted output.</summary>
    public Redactor Redactor => _redactor ??= new Redactor(Project, Options.Redacted);

    /// <summary>The domain as shown: the real one, or the placeholder when redacted (or none is set).</summary>
    public string ShownDomain => Redactor.ShownDomain;

    /// <summary>Fill {domain}, and in redacted output hide the real domain and public IP addresses in any text.</summary>
    public string Sub(string? s) => Redactor.Sub(s);

    /// <summary>The domain as whole host-name labels only (see <see cref="Model.Redactor.DomainPattern"/>).</summary>
    public static Regex DomainPattern(string domain) => Redactor.DomainPattern(domain);

    /// <summary>A public host as shown: a short name with the domain, a full one as it is (hidden in redacted output).</summary>
    public string Fqdn(string host) => PublicHost.FullName(Project.Meta, host) is { } full ? Sub(full) : $"{host}.{ShownDomain}";

    /// <summary>Fields drawn on a card: those marked show, none in redacted output when the project hides fields.</summary>
    public IEnumerable<NodeField> ShownFields(Node n) =>
        Options.Redacted && Project.Redaction.Fields ? [] : (n.Fields ?? []).Where(f => f.Show);

    /// <summary>Wraps a card title in a link to the node's url: only in an unredacted export (never on the canvas,
    /// where a click selects, and never in redacted output, where the address would be a private detail).</summary>
    public SvgEl Link(Node n, SvgEl title) =>
        Options.Editor || Options.Redacted || !Commands.Command.IsWebUrl(n.Url)
            ? title
            : new SvgEl("a").A("href", n.Url).A("target", "_blank").Add(title);

    /// <summary>Built-in text in the current language (the English text is the key).</summary>
    public string L(string english) => Options.Localize?.Invoke(english) ?? english;

    public Vlan? Vlan(string? id) => id is not null && _vlans.TryGetValue(id, out var v) ? v : null;

    public string VlanColor(string? id, string? fallback = null) => Vlan(id)?.Color ?? fallback ?? Theme.Unknown;

    /// <summary>The overlay networks a device or an item is a member of (those that exist), in its order.</summary>
    public IReadOnlyList<Vlan> OverlaysOf(Node n) => [.. n.OverlayIds.Select(Vlan).OfType<Vlan>()];

    /// <summary>"VLAN 10 · LAN", or just the name when the tag isn't a VLAN number.</summary>
    public string VlanTag(string id)
    {
        var v = Vlan(id);
        if (v is null) return id;
        return v.Tag is { } t && t.StartsWith("VLAN", StringComparison.Ordinal) ? $"{t} · {v.Name}" : v.Name;
    }

    public string SsidName(Ssid s, int index)
    {
        if (!(Options.Redacted && Project.Redaction.SsidNames)) return s.Name;
        if (!string.IsNullOrWhiteSpace(s.RedactedName)) return s.RedactedName!;
        return Vlan(s.Vlan)?.Name ?? $"Wi-Fi {index + 1}";
    }

    /// <summary>
    /// A link's label as drawn: in redacted output the domain and public IP addresses are hidden, and a Wi-Fi link labelled
    /// with an SSID shows that SSID's redacted name, as the access point's card does.
    /// </summary>
    public string? LinkLabel(Link l)
    {
        if (string.IsNullOrWhiteSpace(l.Label) || !Options.Redacted) return l.Label;
        if (l.Kind == LinkKind.Wireless && Project.Redaction.SsidNames)
            foreach (var d in Project.Nodes.OfType<DeviceNode>())
                for (var i = 0; i < d.Ssids.Count; i++)
                    if (d.Ssids[i].Name == l.Label) return SsidName(d.Ssids[i], i);
        return Sub(l.Label);
    }

    /// <summary>(text, color) for a hostname line: public host.domain in blue, else the local name with
    /// the local domain (name.internal), which can contain the real domain: hidden in redacted output.</summary>
    public (string? Text, string? Color) Hostname(string? host, string? @internal) =>
        !string.IsNullOrWhiteSpace(host) ? ((string?)Fqdn(host!), (string?)Theme.Link)
        : !string.IsNullOrWhiteSpace(@internal) ? ((string?)Sub(Project.Meta.LocalName(@internal!)), (string?)null)
        : ((string?)null, (string?)null);
}
