using System.Net;
using HomelabDiagram.Core.Mcp;
using Microsoft.Extensions.Logging.Console;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace HomelabDiagram.Server.Mcp;

/// <summary>
/// <c>--mcp-stdio</c>: this executable as an MCP server on stdin/stdout for clients that only start programs (Claude Desktop),
/// relaying to the running editor's <see cref="Wire.McpPath"/>. <c>tools/list</c> is answered here from Core (no server
/// needed); each <c>tools/call</c> goes to the server, which hands it to the editor tab as for any HTTP client.
/// <para>
/// stdout carries MCP messages only: no banner, no browser, logging to stderr. It never starts the editor itself: it would open
/// a browser window the user didn't ask for, a server it started stops 10 s after its last tab closes, and its free-port
/// fallback could land on another port than <c>--url</c>. Without a server each call answers an error that says to start it.
/// </para>
/// </summary>
public static class StdioBridge
{
    /// <summary>The server's MCP address: <c>--url</c> (a bare "http://host:port/" gets "mcp"), else local mode's on
    /// <c>--port</c> or <paramref name="defaultPort"/>.</summary>
    public static Uri UrlFrom(string[] args, int defaultPort)
    {
        var i = Array.IndexOf(args, "--url");
        if (i >= 0 && i + 1 < args.Length && Uri.TryCreate(args[i + 1], UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
            return url.AbsolutePath is "/" or "" ? new Uri(url, Wire.McpPath.TrimStart('/')) : url;
        var p = Array.IndexOf(args, "--port");
        var port = p >= 0 && p + 1 < args.Length && int.TryParse(args[p + 1], out var n) ? n : defaultPort;
        return new Uri($"http://127.0.0.1:{port}{Wire.McpPath}");
    }

    /// <summary>
    /// How an MCP client starts this executable, before <c>--mcp-stdio</c>: its absolute path (the download's single file, or
    /// the build's app host), or dotnet and the dll when it runs as <c>dotnet HomelabDiagram.Server.dll</c>. Null when unknown.
    /// </summary>
    public static IReadOnlyList<string>? LaunchCommand()
    {
        if (Environment.ProcessPath is not { Length: > 0 } exe) return null;
        if (!Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return [exe];
        var dll = Path.Combine(AppContext.BaseDirectory, "HomelabDiagram.Server.dll");
        return File.Exists(dll) ? [exe, dll] : null;
    }

    /// <summary>Serves MCP on stdin/stdout until the client closes stdin. Returns the exit code.</summary>
    /// <param name="token">The server's token (<c>HOMELAB_MCP_TOKEN</c>), sent as <c>Authorization: Bearer</c>; null: none.</param>
    public static async Task<int> RunAsync(Uri url, string? token, string version)
    {
        using var logs = LoggerFactory.Create(b => b
            .SetMinimumLevel(LogLevel.Warning)
            // the SDK's client logs an unreachable server with a stack trace; the bridge says it in one line instead
            .AddFilter("ModelContextProtocol.Client", LogLevel.Critical)
            .AddSimpleConsole(o => o.ColorBehavior = LoggerColorBehavior.Disabled)
            .Services.Configure<ConsoleLoggerOptions>(o => o.LogToStandardErrorThreshold = LogLevel.Trace));
        var log = logs.CreateLogger("HomelabDiagram.StdioBridge");
        await using var relay = new Upstream(url, token, logs, log);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "homelab-diagram", Title = "Homelab Diagram", Version = version },
            ServerInstructions = McpTools.Instructions,
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. McpTools.All.Select(McpEndpoint.ToSdk)] }),
                CallToolHandler = (ctx, ct) =>
                {
                    var name = ctx.Params!.Name;
                    if (McpTools.Find(name) is null)
                        throw new McpProtocolException($"Unknown tool: '{name}'", McpErrorCode.InvalidParams);
                    return relay.CallAsync(ctx.Params, ctx.Server.ClientInfo, ct);
                },
            },
        };
        try
        {
            var transport = new StdioServerTransport(options, logs);
            await using var server = McpServer.Create(transport, options, logs);
            await server.RunAsync();
            return 0;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "The MCP bridge stopped");
            return 1;
        }
    }

    /// <summary>The running server's MCP, as a client: connected on the first call, again after it was unreachable.</summary>
    private sealed class Upstream(Uri url, string? token, ILoggerFactory logs, ILogger log) : IAsyncDisposable
    {
        private readonly SemaphoreSlim _lock = new(1, 1);
        // the server bounds each call (the user's Allow, then the tab's answer); this only ends a call to a server that hangs
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
        private McpClient? _client;

        private string Editor => url.GetLeftPart(UriPartial.Authority) + "/";

        public async ValueTask<CallToolResult> CallAsync(CallToolRequestParams call, Implementation? caller, CancellationToken ct)
        {
            try
            {
                var client = await ClientAsync(caller, ct);
                return await client.CallToolAsync(new CallToolRequestParams { Name = call.Name, Arguments = call.Arguments }, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && Unreachable(e) is { } why)
            {
                log.LogWarning("{Tool}: {Error} ({Reason})", call.Name, why, e.GetBaseException().Message);
                await DropAsync();
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = why }] };
            }
        }

        private async Task<McpClient> ClientAsync(Implementation? caller, CancellationToken ct)
        {
            await _lock.WaitAsync(ct);
            try
            {
                if (_client is not null) return _client;
                var transport = new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = url,
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = token is null ? null : new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
                }, _http, logs, ownsHttpClient: false);
                // the server's consent dialog names the program the user talks to (Claude Desktop), not this bridge
                var options = new McpClientOptions { ClientInfo = caller is null ? null : new Implementation { Name = caller.Name, Version = caller.Version } };
                return _client = await McpClient.CreateAsync(transport, options, logs, ct);
            }
            finally
            {
                _lock.Release();
            }
        }

        private async Task DropAsync()
        {
            await _lock.WaitAsync();
            try
            {
                if (_client is not null) await _client.DisposeAsync();
                _client = null;
            }
            catch (Exception) { /* it is gone either way */ }
            finally
            {
                _lock.Release();
            }
        }

        /// <summary>What the model is told when the server can't be reached or refuses the bridge; null for other errors.</summary>
        private string? Unreachable(Exception e)
        {
            for (var x = e; x is not null; x = x.InnerException)
            {
                if (x is HttpRequestException { StatusCode: { } status })
                    return status switch
                    {
                        HttpStatusCode.Unauthorized => $"The Homelab Diagram server at {Editor} wants its MCP token. Ask the user to set HOMELAB_MCP_TOKEN to the server's token in this MCP server's env (claude_desktop_config.json), then restart the assistant app.",
                        HttpStatusCode.Forbidden => $"The Homelab Diagram server at {Editor} refused the connection. Ask the user to check the --url in this MCP server's arguments: it must be the address the editor runs at (http://127.0.0.1:4780/mcp locally).",
                        HttpStatusCode.NotFound => $"There is no MCP at {url}. Ask the user to check the --url in this MCP server's arguments; a hosted server offers MCP only when HOMELAB_MCP_TOKEN is set there.",
                        _ => $"The Homelab Diagram server at {Editor} answered {(int)status} {status}. Try again in a moment.",
                    };
                if (x is TaskCanceledException or TimeoutException)
                    return $"The Homelab Diagram server at {Editor} didn't answer. Ask the user whether the editor is still running, then try again.";
                if (x is HttpRequestException or System.Net.Sockets.SocketException)
                    return $"Start Homelab Diagram first: it isn't running at {Editor}. Ask the user to start it (HomelabDiagram.Server, or the start script in their download) and keep the editor tab open, then try again.";
            }
            return null;
        }

        public async ValueTask DisposeAsync()
        {
            if (_client is not null) await _client.DisposeAsync();
            _http.Dispose();
            _lock.Dispose();
        }
    }
}
