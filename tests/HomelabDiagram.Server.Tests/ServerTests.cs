using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomelabDiagram.Server.Tests;

public class ServerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Ping_and_config_answer()
    {
        var http = factory.WithWebHostBuilder(b => b.UseSetting("urls", "http://127.0.0.1:0")).CreateClient();
        var ping = await http.GetStringAsync("/api/ping");
        Assert.Contains("homelab-diagram", ping);
        var cfg = await http.GetStringAsync("/api/config");
        Assert.Contains("\"mode\":\"local\"", cfg);
    }

    [Fact]
    public async Task Lifetime_endpoint_rejects_plain_http()
    {
        var http = factory.WithWebHostBuilder(b => b.UseSetting("urls", "http://127.0.0.1:0")).CreateClient();
        var r = await http.GetAsync("/ws/lifetime");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
