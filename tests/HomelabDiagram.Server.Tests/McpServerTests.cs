using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Server.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace HomelabDiagram.Server.Tests;

/// <summary>MCP on the server: the guard in front of /mcp and the sockets, the token, and a call relayed to a tab.</summary>
public class McpServerTests
{
    private const string Local = "http://127.0.0.1:4802/";
    private const string Token = "0123456789abcdef-test";

    /// <summary>The MCP part of the server alone, with the given mode (Program decides it from its arguments).</summary>
    private static async Task<WebApplication> StartAsync(McpSettings settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHomelabMcp(settings);
        var app = builder.Build();
        app.UseWebSockets();
        app.MapHomelabMcp(settings);
        app.Map("/ws/lifetime", () => Results.Ok());   // stands in for Program's
        app.Map("/api/project", () => Results.Ok());   // stands in for Program's shared project endpoint
        await app.StartAsync();
        return app;
    }

    private static McpSettings LocalMode => new(false, null, Local, "test");

    private static HttpClient Client(WebApplication app, string baseUrl = Local)
    {
        var http = app.GetTestClient();
        http.BaseAddress = new Uri(baseUrl);
        return http;
    }

    private static HttpRequestMessage Rpc(string method, object? args = null, string? origin = null, string? bearer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, Wire.McpPath)
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = args ?? new { } }),
        };
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        req.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        if (origin is not null) req.Headers.Add("Origin", origin);
        if (bearer is not null) req.Headers.Authorization = new("Bearer", bearer);
        return req;
    }

    private static HttpRequestMessage Get(string path, string? origin = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (origin is not null) req.Headers.Add("Origin", origin);
        return req;
    }

    [Fact]
    public async Task The_editor_learns_from_the_config_that_mcp_is_on()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var http = factory.WithWebHostBuilder(b => b.UseSetting("urls", "http://127.0.0.1:0")).CreateClient();
        Assert.Contains("\"mcp\":true", await http.GetStringAsync("/api/config"));
    }

    [Fact]
    public async Task Local_mode_lists_the_tools_without_a_tab_and_says_where_to_open_one_for_a_call()
    {
        await using var app = await StartAsync(LocalMode);
        var http = Client(app);
        var list = await http.SendAsync(Rpc("tools/list"));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("list_templates", await list.Content.ReadAsStringAsync());

        var call = await http.SendAsync(Rpc("tools/call", new { name = "list_templates", arguments = new { } }));
        var text = await call.Content.ReadAsStringAsync();
        Assert.Contains("No editor tab is open. Open http://127.0.0.1:4802/ and try again.", text);
        Assert.Contains("\"isError\":true", text);
    }

    [Fact]
    public async Task Local_mode_refuses_other_host_names_and_pages_from_other_sites()
    {
        await using var app = await StartAsync(LocalMode);
        // DNS rebinding: a name of the attacker's that resolves to 127.0.0.1
        var rebound = Client(app, "http://evil.example:4802/");
        Assert.Equal(HttpStatusCode.Forbidden, (await rebound.SendAsync(Rpc("tools/list"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rebound.SendAsync(Get(Wire.SocketPath, "http://evil.example:4802"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rebound.SendAsync(Get("/ws/lifetime"))).StatusCode);
        // the right name on another port is someone else's
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(app, "http://127.0.0.1:9999/").SendAsync(Rpc("tools/list"))).StatusCode);

        var http = Client(app);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Rpc("tools/list", origin: "https://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(Rpc("tools/list", origin: "http://127.0.0.1:4802"))).StatusCode);
        // the tabs' socket only from the editor's own page
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Get(Wire.SocketPath))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(Get(Wire.SocketPath, "https://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(Get(Wire.SocketPath, "http://127.0.0.1:4802"))).StatusCode);   // not a WebSocket
    }

    [Fact]
    public async Task Hosted_mode_has_no_mcp_without_a_token()
    {
        await using var app = await StartAsync(new McpSettings(true, null, null, "test"));
        var http = Client(app, "http://diagram.example.com/");
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(Rpc("tools/list"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(Get(Wire.SocketPath, "http://diagram.example.com"))).StatusCode);
    }

    [Fact]
    public async Task Hosted_mode_wants_the_token_and_takes_any_host_name()
    {
        await using var app = await StartAsync(new McpSettings(true, Token, null, "test"));
        var http = Client(app, "http://diagram.example.com/");
        var none = await http.SendAsync(Rpc("tools/list"));
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal("Bearer", none.Headers.WwwAuthenticate.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(Rpc("tools/list", bearer: "0123456789abcdef-nope"))).StatusCode);
        var ok = await http.SendAsync(Rpc("tools/list", bearer: Token));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("list_templates", await ok.Content.ReadAsStringAsync());
        // behind a proxy that ends TLS: the page is https, the request http, the host the same
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(Get(Wire.SocketPath, "https://diagram.example.com"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/project")).StatusCode);
    }

    [Fact]
    public async Task A_call_goes_to_the_tab_and_its_answer_comes_back()
    {
        await using var app = await StartAsync(LocalMode);
        var sockets = app.GetTestServer().CreateWebSocketClient();
        sockets.ConfigureRequest = r => r.Headers.Origin = "http://127.0.0.1:4802";
        using var tab = await sockets.ConnectAsync(new Uri("ws://127.0.0.1:4802" + Wire.SocketPath), CancellationToken.None);
        await Send(tab, new WireHello { TabId = "t1", Allowed = true, Focused = true, Visible = true });
        Assert.IsType<WireWelcome>(await Receive(tab));

        var answered = Task.Run(async () =>
        {
            var call = Assert.IsType<WireCall>(await Receive(tab));
            Assert.Equal("find", call.Tool);
            Assert.Equal("nas", (string?)call.Args["query"]);
            await Send(tab, Wire.Result(call.CallId, "nas: device vault"));
        });
        var res = await Client(app).SendAsync(Rpc("tools/call", new { name = "find", arguments = new { query = "nas" } }));
        await answered;
        var text = await res.Content.ReadAsStringAsync();
        Assert.Contains("nas: device vault", text);
        Assert.DoesNotContain("\"isError\":true", text);
    }

    [Fact]
    public async Task Hosted_mode_lets_a_tab_in_only_with_the_token()
    {
        await using var app = await StartAsync(new McpSettings(true, Token, null, "test"));
        var sockets = app.GetTestServer().CreateWebSocketClient();
        // anything on the network can send the editor's Origin: that alone must not make it a tab
        sockets.ConfigureRequest = r => r.Headers.Origin = "http://diagram.example.com";
        var url = new Uri("ws://diagram.example.com" + Wire.SocketPath);
        foreach (var token in new[] { null, "0123456789abcdef-nope" })
        {
            using var fake = await sockets.ConnectAsync(url, CancellationToken.None);
            await Send(fake, new WireHello { TabId = "fake", Token = token, Allowed = true, Focused = true, Visible = true });
            Assert.Equal(WireError.Unauthorized, Assert.IsType<WireError>(await Receive(fake)).Code);
            Assert.Equal(WebSocketMessageType.Close, (await fake.ReceiveAsync(new byte[256], CancellationToken.None)).MessageType);
        }
        var http = Client(app, "http://diagram.example.com/");
        var call = await http.SendAsync(Rpc("tools/call", new { name = "find", arguments = new { query = "nas" } }, bearer: Token));
        Assert.Contains("No editor tab is connected", await call.Content.ReadAsStringAsync());

        using var tab = await sockets.ConnectAsync(url, CancellationToken.None);
        await Send(tab, new WireHello { TabId = "t1", Token = Token, Allowed = true, Focused = true, Visible = true });
        Assert.True(Assert.IsType<WireWelcome>(await Receive(tab)).Hosted);
    }

    private static async Task Send(WebSocket ws, WireMessage m) =>
        await ws.SendAsync(Encoding.UTF8.GetBytes(Wire.Write(m)), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<WireMessage?> Receive(WebSocket ws)
    {
        var buf = new byte[64 * 1024];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var r = await ws.ReceiveAsync(buf, timeout.Token);
        return Wire.Read(Encoding.UTF8.GetString(buf, 0, r.Count));
    }
}
