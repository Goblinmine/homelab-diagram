using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>What a card remembers of its type (template, hidden sections, kind of place): only once a type is picked.</summary>
public class TemplateTypeTests
{
    private static readonly string[] NewKeys = ["template", "hide", "place"];

    private static IEnumerable<string> NewKeysIn(string json) =>
        (JsonNode.Parse(json)!["nodes"] as JsonArray ?? []).OfType<JsonObject>()
        .SelectMany(n => NewKeys.Where(n.ContainsKey).Select(k => $"{n["id"]}.{k}"));

    [Theory]
    [InlineData("examples", "example.homelab.json")]
    [InlineData("examples", "small-lab.homelab.json")]
    [InlineData("tests/HomelabDiagram.Core.Tests/Data", "example.v3.homelab.json")]
    public void An_older_file_opens_and_saves_without_a_type_until_one_is_picked(string folder, string file)
    {
        var p = ProjectJson.Deserialize(File.ReadAllText(Repo.Path_([.. folder.Split('/'), file])));
        Assert.Empty(NewKeysIn(ProjectJson.Serialize(p)));
        // editing a card the way the panel does (only what changed) doesn't write them either
        var device = p.Nodes.OfType<DeviceNode>().First();
        var area = p.Nodes.OfType<AreaNode>().FirstOrDefault();
        p = p.Run(Edits.Node(device, device with { Name = "renamed", Os = "Debian 13" })!);
        if (area is not null) p = p.Run(Edits.Node(area, area with { Note = "upstairs" })!);
        Assert.Empty(NewKeysIn(ProjectJson.Serialize(p)));
    }

    [Fact]
    public void Picking_a_type_stores_template_and_hidden_sections_and_undo_restores_the_card()
    {
        var start = TestData.Small();
        var h = new History(start);
        Assert.True(h.Dispatch(new ApplyTemplate { Id = "pc", Template = "ups" }).Ok);
        var ups = h.Current.Find<DeviceNode>("pc")!;
        Assert.Equal(("ups", "ups", "UPS"), (ups.Template, ups.Role, ups.Type));
        Assert.Equal(["wifi", "hardware", "items"], ups.Hide);
        Assert.Contains("\"template\": \"ups\"", ProjectJson.Serialize(h.Current));
        // another type replaces both; one without hidden sections clears them
        Assert.True(h.Dispatch(new ApplyTemplate { Id = "pc", Template = "server" }).Ok);
        Assert.Equal(("server", null), (h.Current.Find<DeviceNode>("pc")!.Template, h.Current.Find<DeviceNode>("pc")!.Hide));
        h.Undo();
        h.Undo();
        Assert.Same(start, h.Current);
        Assert.Equal(ProjectJson.Serialize(start), ProjectJson.Serialize(h.Current));
    }

    [Fact]
    public void Picking_a_place_changes_its_kind_and_border_never_its_name_or_size()
    {
        var garage = (AreaNode)TemplateSet.BuiltIn.Find("rack")!.Create() with { Id = "garage", Name = "Garage", X = 0, Y = 0 };
        var start = TestData.Small().Run(new AddNode { Node = garage });
        var made = start.Find<AreaNode>("garage")!;
        Assert.Equal(("rack", false, "Rack"), (made.Place, made.Dashed, TemplateSet.BuiltIn.KindName(made)));

        var h = new History(start);
        Assert.True(h.Dispatch(new ApplyTemplate { Id = "garage", Template = "site" }).Ok);
        var site = h.Current.Find<AreaNode>("garage")!;
        Assert.Equal(("site", true, "Site"), (site.Place, site.Dashed, TemplateSet.BuiltIn.KindName(site)));
        Assert.Equal((made.Name, made.W, made.H, made.X, made.Y), (site.Name, site.W, site.H, site.X, site.Y));
        Assert.Equal("Garage (Site)", TemplateSet.BuiltIn.PlaceName(site));
        // a plain area picked on purpose stays one, whatever its name says
        Assert.True(h.Dispatch(new ApplyTemplate { Id = "garage", Template = "area" }).Ok);
        Assert.Equal(("other", "Area"), (h.Current.Find<AreaNode>("garage")!.Place, TemplateSet.BuiltIn.KindName(h.Current.Find("garage")!)));

        h.Undo();
        h.Undo();
        Assert.Same(start, h.Current);
    }

    [Fact]
    public void Both_imports_make_devices_that_remember_their_template()
    {
        var csv = """
            name,ip,kind
            core-sw,10.0.0.2,switch
            Printer office,10.0.0.60,printer
            """;
        var r = DeviceList.Plan(TestData.Small(), DeviceList.Parse(csv));
        var p = TestData.Small().Run(r.Command!);
        var sw = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "core-sw");
        Assert.Equal("switch", sw.Template);
        Assert.Equal(["wifi", "items"], sw.Hide);
        var printer = p.Nodes.OfType<DeviceNode>().Single(d => d.Name == "Printer office");
        Assert.Equal(("device", "printer"), (printer.Template, printer.Type));
        Assert.Equal("Printer", Inventory.OwnType(printer) is { } own ? Inventory.AsTypeName(own) : null);   // the inventory keeps its own type

        var legacy = LegacyInventory.Import(File.ReadAllText(Repo.Path_("tests", "HomelabDiagram.Core.Tests", "Data", "legacy-inventory.yaml"))).Project;
        Assert.All(legacy.Nodes.OfType<DeviceNode>(), d => Assert.NotNull(TemplateSet.BuiltIn.Find(d.Template ?? "")));
    }
}
