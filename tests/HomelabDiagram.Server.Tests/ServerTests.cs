using System.Net;
using System.Text;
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

    private const string PrivateLab = """
        {"schemaVersion":3,"meta":{"title":"Lab","domain":"private.example"},"vlans":[{"id":"lan","name":"LAN"}],"nodes":[
          {"kind":"device","id":"ap","role":"ap","name":"ap","vlan":"lan","host":"wifi","ssids":[{"name":"SecretWifi","redactedName":"Home","vlan":"lan"}],
           "fields":[{"name":"Serial","value":"SN-4711","show":true}]}]}
        """;

    private HttpClient Exporter(string? setting) => factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("urls", "http://127.0.0.1:0");
        if (setting is not null) b.UseSetting(ExportApi.Variable, setting);
    }).CreateClient();

    [Theory]
    [InlineData(null), InlineData(""), InlineData("false"), InlineData("0"), InlineData("ture")]
    public async Task The_server_takes_no_diagram_unless_the_export_api_was_turned_on(string? setting)
    {
        var r = await Exporter(setting).PostAsync("/api/export?format=svg", new StringContent(PrivateLab));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain("<svg", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_export_api_hides_private_details_unless_asked()
    {
        var http = Exporter("true");
        Task<HttpResponseMessage> Post(string query) => http.PostAsync("/api/export" + query, new StringContent(PrivateLab));
        async Task<string> Svg(string query)
        {
            var r = await Post(query);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return await r.Content.ReadAsStringAsync();
        }
        string[] secrets = ["private.example", "SecretWifi", "SN-4711"];
        var (redacted, real) = (await Svg("?format=svg"), await Svg("?format=svg&redacted=false"));
        Assert.All(secrets, s => Assert.DoesNotContain(s, redacted));
        Assert.All(secrets, s => Assert.Contains(s, real));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("?format=svg&redacted=nope")).StatusCode);

        var png = await Post("");
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
        Assert.Equal("\x89PNG", Encoding.Latin1.GetString(await png.Content.ReadAsByteArrayAsync(), 0, 4));

        var elsewhere = new HttpRequestMessage(HttpMethod.Post, "/api/export") { Content = new StringContent(PrivateLab), Headers = { { "Origin", "https://elsewhere.example" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(elsewhere)).StatusCode);
    }
}
