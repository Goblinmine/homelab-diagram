using System.Text.Json;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class OpenFileTests
{
    [Fact]
    public void Json_that_is_not_a_project_is_refused()
    {
        const string other = """{"title": "Some list", "devices": [{"id": "r1", "name": "Router"}]}""";
        Assert.False(ProjectJson.LooksLikeProject(other));
        Assert.False(ProjectJson.LooksLikeProject("[1, 2]"));
        Assert.False(ProjectJson.LooksLikeProject("{}"));
        Assert.Contains("not a homelab-diagram project", Assert.ThrowsAny<JsonException>(() => ProjectJson.Deserialize(other)).Message);
        Assert.True(ProjectJson.LooksLikeProject("""{"meta": {"title": "Old"}}"""));
        Assert.True(ProjectJson.LooksLikeProject("""{"nodes": [], """)); // broken: Deserialize says where
        Assert.True(ProjectJson.LooksLikeProject(File.ReadAllText(Repo.Path_("examples", "example.homelab.json"))));
    }
}

public class ShortDomainRedactionTests
{
    private static string Sub(string domain, string text) =>
        new RenderContext(new Project { Meta = new Meta { Domain = domain } }, new RenderOptions { Redacted = true }).Sub(text);

    [Theory]
    [InlineData("lan", "VLAN 10 · Planet · LAN", "VLAN 10 · Planet · LAN")]
    [InlineData("lan", "nas.lan and *.lan.", "nas.redacted.com and *.redacted.com.")]
    [InlineData("lan", "nas.lan.example", "nas.lan.example")]
    [InlineData("example.com", "www.example.com, example.com", "www.redacted.com, redacted.com")]
    [InlineData("example.com", "notexample.com · example.com.au · example.community", "notexample.com · example.com.au · example.community")]
    [InlineData("Example.COM", "git.example.com", "git.redacted.com")]
    public void Only_whole_host_name_labels_are_replaced(string domain, string text, string expected) =>
        Assert.Equal(expected, Sub(domain, text));

    [Fact]
    public void A_short_domain_leaves_the_rest_of_an_export_alone()
    {
        var p = LegacyInventory.Import("""
            meta: {title: "Flat", domain: "lan"}
            vlans:
              - {key: "10", tag: "LAN", name: LAN, subnet: "192.168.9.0/24", note: "single subnet · plan B"}
            devices:
              pc: {name: "Planet", type: "workstation", ip: "192.168.9.5", os: "Linux", internal: "planet"}
            """).Project;
        var svg = SvgExporter.Export(AutoPlace.Apply(p), new ExportOptions { Redacted = true });
        Assert.Contains("Planet", svg);
        Assert.Contains("plan B", svg);
        Assert.DoesNotContain("Predacted", svg);
        Assert.DoesNotContain("Vredacted", svg);
    }

    [Fact]
    public void A_redacted_export_hides_ssid_names_and_the_domain_in_link_labels()
    {
        var p = LegacyInventory.Import("""
            meta: {title: "Flat", domain: "home.example"}
            vlans:
              - {key: lan, name: LAN, subnet: "192.168.9.0/24"}
            internet: {}
            router: {name: "edge", type: "router · Wi-Fi", ip: "192.168.9.1"}
            ssids:
              - {name: "Smith Family", redacted: "Home", ap: "edge"}
            hosts:
              - {name: "lap", type: "laptop", ip: "192.168.9.40", link: {kind: wifi, ssid: "Smith Family"}}
              - {name: "web", type: "server", ip: "192.168.9.10", apps: [{name: "Proxy"}]}
            port_forwards:
              - {port: "443", proto: "TCP", to: "Proxy", what: "sites"}
            """).Project;
        p = p with { Links = [.. p.Links.Select(l => l.Kind == LinkKind.Flow ? l with { Label = "cloud.home.example" } : l)] };
        var placed = AutoPlace.Apply(p);
        Assert.Contains("Smith Family", SvgExporter.Export(placed, new ExportOptions { Redacted = false }));
        var svg = SvgExporter.Export(placed, new ExportOptions { Redacted = true });
        Assert.DoesNotContain("Smith Family", svg);
        Assert.DoesNotContain("home.example", svg);
        Assert.Contains("cloud.redacted.com", svg);
    }
}
