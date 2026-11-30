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

    [Theory]
    [InlineData("pfsense")]   // a firewall / router with Wi-Fi built in (port row)
    [InlineData("ont")]       // an ISP box
    [InlineData("nas")]       // anything else
    public void Any_device_draws_its_ssids_like_an_access_point(string id)
    {
        var p = Example();
        var dev = p.Find<DeviceNode>(id)!;
        var wifi = p with
        {
            Nodes = p.Nodes.Replace(dev, dev with
            {
                Ssids = [new Ssid { Name = "SecretNet", RedactedName = "Home Wi-Fi", Vlan = "20" }, new Ssid { Name = "Visitors", Vlan = "50" }],
            }),
        };
        var open = SvgExporter.Export(wifi, new ExportOptions { Redacted = false });
        Assert.Contains("SSIDs", open);
        Assert.Contains("SecretNet", open);
        Assert.Contains("VLAN 50 · GUEST", open);
        var redacted = SvgExporter.Export(wifi, new ExportOptions { Redacted = true });
        Assert.DoesNotContain("SecretNet", redacted);
        Assert.DoesNotContain("Visitors", redacted);
        Assert.Contains("Home Wi-Fi", redacted);
        // the card grows by the list (two rows), as on an access point
        double Height(Project q) => new LayoutCache().Build(q, new HomelabDiagram.Core.Rendering.RenderOptions()).Nodes[id].Height;
        Assert.Equal(Height(p) + 20 + 2 * 17 + 8, Height(wifi), 3);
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
