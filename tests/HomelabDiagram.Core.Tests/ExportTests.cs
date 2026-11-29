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

public class LegendTests
{
    [Fact]
    public void Automatic_legend_lists_only_used_rows_and_speeds()
    {
        var p = TestData.Small();   // c1 1G access, c2 10G trunk, a public host
        var info = HomelabDiagram.Core.Rendering.LegendInfo.Of(p);
        Assert.Contains("trunk", info.Used);
        Assert.Contains("access", info.Used);
        Assert.DoesNotContain("console", info.Used);
        Assert.Equal(["10G", "1G"], info.Speeds);
    }

    [Fact]
    public void Manual_rows_and_own_texts_are_drawn()
    {
        var p = TestData.Small().Run(new HomelabDiagram.Core.Commands.AddNode
        {
            Node = new LegendNode
            {
                Id = "lg",
                X = 0,
                Y = 0,
                Rows = ["console"],
                Labels = System.Collections.Immutable.ImmutableDictionary<string, string>.Empty.Add("console", "KVM cable"),
            }
        });
        var svg = SvgExporter.Export(p);
        Assert.Contains("KVM cable", svg);
        Assert.DoesNotContain("802.1Q trunk", svg);
    }
}
