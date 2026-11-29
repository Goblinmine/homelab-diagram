using System.Collections.Concurrent;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>Resolves icon names to data URIs: project-embedded icons first, then the bundled glyphs.</summary>
public static class IconStore
{
    private static readonly ConcurrentDictionary<string, string?> Bundled = new();
    private static readonly ConcurrentDictionary<string, string> UriCache = new();

    public static IReadOnlyList<string> BundledNames { get; } = typeof(IconStore).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("HomelabDiagram.Core.Icons.", StringComparison.Ordinal) && n.EndsWith(".svg", StringComparison.Ordinal))
        .Select(n => n["HomelabDiagram.Core.Icons.".Length..^4])
        .Order()
        .ToList();

    public static string? BundledSvg(string name) => Bundled.GetOrAdd(name, n =>
    {
        using var s = typeof(IconStore).Assembly.GetManifestResourceStream($"HomelabDiagram.Core.Icons.{n}.svg");
        if (s is null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    });

    public static string? Svg(Project p, string name) =>
        p.Icons.TryGetValue(name, out var svg) ? svg : BundledSvg(name);

    public static bool Exists(Project p, string name) => Svg(p, name) is not null;

    /// <summary>data: URI for an icon, or null when it is unknown (renderers draw a placeholder).</summary>
    public static string? DataUri(Project p, string name)
    {
        var svg = Svg(p, name);
        if (svg is null) return null;
        return UriCache.GetOrAdd(svg, s => "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)));
    }
}
