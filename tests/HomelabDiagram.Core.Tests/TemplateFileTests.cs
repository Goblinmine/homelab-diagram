using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

public class TemplateFileTests
{
    /// <summary>An imported template file is user data: what can't be used is refused with a reason, the rest is kept.</summary>
    [Fact]
    public void Reading_a_template_file_keeps_what_fits_and_says_why_it_refuses_the_rest()
    {
        var read = TemplateFile.Read("""
            { "schemaVersion": 1, "templates": [
                { "id": "user-crs310", "name": "CRS310", "group": "Network",
                  "node": { "kind": "device", "role": "switch", "type": "switch", "id": "sw", "x": 40, "ports": [ { "id": "ether1" } ] } },
                { "id": "user-dmz", "name": "DMZ", "node": { "kind": "zone", "name": "DMZ" } },
                { "id": "user-bad-port", "name": "Bad port", "node": { "kind": "device", "ports": [ { "id": "port 1" } ] } },
                { "id": "user-lan", "name": "On my LAN", "node": { "kind": "item", "vlan": "lan" } },
                { "id": "user-crs310", "name": "Again", "node": { "kind": "device" } },
                { "id": "user-stack", "name": "Stack", "node": { "kind": "device" }, "children": [] },
                { "id": "user-trunk", "name": "Trunk", "node": { "kind": "device", "trunk": "yes" } },
                { "name": "No id", "node": { "kind": "device" } }
            ] }
            """);
        var kept = Assert.Single(read.File!.Templates);
        Assert.Equal(("user-crs310", "", null, null), (kept.Id, kept.Node.Id, kept.Node.Parent, kept.Node.X));
        Assert.Equal(
        [
            "Template “{0}” makes a “{1}”; a template makes a device, an item or an area.",
            "Template “{0}” is not valid: {1}",   // a port id with a space
            "Template “{0}” is not valid: {1}",   // a network the template can't name
            "Template “{0}” has the id “{1}” of a template before it; kept the first.",
            "Template “{0}” has contents (children), which need a newer version of the editor.",
            "Template “{0}” can't be read: {1}",
            "Template “{0}” needs an id of letters, digits, - _ and . (at most 64).",
        ], read.Problems.Select(p => p.Text));
        Assert.Equal(["DMZ", "zone"], read.Problems[0].Args);

        // the whole file is refused: newer, not JSON, not a template file (a project), too big
        var newer = TemplateFile.Read("""{ "schemaVersion": 2, "templates": [] }""");
        Assert.Null(newer.File);
        Assert.Equal(["2", "1"], Assert.Single(newer.Problems).Args);
        Assert.StartsWith("The file is not valid JSON", Assert.Single(TemplateFile.Read("{ \"schemaVersion\": 1,").Problems).Text);
        Assert.StartsWith("This is not a template file", Assert.Single(TemplateFile.Read(ProjectJson.Serialize(TestData.Small())).Problems).Text);
        Assert.Null(TemplateFile.Read(new string(' ', TemplateFile.MaxLength + 1)).File);

        // the built-in templates also make the internet, zones and panels; an import doesn't
        Assert.Contains(TemplateSet.BuiltIn.All, t => t.Kind == "zone");
    }
}
