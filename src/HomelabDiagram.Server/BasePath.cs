using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticAssets;

namespace HomelabDiagram.Server;

/// <summary>
/// Hosted mode under a sub-path (<c>HOMELAB_BASE_PATH=/diagram</c>: https://example.com/diagram/). Works behind a reverse proxy
/// that passes the prefix on and behind one that strips it: a request with the prefix loses it here, one without is taken as
/// it is. The editor's page gets the sub-path as its base address, which everything in it is relative to.
/// </summary>
public static partial class BasePath
{
    public const string Variable = "HOMELAB_BASE_PATH";

    /// <summary>"diagram", "/diagram" and "/diagram/" as "/diagram"; null for none ("" or "/").</summary>
    /// <exception cref="FormatException">It is no path: an address, or characters a path segment here can't have.</exception>
    public static string? Parse(string? value)
    {
        var path = value?.Trim().Trim('/');
        if (string.IsNullOrEmpty(path)) return null;
        if (!Segments().IsMatch(path) || path.Split('/').Any(s => s is "." or ".."))
            throw new FormatException($"{Variable} must be a path such as /diagram (letters, digits, - _ . ~ and /), not '{value}'.");
        return "/" + path;
    }

    /// <summary>Call it before anything that looks at the request's path. Does nothing without a sub-path.</summary>
    public static void UseBasePath(this WebApplication app, string? basePath)
    {
        if (basePath is null) return;
        app.UsePathBase(basePath);
        app.UseRouting();   // after the prefix is gone; without this call routing would run first
        string? page = null;
        app.Use(async (ctx, next) =>
        {
            // the page itself, asked for as /, /index.html or any address the editor would handle (the fallback)
            if (ctx.GetEndpoint()?.Metadata.GetMetadata<StaticAssetDescriptor>() is not { } asset || !IsPage(asset.AssetPath))
            {
                await next();
                return;
            }
            if (ctx.Request.PathBase.HasValue && !ctx.Request.Path.HasValue)
            {
                ctx.Response.Redirect(basePath + "/" + ctx.Request.QueryString);
                return;
            }
            page ??= PageAt(await ReadPage(app.Environment), basePath);
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.WriteAsync(page);
        });
    }

    private static bool IsPage(string asset) => asset is "index.html" or "index.html.gz" or "index.html.br";

    private static async Task<string> ReadPage(IWebHostEnvironment env)
    {
        await using var file = env.WebRootFileProvider.GetFileInfo("index.html").CreateReadStream();
        using var reader = new StreamReader(file);
        return await reader.ReadToEndAsync();
    }

    /// <summary>The page with the sub-path as its base address. Opened outside of it (the container's own port, without the
    /// proxy) it goes there, because the editor only starts below its base address.</summary>
    internal static string PageAt(string html, string basePath)
    {
        var tag = BaseTag().Match(html);
        if (!tag.Success) throw new InvalidOperationException("index.html has no <base href>");
        var page = $"<base href=\"{basePath}/\" />\n    <script>if (!location.pathname.startsWith('{basePath}/')) location.replace('{basePath}/');</script>";
        return html[..tag.Index] + page + html[(tag.Index + tag.Length)..];
    }

    [GeneratedRegex(@"^[A-Za-z0-9\-._~]+(/[A-Za-z0-9\-._~]+)*$")]
    private static partial Regex Segments();

    [GeneratedRegex("<base href=\"[^\"]*\" ?/?>")]
    private static partial Regex BaseTag();
}
