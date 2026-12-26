using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

public class PublicHostTests
{
    private static readonly Meta Two = new() { Domain = "example.com", OtherDomains = ["other.net"] };

    [Theory]
    [InlineData("photos", null)]
    [InlineData("photos.home", null)]   // short, as in files from before full names
    [InlineData("photos.example.com", "photos.example.com")]
    [InlineData("photos.other.net", "photos.other.net")]
    [InlineData("test.domain1.des1.", "test.domain1.des1")]
    [InlineData("notexample.com", null)]
    [InlineData(".", null)]
    public void Knows_full_names(string host, string? full) => Assert.Equal(full, PublicHost.FullName(Two, host));

    [Theory]
    [InlineData("photos", null, "photos")]
    [InlineData("photos.example.com", null, "photos")]
    [InlineData("example.com", null, "example.com.")]
    [InlineData("photos.other.net", null, "photos.other.net.")]
    [InlineData("test.domain1.des1", null, "test.domain1.des1.")]
    [InlineData("pics.home", "photos.home", "pics.home")]
    [InlineData("pics.home.", "photos.home", "pics.home.")]
    [InlineData(" ", "photos", null)]
    public void Stores_what_was_typed(string typed, string? before, string? stored) => Assert.Equal(stored, PublicHost.Store(Two, typed, before));

    [Fact]
    public void Redacted_output_hides_every_domain_and_full_name()
    {
        var p = new Project
        {
            Meta = Two,
            Nodes = [new DeviceNode { Id = "a", Name = "a", Host = "smith.dyndns.org." }],
        };
        p = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        var shown = new RenderContext(p, new RenderOptions { Redacted = false });
        var red = new RenderContext(p, new RenderOptions { Redacted = true });
        Assert.Equal("smith.dyndns.org", shown.Fqdn("smith.dyndns.org."));
        Assert.Equal("redacted.com", red.Fqdn("smith.dyndns.org."));
        Assert.Equal("photos.redacted.com", red.Fqdn("photos.other.net."));
        Assert.Equal("to redacted.com and x.redacted.com", red.Sub("to smith.dyndns.org and x.other.net"));
        // the inventory's export goes through the same redaction
        Assert.Contains(Inventory.Rows(p), r => r.Hostname == "smith.dyndns.org");
    }
}
