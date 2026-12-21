using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace HomelabDiagram.Server.Mcp;

/// <summary>
/// How MCP runs on this server. Local mode: on, at <c>http://127.0.0.1:&lt;port&gt;/mcp</c>, gated by the Allow click in the
/// tab. Hosted mode: only with a token of at least 16 characters (<c>HOMELAB_MCP_TOKEN</c>), which clients send as
/// <c>Authorization: Bearer</c>.
/// </summary>
/// <param name="LocalUrl">Local mode: the editor's address ("http://127.0.0.1:4780/"); null when hosted or when the URLs come
/// from the configuration.</param>
public sealed record McpSettings(bool Hosted, string? Token, string? LocalUrl, string Version)
{
    public const string TokenVariable = "HOMELAB_MCP_TOKEN";

    /// <summary>The server answers MCP and tabs connect for calls.</summary>
    public bool Enabled => !Hosted || Token is not null;

    /// <summary>The port local mode serves on (from <see cref="LocalUrl"/>), for the Host check; null when unknown.</summary>
    public int? Port => LocalUrl is not null && Uri.TryCreate(LocalUrl, UriKind.Absolute, out var u) ? u.Port : null;

    /// <summary>The token from the configuration (the environment variable), when it is long enough to count.</summary>
    public static string? TokenFrom(IConfiguration config) => config[TokenVariable] is { Length: >= 16 } t ? t : null;

    /// <summary>What an editor tab must say in its hello: hosted mode's token; null in local mode, where the Host and Origin
    /// checks and the Allow click are enough.</summary>
    public string? TabToken => Hosted ? Token : null;

    /// <summary><paramref name="given"/> is <paramref name="token"/>, compared in constant time (both hashed first, so not even
    /// the length shows).</summary>
    public static bool TokenMatches(string? given, string token)
    {
        if (given is null) return false;
        var a = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(given));
        var b = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
    }
}

