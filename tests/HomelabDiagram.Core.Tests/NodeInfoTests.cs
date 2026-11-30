using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>Notes, link, tags and fields on every node (modelling plan, phase 1).</summary>
public class NodeInfoTests
{
    private static Project Example() =>
        AutoPlace.Apply(ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json"))));

    private static SetNodeProps Info(string id, string json) => new() { Id = id, Props = JsonNode.Parse(json)!.AsObject() };

    [Fact]
    public void Info_round_trips_and_is_written_last()
    {
        var p = TestData.Small().Run(Info("pc", """
            { "notes": "Login is in Vaultwarden.\nReplace the PSU.", "url": "https://pc.lan:8006", "tags": ["backup", "critical"],
              "fields": [ { "name": "Serial", "value": "2130QWR123" }, { "name": "Warranty until", "value": "2027-03", "show": true } ] }
            """));
        var json = ProjectJson.Serialize(p);
        var back = ProjectJson.Deserialize(json);
        Assert.Equal(json, ProjectJson.Serialize(back));
        var pc = back.Find("pc")!;
        Assert.Equal("Login is in Vaultwarden.\nReplace the PSU.", pc.Notes);
        Assert.Equal("https://pc.lan:8006", pc.Url);
        Assert.Equal(["backup", "critical"], pc.Tags!);
        Assert.Equal([new NodeField { Name = "Serial", Value = "2130QWR123" }, new NodeField { Name = "Warranty until", Value = "2027-03", Show = true }], pc.Fields!);

        // after the node's own properties; "show": false is left out
        var node = JsonNode.Parse(json)!["nodes"]!.AsArray().First(n => (string?)n!["id"] == "pc")!.AsObject();
        Assert.Equal(["notes", "url", "tags", "fields"], node.Select(kv => kv.Key).TakeLast(4));
        Assert.Null(node["fields"]![0]!["show"]);
        Assert.True((bool)node["fields"]![1]!["show"]!);
    }

    [Fact]
    public void Nodes_without_info_write_nothing_new_and_old_files_read_fine()
    {
        var json = ProjectJson.Serialize(TestData.Small());
        foreach (var key in new[] { "\"notes\"", "\"url\"", "\"tags\"", "\"fields\": [" }) Assert.DoesNotContain(key, json);
        var p = ProjectJson.Deserialize("""{"redaction":{"domain":true},"nodes":[{"kind":"device","id":"d"}]}""");
        Assert.Null(p.Find("d")!.Fields);
        Assert.True(p.Redaction.Fields);
    }

    [Fact]
    public void Info_is_checked()
    {
        var p = TestData.Small();
        Assert.Contains("http", p.Fails(Info("pc", """{ "url": "ftp://pc.lan" }""")));
        Assert.Contains("http", p.Fails(Info("pc", """{ "url": "pc.lan" }""")));
        Assert.Contains("name", p.Fails(Info("pc", """{ "fields": [ { "name": " ", "value": "x" } ] }""")));
        Assert.Contains("tag", p.Fails(Info("pc", """{ "tags": [ "" ] }""")));
        var tooMany = new JsonArray([.. Enumerable.Range(1, Command.MaxFields + 1).Select(i => (JsonNode)new JsonObject { ["name"] = $"F{i}", ["value"] = "" })]);
        Assert.Contains("at most", p.Fails(new SetNodeProps { Id = "pc", Props = new JsonObject { ["fields"] = tooMany } }));
        // every kind of node takes info, also nested ones and panels
        p.Run(Info("ct1", """{ "url": "http://10.0.0.5:3000", "tags": ["web"], "notes": "x" }"""),
              Info("dmz", """{ "fields": [ { "name": "Rack position", "value": "U12" } ] }"""));
        Assert.Contains("http", p.Fails(new AddNode { Node = new NoteNode { Id = "n", X = 0, Y = 0, Url = "javascript:alert(1)" } }));
    }

    [Fact]
    public void Search_finds_by_name_ip_tag_field_and_row()
    {
        var p = TestData.Small().Run(
            Info("pc", """{ "ip": "10.0.10.15", "tags": ["critical"], "fields": [ { "name": "Serial", "value": "2130QWR123" } ] }"""),
            new SetNodeProps { Id = "ct2", Props = new JsonObject { ["apps"] = JsonNode.Parse("""[{ "name": "Prometheus" }]""") } });
        Assert.Equal(["pc"], Search.Find(p, "10.0.10.15"));
        Assert.Equal(["pc"], Search.Find(p, "critical"));
        Assert.Equal(["pc"], Search.Find(p, "qwr123"));
        Assert.Equal(["ct2"], Search.Find(p, "prometheus"));
        Assert.Equal(["ct1"], Search.Find(p, "traefik"));
        Assert.Equal(["srv"], Search.Find(p, "SERVER"));
        Assert.Empty(Search.Find(p, "  "));
        Assert.Empty(Search.Find(p, "nothing-like-this"));
        // every word must match, each anywhere
        Assert.Equal(["pc"], Search.Find(p, "pc critical"));
        Assert.Empty(Search.Find(p, "traefik critical"));
        // the hit says what matched when it isn't the name
        Assert.Equal("#critical", Search.Hits(p, "critic").Single().Matched);
        Assert.Equal("Serial: 2130QWR123", Search.Hits(p, "2130").Single().Matched);
        Assert.Null(Search.Hits(p, "traefik").Single().Matched);
    }

    [Fact]
    public void Search_completes_short_ips_with_the_zones_subnet()
    {
        var p = Example();
        // Uptime Kuma has no IP: the chip shows ".201" (its CT id) in the SERVERS zone, 10.20.30.0/24
        Assert.Equal(["ct-201"], Search.Find(p, "10.20.30.201"));
        Assert.Equal(["ct-200"], Search.Find(p, "10.20.30.200"));
        Assert.Equal("10.20.30.201", Search.FullIp(p, p.Find<GuestNode>("ct-201")!));
        Assert.Contains("nas", Search.Find(p, "10.20.30.5"));
        Assert.Contains("vm-100", Search.Find(p, "10.20.40.2"));
        Assert.Equal(["ct-213"], Search.Find(p, "immich"));
    }

    private static double Height(Project p, string id, bool redacted = false) =>
        new LayoutCache().Build(p, new RenderOptions { Redacted = redacted, Editor = true }).Nodes[id].Height;

    [Fact]
    public void A_shown_field_adds_a_line_to_the_card()
    {
        var p = Example();
        var before = Height(p, "nas");
        var hidden = p.Run(Info("nas", """{ "fields": [ { "name": "Serial", "value": "2130QWR123" } ] }"""));
        Assert.Equal(before, Height(hidden, "nas"));
        var shown = p.Run(Info("nas", """{ "fields": [ { "name": "Warranty until", "value": "2027-03", "show": true } ] }"""));
        Assert.True(Height(shown, "nas") > before, "the card grows by one line");
        Assert.Equal(before, Height(shown, "nas", redacted: true));
        var two = p.Run(Info("nas", """{ "fields": [ { "name": "A", "value": "1", "show": true }, { "name": "B", "value": "2", "show": true } ] }"""));
        Assert.True(Height(two, "nas") >= Height(shown, "nas") + 18);

        // a card without a model centres its lines next to the icon: a free line is used first, then the card grows
        var pc = TestData.Small().Run(Info("pc", """{ "ip": "10.0.10.15", "os": "Debian 13", "config": "x" }"""));
        var pcOne = pc.Run(Info("pc", """{ "fields": [ { "name": "Rack position", "value": "U12", "show": true } ] }"""));
        Assert.Equal(Height(pc, "pc"), Height(pcOne, "pc"));
        var pcTwo = pc.Run(Info("pc", """{ "fields": [ { "name": "Rack position", "value": "U12", "show": true }, { "name": "MAC", "value": "aa:bb", "show": true } ] }"""));
        Assert.True(Height(pcTwo, "pc") > Height(pc, "pc"));
    }

    [Fact]
    public void Redacted_export_leaves_shown_fields_out()
    {
        var p = Example().Run(Info("nas", """{ "fields": [ { "name": "Warranty until", "value": "2027-03", "show": true }, { "name": "Serial", "value": "2130QWR123" } ] }"""));
        var open = SvgExporter.Export(p, new ExportOptions { Redacted = false });
        Assert.Contains("Warranty until: 2027-03", open);
        Assert.DoesNotContain("2130QWR123", open);   // not marked show
        var redacted = SvgExporter.Export(p, new ExportOptions { Redacted = true });
        Assert.DoesNotContain("2027-03", redacted);
        Assert.DoesNotContain("Warranty", redacted);
        // the owner can choose to keep them
        var kept = p.Run(new SetRedaction { Props = new JsonObject { ["fields"] = false } });
        Assert.Contains("Warranty until: 2027-03", SvgExporter.Export(kept, new ExportOptions { Redacted = true }));
    }

    [Fact]
    public void Unredacted_export_links_the_card_title_to_the_url()
    {
        var p = Example().Run(Info("nas", """{ "url": "https://vault.lan:5001", "notes": "secret note", "tags": ["critical"] }"""));
        var open = SvgExporter.Export(p, new ExportOptions { Redacted = false });
        Assert.Contains("<a href=\"https://vault.lan:5001\"", open);
        var redacted = SvgExporter.Export(p, new ExportOptions { Redacted = true });
        Assert.DoesNotContain("vault.lan:5001", redacted);
        // notes and tags are never drawn
        Assert.DoesNotContain("secret note", open);
        Assert.DoesNotContain("critical", open);
        // the canvas never gets a link (a click there selects)
        var canvas = new LayoutCache().Build(p, new RenderOptions { Redacted = false, Editor = true }).Nodes["nas"].Element.ToMarkup();
        Assert.DoesNotContain("<a ", canvas);
    }

    [Fact]
    public void Paste_keeps_the_info()
    {
        var p = TestData.Small().Run(Info("pc", """{ "notes": "n", "tags": ["t"], "fields": [ { "name": "MAC", "value": "aa:bb" } ] }"""));
        var (cmd, roots) = ClipboardOps.Paste(p, ClipboardOps.Copy(p, ["pc"]));
        var copy = p.Run(cmd).Find(roots[0])!;
        Assert.Equal("n", copy.Notes);
        Assert.Equal(["t"], copy.Tags!);
        Assert.Equal("aa:bb", copy.Fields![0].Value);
    }
}
