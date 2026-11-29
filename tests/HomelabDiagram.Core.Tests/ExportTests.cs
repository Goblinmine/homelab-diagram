using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class ExportTests
{
    private static Project Example() =>
        AutoPlace.Apply(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json"))));

    [Fact]
    public void Example_loads_and_every_node_gets_a_position()
    {
        var p = Example();
        Assert.All(p.TopLevel, n => { Assert.NotNull(n.X); Assert.NotNull(n.Y); });
        Assert.True(p.Cables.Count >= 10);
    }

    [Fact]
    public void Export_writes_svg_and_redacts()
    {
        var p = Example();
        var svg = SvgExporter.Export(p, new ExportOptions { Redacted = true });
        Assert.StartsWith("<svg", svg);
        Assert.DoesNotContain("example.com", svg);
        Assert.Contains("redacted.com", svg);
        var dir = Environment.GetEnvironmentVariable("HOMELAB_EXPORT_DIR");
        if (dir is not null)
        {
            File.WriteAllText(Path.Combine(dir, "example.svg"), svg);
            File.WriteAllText(Path.Combine(dir, "example-unredacted.svg"), SvgExporter.Export(p, new ExportOptions { Redacted = false }));
        }
        var open = SvgExporter.Export(p, new ExportOptions { Redacted = false });
        Assert.Contains("example.com", open);
    }

    [Fact]
    public void Redaction_hides_real_ssid_names()
    {
        var p = Example();
        var ap = p.Find<DeviceNode>("ap")!;
        p = p with { Nodes = p.Nodes.Replace(ap, ap with { Ssids = [new Ssid { Name = "SecretNet", Vlan = "10" }] }) };
        Assert.DoesNotContain("SecretNet", SvgExporter.Export(p, new ExportOptions { Redacted = true }));
        Assert.Contains("SecretNet", SvgExporter.Export(p, new ExportOptions { Redacted = false }));
    }
}