/// <summary>
/// MCP on the server: <see cref="Wire.McpPath"/> (Streamable HTTP, stateless) lists the tools from Core and relays each call to
/// an editor tab connected at <see cref="Wire.SocketPath"/> (<see cref="McpRelay"/>). The guard in front checks Host, Origin
/// and the token (<see cref="UseMcpGuard"/>).
/// </summary>
public static class McpEndpoint
{
    public static IServiceCollection AddHomelabMcp(this IServiceCollection services, McpSettings settings)
    {
        services.AddSingleton(settings);
        if (!settings.Enabled) return services;
        services.AddHttpContextAccessor();
        services.AddSingleton(sp => new McpRelay(settings.Version, settings.Hosted, sp.GetRequiredService<ILogger<McpRelay>>())
        {
            TabToken = settings.TabToken,
            // the path goes only to the editor's own page (the socket's guard), never to /api/config
            StdioCommand = settings.Hosted ? null : StdioBridge.LaunchCommand(),
        });
        services.AddMcpServer(o =>
            {
                o.ServerInfo = new Implementation { Name = "homelab-diagram", Title = "Homelab Diagram", Version = settings.Version };
                o.ServerInstructions = McpTools.Instructions;
            })
            .WithHttpTransport(o => o.Stateless = true)
            // the list needs no tab: it is the contract in Core
            .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. McpTools.All.Select(ToSdk)] }))
            .WithCallToolHandler(async (ctx, ct) =>
            {
                var name = ctx.Params!.Name;
                if (McpTools.Find(name) is null)
                    throw new McpProtocolException($"Unknown tool: '{name}'", McpErrorCode.InvalidParams);
                var args = new JsonObject();
                foreach (var (k, v) in ctx.Params.Arguments ?? new Dictionary<string, JsonElement>())
                    args[k] = JsonNode.Parse(v.GetRawText());
                var client = ctx.Server.ClientInfo is { } ci ? $"{ci.Name} {ci.Version}".Trim() : null;
                var relay = ctx.Services!.GetRequiredService<McpRelay>();
                var answer = await relay.CallAsync(name, args, client, EditorUrl(settings, ctx.Services!), ct);
                return ToSdk(answer);
            });
        return services;
    }

    /// <summary>The guard, <see cref="Wire.McpPath"/> and <see cref="Wire.SocketPath"/> (when MCP is on).</summary>
    public static void MapHomelabMcp(this WebApplication app, McpSettings settings)
    {
        app.UseMcpGuard(settings);
        if (!settings.Enabled) return;
        app.MapMcp(Wire.McpPath);
        app.Map(Wire.SocketPath, async (HttpContext ctx, McpRelay relay) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await relay.RunSocketAsync(ws, ctx.RequestAborted);
        });
    }

    /// <summary>
    /// In front of <see cref="Wire.McpPath"/>, <see cref="Wire.SocketPath"/>, <see cref="ExportApi.Path"/> and <c>/ws/lifetime</c>:
    /// <list type="bullet">
    /// <item>Local mode: the Host must be 127.0.0.1, localhost or [::1] with our port, so a page on another name that resolves to
    /// 127.0.0.1 (DNS rebinding) gets 403.</item>
    /// <item>MCP off (hosted without a token): 404 for both MCP paths.</item>
    /// <item><see cref="ExportApi.Path"/>: a browser's Origin from another site gets 403 (scripts send none).</item>
    /// <item><see cref="Wire.McpPath"/>: a browser's Origin from another site gets 403 (MCP clients send none); hosted: the
    /// Bearer token or 401.</item>
    /// <item><see cref="Wire.SocketPath"/>: only from the editor page itself (its Origin). Hosted, a program can fake that
    /// header, so the tab proves the token in its first message (<see cref="McpRelay.TabToken"/>); then the tab's Allow click
    /// is what lets calls through.</item>
    /// </list>
    /// No CORS anywhere: a page elsewhere can't read an answer.
    /// </summary>
    public static void UseMcpGuard(this IApplicationBuilder app, McpSettings settings) => app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        var mcp = path.StartsWithSegments(Wire.McpPath);
        var socket = path.StartsWithSegments(Wire.SocketPath);
        var export = path.StartsWithSegments(ExportApi.Path);
        if (!mcp && !socket && !export && !path.StartsWithSegments("/ws/lifetime"))
        {
            await next();
            return;
        }
        if (!settings.Hosted && !LoopbackHost(ctx.Request.Host, settings.Port ?? ctx.Connection.LocalPort))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if ((mcp || socket) && !settings.Enabled)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var origin = ctx.Request.Headers.Origin.ToString();
        if (((mcp || export) && origin.Length > 0 && !SameOrigin(ctx.Request, origin)) || (socket && !SameOrigin(ctx.Request, origin)))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (mcp && settings.Token is { } token && !BearerIs(ctx.Request, token))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            return;
        }
        await next();
    });

    private static readonly HashSet<string> Loopback = new(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost", "[::1]" };

    /// <summary>A loopback name, with our port when it is known (<paramref name="port"/> 0: any).</summary>
    internal static bool LoopbackHost(HostString host, int port) =>
        host.HasValue && Loopback.Contains(host.Host) && (port <= 0 || host.Port == port);

    /// <summary>
    /// The Origin names the host the request was sent to (the Host header, or X-Forwarded-Host behind a proxy that rewrites
    /// it); the scheme is not compared, so a proxy that ends TLS (Origin https, request http) still matches. A browser can't
    /// fake either header, which is what this is about; "null" and a missing Origin don't match.
    /// </summary>
    internal static bool SameOrigin(HttpRequest request, string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || o.Scheme is not ("http" or "https")) return false;
        // Uri.Host keeps an IPv6 address in brackets, as the Host header has it
        bool Matches(string? host) => host is { Length: > 0 } && HostString.FromUriComponent(host) is var h
            && string.Equals(h.Host, o.Host, StringComparison.OrdinalIgnoreCase) && (h.Port ?? o.Port) == o.Port;
        return Matches(request.Host.Value) || Matches(request.Headers["X-Forwarded-Host"].ToString().Split(',')[0].Trim());
    }

    private static bool BearerIs(HttpRequest request, string token)
    {
        var header = request.Headers.Authorization.ToString();
        const string Scheme = "Bearer ";
        return header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) && McpSettings.TokenMatches(header[Scheme.Length..].Trim(), token);
    }

    /// <summary>Where the user opens the editor: local mode's address, else the address this request came to.</summary>
    private static string EditorUrl(McpSettings settings, IServiceProvider services)
    {
        if (settings.LocalUrl is { } url) return url;
        var req = services.GetService<IHttpContextAccessor>()?.HttpContext?.Request;
        return req is null ? "the editor" : $"{req.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? req.Scheme}://{req.Host}/";
    }

    /// <summary>A tool of the contract as the SDK lists it (also the stdio bridge's list).</summary>
    internal static Tool ToSdk(McpTool t) => new()
    {
        Name = t.Name,
        Title = t.Title,
        Description = t.Description,
        InputSchema = JsonDocument.Parse(t.Schema).RootElement.Clone(),
        Annotations = new ToolAnnotations
        {
            Title = t.Title,
            ReadOnlyHint = t.ReadOnly,
            DestructiveHint = t.ReadOnly ? null : t.Destructive,
            IdempotentHint = t.Idempotent,
            OpenWorldHint = false,
        },
    };

    private static CallToolResult ToSdk(WireMessage answer) => answer switch
    {
        WireResult r => new CallToolResult
        {
            IsError = r.IsError,
            Content = [.. r.Content.Select(c => c.Type == "image" && c.Data is { } data
                ? (ContentBlock)ImageContentBlock.FromBytes(Convert.FromBase64String(data), c.MimeType ?? "image/png")
                : new TextContentBlock { Text = c.Text ?? "" })],
        },
        WireError e => new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = e.Message }] },
        _ => new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "The editor tab sent an answer this server doesn't know." }] },
    };
}
