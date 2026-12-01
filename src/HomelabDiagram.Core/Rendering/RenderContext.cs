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

    private bool HideDomain => Options.Redacted && Project.Redaction.Domain;

    /// <summary>The domain as shown: the real one, or the placeholder when redacted (or none is set).</summary>
    public string ShownDomain =>
        HideDomain || string.IsNullOrWhiteSpace(Project.Meta.Domain) ? Project.Redaction.DomainPlaceholder : Project.Meta.Domain!;

    /// <summary>Fill {domain} and hide the real domain in any text.</summary>
    public string Sub(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("{domain}", ShownDomain);
        if (HideDomain && !string.IsNullOrWhiteSpace(Project.Meta.Domain))
            s = (_domainPattern ??= DomainPattern(Project.Meta.Domain!.Trim())).Replace(s, Project.Redaction.DomainPlaceholder.Replace("$", "$$"));
        return s;
    }

    private Regex? _domainPattern;

    /// <summary>
    /// The domain as whole host-name labels only, so a short domain such as "lan" leaves "VLAN" and "Planet" alone:
    /// not inside a longer label ("example.com.au"), and a one-label domain only after a dot ("nas.lan", "*.lan").
    /// </summary>
    public static Regex DomainPattern(string domain) => new(
        (domain.Contains('.') ? @"(?<![\p{L}\p{N}-])" : @"(?<=\.)") + Regex.Escape(domain) + @"(?![\p{L}\p{N}-]|\.[\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string Fqdn(string host) => $"{host}.{ShownDomain}";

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

    /// <summary>(text, color) for a hostname line: public host.domain in blue, else name.internal.</summary>
    public (string? Text, string? Color) Hostname(string? host, string? @internal) =>
        !string.IsNullOrWhiteSpace(host) ? ((string?)Fqdn(host!), (string?)Theme.Link)
        : !string.IsNullOrWhiteSpace(@internal) ? ((string?)$"{@internal}.internal", (string?)null)
        : ((string?)null, (string?)null);
}
