using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class LocalDomainTests
{
    [Theory]
    [InlineData(null, "nas", "nas.internal")]
    [InlineData(null, "nas.internal", "nas.internal")]
    [InlineData(" .lan ", "nas", "nas.lan")]
    [InlineData("lan", "nas.LAN", "nas.LAN")]
    [InlineData("lan", "vlan", "vlan.lan")]
    [InlineData(".", "nas", "nas.internal")]
    public void Local_names_get_the_local_domain_once(string? domain, string name, string expected) =>
        Assert.Equal(expected, new Meta { LocalDomain = domain }.LocalName(name));

    /// <summary>A subdomain of the real domain must not leak into redacted cards and legends.</summary>
    [Fact]
    public void Redacted_output_hides_the_real_domain_in_a_local_name()
    {
        var p = new Project { Meta = new Meta { Domain = "smith.net", LocalDomain = "home.smith.net" } };
        p = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        string? Shown(bool redacted) => new RenderContext(p, new RenderOptions { Redacted = redacted }).Hostname(null, "nas").Text;
        Assert.Equal("nas.home.smith.net", Shown(false));
        Assert.Equal("nas.home.redacted.com", Shown(true));
    }
}
