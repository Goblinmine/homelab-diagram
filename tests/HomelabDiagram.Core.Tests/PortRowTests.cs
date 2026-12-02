using System.Globalization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Text;

namespace HomelabDiagram.Core.Tests;

/// <summary>The names under the jacks of a port row: they never run into each other, and a name cut short is whole in the tooltip.</summary>
public class PortRowTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private sealed record Label(double Left, double Right, string Text, string? Title);

    private static IEnumerable<SvgEl> All(SvgEl e) => [e, .. (e.Children ?? []).SelectMany(All)];

    private static string? Attr(SvgEl e, string name) => e.Attrs.FirstOrDefault(a => a.Key == name).Value;

    /// <summary>The name under each jack of a card, in the row's order.</summary>
    private static List<Label> Labels(Project p, string id)
    {
        var card = NodeRenderer.Render(new RenderContext(p), p.Find(id)!).Element;
        return [.. All(card).Where(e => e.Tag == "g" && Attr(e, "class") == "jack").Select(jack =>
        {
            var text = jack.Children!.Last(c => c.Tag == "text" && Attr(c, "font-size") == "10.5");
            var cx = double.Parse(Attr(text, "x")!, CultureInfo.InvariantCulture);
            var w = TextMetrics.Width(text.Text, 10.5, 500);
            return new Label(cx - w / 2, cx + w / 2, text.Text!, jack.Children!.FirstOrDefault(c => c.Tag == "title")?.Text);
        })];
    }

    private static void NoneOverlap(List<Label> labels)
    {
        for (var i = 1; i < labels.Count; i++)
            Assert.True(labels[i - 1].Right <= labels[i].Left,
                $"“{labels[i - 1].Text}” ends at {labels[i - 1].Right:0.#}, after “{labels[i].Text}” starts at {labels[i].Left:0.#}");
    }

    /// <summary>A switch with a port row, and a device with a long name on each given port (null: the port stays free).</summary>
    private static Project Switch(params string?[] names)
    {
        var p = new Project { Meta = new Meta { Title = "Test" } };
        p = p.Run(new AddNode
        {
            Node = new DeviceNode
            {
                Id = "sw",
                Role = "switch",
                Name = "Switch",
                ShowPortRow = true,
                X = 0,
                Y = 0,
                Ports = [.. names.Select((_, i) => new Port { Id = $"p{i + 1}", Label = $"{i + 1}" })],
            },
        });
        for (var i = 0; i < names.Length; i++)
        {
            if (names[i] is not { } name) continue;
            p = p.Run(
                new AddNode { Node = new DeviceNode { Id = $"d{i}", Name = name, X = i * 300, Y = 400, Ports = [new Port { Id = "eth0" }] } },
                new Connect { Link = new Link { Id = $"c{i}", A = new("sw", $"p{i + 1}"), B = new($"d{i}", "eth0") } });
        }
        return p;
    }

    [Fact]
    public void No_two_port_names_overlap_in_the_example_lab()
    {
        var p = Example();
        var rows = p.Nodes.OfType<DeviceNode>().Where(n => n.ShowPortRow && n.Ports.Count > 1).ToList();
        Assert.NotEmpty(rows);
        foreach (var n in rows) NoneOverlap(Labels(p, n.Id));
    }

    [Fact]
    public void Long_names_on_neighbouring_ports_are_cut_short_and_whole_in_the_tooltip()
    {
        string[] names = ["Maple Gateway", "Studio Wi-Fi Access Point", "Automation Hub", "Living Room TV",
            "Office Printer Laser", "Garage Door Controller", "Backup NAS Synology", "Kitchen Display"];
        var labels = Labels(Switch(names), "sw");
        Assert.Equal(8, labels.Count);
        NoneOverlap(labels);
        for (var i = 0; i < names.Length; i++)
        {
            if (labels[i].Text == names[i]) continue;
            Assert.EndsWith("…", labels[i].Text);
            Assert.Equal($"{i + 1}: {names[i]}", labels[i].Title);
        }
        Assert.Contains(labels, l => l.Title is not null);
    }

    [Fact]
    public void A_long_name_between_free_ports_uses_their_room()
    {
        const string name = "Studio Wi-Fi";
        var between = Labels(Switch(null, name, null), "sw");
        NoneOverlap(between);
        Assert.Equal(name, between[1].Text);
        Assert.Null(between[1].Title);
        // beside another long name it gets only its share of the row
        var crowded = Labels(Switch("Maple Gateway", name, "Automation Hub"), "sw");
        NoneOverlap(crowded);
        Assert.EndsWith("…", crowded[1].Text);
    }
}
