using System.Globalization;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using SkiaSharp;
using Svg;
using Svg.Skia;

namespace HomelabDiagram.Server;

/// <summary>
/// <c>POST /api/export</c>: a project file in, the picture the editor's Export image makes out, for scripts. The diagram
/// leaves the browser for the server here, so it is off unless <see cref="Variable"/> turns it on, in local mode too. Nothing
/// is stored or logged. Who may call it: <see cref="Mcp.McpEndpoint.UseMcpGuard"/>.
/// </summary>
public static partial class ExportApi
{
    public const string Path = "/api/export";
    public const string Variable = "HOMELAB_EXPORT_API";
    /// <summary>What the picture lacks (icons, letters), in the answer.</summary>
    public const string WarningHeader = "X-Export-Warning";

    private const int MaxBytes = 10 * 1024 * 1024;

    /// <summary>One picture at a time: drawing takes a second of a processor and up to some 100 MB.</summary>
    private static readonly SemaphoreSlim Drawing = new(1);

    /// <summary>Only a clear yes turns it on.</summary>
    public static bool On(IConfiguration config) => config[Variable]?.Trim().ToLowerInvariant() is "true" or "1" or "on" or "yes";

    public static void MapExportApi(this WebApplication app, bool on)
    {
        if (on) app.MapPost(Path, (Delegate)ExportAsync).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaxBytes));
        else app.MapPost(Path, () => Results.Text($"The export API is off on this server. {Variable}=true turns it on.\n", statusCode: StatusCodes.Status404NotFound));
    }

    /// <summary><c>?format=png|svg&amp;scale=1.6&amp;redacted=true</c>, all optional; a value it can't read is refused, never guessed.</summary>
    private static async Task<IResult> ExportAsync(HttpContext ctx)
    {
        static IResult Refuse(string why, int status = StatusCodes.Status400BadRequest) => Results.Text(why + "\n", statusCode: status);
        string Asked(string name, string other) => ctx.Request.Query[name].ToString() is { Length: > 0 } v ? v : other;

        var format = Asked("format", "png").ToLowerInvariant();
        if (format is not ("png" or "svg")) return Refuse("format is png or svg.");
        if (!bool.TryParse(Asked("redacted", "true"), out var redacted)) return Refuse("redacted is true or false.");
        if (!double.TryParse(Asked("scale", "1.6"), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || scale is not (>= 0.1 and <= 8))
            return Refuse("scale is a number from 0.1 to 8.");
        using var body = new StreamReader(ctx.Request.Body);
        var text = await body.ReadToEndAsync(ctx.RequestAborted);

        if (!await Drawing.WaitAsync(TimeSpan.FromSeconds(30), ctx.RequestAborted))
            return Refuse("The server is busy with other pictures. Try again later.", StatusCodes.Status503ServiceUnavailable);
        try
        {
            var p = await WithIconsAsync(Read(text));
            var warnings = new List<string>();
            var missing = IconCollection.Used(p).Where(n => !IconStore.Exists(p, n)).ToList();
            if (missing.Count > 0) warnings.Add($"Icons left out: {string.Join(", ", missing.Take(20))}");
            // off the request's thread: it is a second of drawing without a pause
            var picture = await Task.Run(() => Draw(p, redacted, format == "png" ? scale : null, warnings));
            if (warnings.Count > 0) ctx.Response.Headers[WarningHeader] = NotAscii().Replace(string.Join(". ", warnings), "?");
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Bytes(picture, format == "png" ? "image/png" : "image/svg+xml");
        }
        catch (Exception e) when (e is InvalidDataException or FormatException or InvalidOperationException or NotSupportedException
                                      or System.Text.Json.JsonException or System.Xml.XmlException)
        {
            return Refuse($"The file could not be exported: {e.Message}");
        }
        finally
        {
            Drawing.Release();
        }
    }

    /// <summary>The project as the editor opens it: an old inventory converted, cards without a place arranged.</summary>
    private static Project Read(string text)
    {
        if (text.AsSpan().TrimStart().StartsWith("{")) return AutoPlace.Apply(ProjectJson.Deserialize(text));
        if (!LegacyInventory.Looks(text)) throw new InvalidDataException("it is neither a homelab-diagram project file nor an inventory.yaml of the old tool.");
        return AutoPlace.Apply(LegacyInventory.Import(text).Project);
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static async Task<Project> WithIconsAsync(Project p)
    {
        IReadOnlyList<Command> icons;
        try { icons = await IconCollection.DownloadMissingAsync(Http, p); }
        catch (OperationCanceledException) { return p; }   // too slow: the picture shows letters in their place
        foreach (var icon in icons)
            if (icon.Apply(p) is { Ok: true, Project: { } with }) p = with;
        return p;
    }

    /// <summary>The picture's bytes: a PNG at <paramref name="scale"/>, or an SVG when that is null.</summary>
    internal static byte[] Draw(Project p, bool redacted, double? scale, List<string> warnings)
    {
        var svg = SvgExporter.Export(p, new ExportOptions
        {
            Redacted = redacted,
            // only an SVG file has to bring its fonts; in a PNG the text is drawn
            Fonts = scale is null ? [.. FontFile.Files.Select(f => new FontFile(f.Family, f.Weight, Resource(f.File + ".woff2")))] : [],
        });
        if (scale is not { } s)
            return System.Text.Encoding.UTF8.GetBytes(svg);

        // an icon in the file is somebody's SVG: it is only drawn, and loads nothing from this computer or the network
        SvgDocument.ResolveExternalElements = SvgDocument.ResolveExternalImages = SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
        using var text = new TextOutlines(f => Resource(f + ".ttf"));
        using var image = new SKSvg();
        image.Settings.EnableJavaScript = false;
        var drawn = image.FromSvg(text.Convert(svg)) ?? throw new InvalidDataException("the diagram could not be drawn.");
        var (w, h) = ((int)Math.Ceiling(drawn.CullRect.Width * s), (int)Math.Ceiling(drawn.CullRect.Height * s));
        if ((long)w * h > MaxPixels) throw new InvalidDataException($"the picture would have {w} × {h} pixels. Use a smaller scale, or format=svg.");
        using var bitmap = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Scale((float)s);
            canvas.DrawPicture(drawn);
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        if (text.Missing.Count > 0)
            warnings.Add($"No font on the server for {string.Join(" ", text.Missing.Take(20).Select(l => $"U+{l.EnumerateRunes().First().Value:X4}"))}");
        return png.ToArray();
    }

    /// <summary>256 MB of pixels in memory; a big lab at the default scale has 19 million.</summary>
    private const long MaxPixels = 64_000_000;

    private static byte[] Resource(string name)
    {
        using var s = typeof(ExportApi).Assembly.GetManifestResourceStream("Fonts." + name) ?? throw new InvalidOperationException($"the font {name} is missing from this build.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    [GeneratedRegex("[^ -~]")]
    private static partial Regex NotAscii();
}
