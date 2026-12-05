using System.Net.Http;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Services;

/// <summary>SVG/PNG export with the Fira fonts embedded, so the image looks the same everywhere.</summary>
public sealed partial class ExportService(HttpClient http, EditorState state, JsBridge js,
    Microsoft.Extensions.Localization.IStringLocalizer<Resources.Strings> l)
{
    private static readonly (string Family, int Weight, string File)[] FontFiles =
    [
        ("Fira Sans", 400, "FiraSans-Regular"), ("Fira Sans", 500, "FiraSans-Medium"), ("Fira Sans", 600, "FiraSans-SemiBold"),
        ("Fira Sans", 700, "FiraSans-Bold"), ("Fira Code", 400, "FiraCode-Regular"), ("Fira Code", 500, "FiraCode-Medium"),
    ];
    private IReadOnlyList<FontFile>? _fonts;

    /// <summary>The Fira fonts an export embeds (fetched once); the assistant's render tool embeds them too.</summary>
    public async Task<IReadOnlyList<FontFile>> FontsAsync()
    {
        if (_fonts is not null) return _fonts;
        var list = new List<FontFile>();
        foreach (var (family, weight, file) in FontFiles)
            list.Add(new FontFile(family, weight, await http.GetByteArrayAsync($"fonts/{file}.woff2")));
        return _fonts = list;
    }

    private async Task<(string Svg, Rect Bounds)> BuildAsync(bool redacted)
    {
        var options = new ExportOptions { Redacted = redacted, Fonts = await FontsAsync() };
        var layout = new LayoutCache().Build(state.Project, state.ExportOptions(redacted));
        return (SvgExporter.Export(layout, options), layout.Bounds.Inflate(options.Padding));
    }

    private string BaseName(bool redacted)
    {
        var stem = state.FileName is { } f ? f.Replace(".homelab.json", "").Replace(".json", "") : Slug(state.Project.Meta.Title);
        return redacted ? stem : stem + "-unredacted";
    }

    public async Task<string> ExportSvgAsync(bool redacted)
    {
        var (svg, _) = await BuildAsync(redacted);
        var name = await js.Invoke<string?>("saveText", BaseName(redacted) + ".svg", svg, "image/svg+xml");
        return name is null ? l["Export cancelled."] : l["Saved {0}.", name];
    }

    public async Task<string> ExportPngAsync(bool redacted, double scale)
    {
        var (svg, b) = await BuildAsync(redacted);
        var size = await js.Invoke<string>("savePng", svg, b.W, b.H, scale, BaseName(redacted) + ".png");
        return l["Saved {0} ({1} px).", BaseName(redacted) + ".png", size];
    }

    /// <summary>
    /// An SVG from Core (the assistant's render tool, with <see cref="FontsAsync"/> embedded) as a PNG whose longer side is at
    /// most <paramref name="maxPx"/>.
    /// </summary>
    public async Task<RenderedPng> RasterizeAsync(string svg, int maxPx) => await js.Invoke<RenderedPng>("svgToPng", svg, maxPx);

    /// <summary>A PNG as base64, and its size in pixels.</summary>
    public sealed record RenderedPng(string Data, int Width, int Height);

    private static string Slug(string s)
    {
        var slug = NonWord().Replace(s.ToLowerInvariant(), "-").Trim('-');
        return slug.Length == 0 ? "homelab" : slug;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonWord();
}
