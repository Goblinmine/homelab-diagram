// ============================================================================================================================
// WP1 SPIKE, replaced by WP3 (Server/Mcp/McpEndpoint.cs + McpRelay.cs). Off unless HOMELAB_MCP_SPIKE=1.
// It proves the parts the real endpoint builds on: ModelContextProtocol.AspNetCore on net11 (also single-file), tools/list from
// McpTools.All with our own JSON schemas (low-level handlers, no attribute discovery), tools/call answering text and image
// content, a WireResult going through the wire's JSON on the way, a Bearer token and an Origin check in front of /mcp.
// Instead of relaying to an editor tab it runs the Core tools on the small example lab held here, and `render` answers a
// generated test image (the real one is the tab's PNG of Core's SVG).
// ============================================================================================================================
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Core.Model;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace HomelabDiagram.Server.Mcp;

internal static class McpSpike
{
    public static bool Enabled => Environment.GetEnvironmentVariable("HOMELAB_MCP_SPIKE") == "1";

    private static string? Token => Environment.GetEnvironmentVariable("HOMELAB_MCP_TOKEN") is { Length: >= 16 } t ? t : null;

    public static void AddMcpSpike(this IServiceCollection services, string version)
    {
        using var s = typeof(HomelabDiagram.App.Services.ProjectFiles).Assembly.GetManifestResourceStream(HomelabDiagram.App.Services.ProjectFiles.SmallLab)!;
        var project = ProjectJson.Deserialize(new StreamReader(s).ReadToEnd());
        var calls = 0;

        services.AddMcpServer(o =>
            {
                o.ServerInfo = new Implementation { Name = "homelab-diagram", Title = "Homelab Diagram", Version = version };
                o.ServerInstructions = McpTools.Instructions;
            })
            .WithHttpTransport(o => o.Stateless = true)
            .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. McpTools.All.Select(ToSdk)] }))
            .WithCallToolHandler(async (ctx, ct) =>
            {
                var name = ctx.Params!.Name;
                if (McpTools.Find(name) is null)
                    throw new McpProtocolException($"Unknown tool: '{name}'", McpErrorCode.InvalidParams);
                var args = new JsonObject();
                foreach (var (k, v) in ctx.Params.Arguments ?? new Dictionary<string, JsonElement>())
                    args[k] = JsonNode.Parse(v.GetRawText());
                var callId = $"c{Interlocked.Increment(ref calls)}";

                // spike only: a slow call, to see how a client's cancel or timeout reaches the handler
                if (args["_spike_sleep_ms"] is JsonValue sleep && sleep.TryGetValue<int>(out var ms))
                {
                    try { await Task.Delay(ms, ct); }
                    catch (OperationCanceledException)
                    {
                        Console.WriteLine($"[mcp-spike] {callId} {name}: cancelled after the client gave up");
                        throw;
                    }
                }

                WireResult result;
                if (name == "render")
                    result = Wire.Result(callId, "Spike: a generated test image, not the diagram.", png: Convert.ToBase64String(TestPng()));
                else
                {
                    var outcome = McpTools.Run(name, args, new ToolContext(project) { FileName = "small-lab.homelab.json" });
                    result = Wire.Result(callId, outcome.Error ?? outcome.Text, outcome.IsError);
                }
                if (name == "get_problems")   // spike only: what the server knows about the client per request
                    result = Wire.Result(callId, $"client: {ctx.Server.ClientInfo?.Name} {ctx.Server.ClientInfo?.Version}; protocol: {ctx.Server.NegotiatedProtocolVersion}");
                // as the relay will get it from the tab: through the wire's JSON
                return ToSdk((WireResult)Wire.Read(Wire.Write(result))!);
            });
    }

    public static void MapMcpSpike(this WebApplication app)
    {
        // in front of MapMcp: a plain middleware sees every /mcp request before the SDK does
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments(Wire.McpPath))
            {
                // browsers send an Origin, MCP clients don't: a page elsewhere must not drive the editor
                if (ctx.Request.Headers.Origin is [{ } origin] && origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}")
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (Token is { } token && ctx.Request.Headers.Authorization.ToString() != $"Bearer {token}")
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    ctx.Response.Headers.WWWAuthenticate = "Bearer";
                    return;
                }
            }
            await next();
        });
        app.MapMcp(Wire.McpPath);
    }

    private static Tool ToSdk(McpTool t) => new()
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

    private static CallToolResult ToSdk(WireResult r) => new()
    {
        IsError = r.IsError,
        Content = [.. r.Content.Select(c => c.Type == "image"
            ? (ContentBlock)ImageContentBlock.FromBytes(Convert.FromBase64String(c.Data!), c.MimeType!)
            : new TextContentBlock { Text = c.Text ?? "" })],
    };

    /// <summary>A 320 × 160 PNG: the dark theme's background with three bars in the network colours of the examples.</summary>
    private static byte[] TestPng(int w = 320, int h = 160)
    {
        var colors = new[] { (0x58, 0xa6, 0xff), (0xf0, 0x88, 0x3e), (0x39, 0xc5, 0xcf) };
        var raw = new byte[h * (1 + w * 3)];
        for (var y = 0; y < h; y++)
        {
            var row = y * (1 + w * 3);   // filter byte 0, then RGB
            for (var x = 0; x < w; x++)
            {
                var bar = y >= 30 && y < 130 && x % 100 >= 20 && x % 100 < 80 ? colors[x / 100 % 3] : (0x0b, 0x0f, 0x15);
                (raw[row + 1 + x * 3], raw[row + 2 + x * 3], raw[row + 3 + x * 3]) = ((byte)bar.Item1, (byte)bar.Item2, (byte)bar.Item3);
            }
        }
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0d, 0x0a, 0x1a, 0x0a]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        (ihdr[8], ihdr[9]) = (8, 2);   // 8 bits, truecolour
        Chunk(png, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
            Chunk(png, "IDAT", z.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> n = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
        s.Write(n);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(n, Crc32(typed));
        s.Write(n);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xffffffffu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
