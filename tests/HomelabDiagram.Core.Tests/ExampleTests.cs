using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>The example files under examples/: valid against the schema, without problems, and with what they are meant to show.</summary>
public class ExampleTests
{
    public static TheoryData<string> Files() => [.. Directory.GetFiles(Repo.Path_("examples"), "*.homelab.json").Select(Path.GetFileName).OfType<string>()];

    private static string Text(string file) => File.ReadAllText(Repo.Path_("examples", file));

    [Theory]
    [MemberData(nameof(Files))]
    public void Validates_against_the_schema(string file) =>
        Assert.Empty(SchemaCheck.Errors(JsonNode.Parse(File.ReadAllText(Repo.Path_("schema", "homelab-diagram.schema.json")))!, JsonNode.Parse(Text(file))));

    [Theory]
    [MemberData(nameof(Files))]
    public void Has_no_problems_and_saves_as_it_reads(string file)
    {
        var p = ProjectJson.Deserialize(Text(file));
        Assert.Empty(Problems.Check(p));
        Assert.Equal(Project.CurrentSchemaVersion, p.SchemaVersion);
        Assert.Equal(ProjectJson.Serialize(p), ProjectJson.Serialize(ProjectJson.Deserialize(ProjectJson.Serialize(p))));
    }

    [Fact]
    public void The_checker_finds_what_the_schema_forbids()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Repo.Path_("schema", "homelab-diagram.schema.json")))!;
        var bad = JsonNode.Parse("""{ "schemaVersion": "3", "nodes": [ { "kind": "server", "id": "a" }, { "kind": "device" } ], "links": [ { "id": "l", "kind": "rope" } ] }""");
        var errors = SchemaCheck.Errors(schema, bad);
        Assert.Contains(errors, e => e.StartsWith("$.schemaVersion", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("$.nodes[0]", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("$.nodes[1]", StringComparison.Ordinal));   // no id
        Assert.Contains(errors, e => e.StartsWith("$.links[0]", StringComparison.Ordinal));
    }

    [Fact]
    public void The_example_shows_power_storage_a_port_forward_a_bond_and_an_area()
    {
        var p = ProjectJson.Deserialize(Text("example.homelab.json"));
        Assert.Equal(2, p.Links.Count(l => l.Kind == LinkKind.Power && p.Find(l.A.Node) is DeviceNode { Role: "ups" }));
        var pool = Assert.Single(p.Nodes.OfType<ItemNode>(), i => i.Type == "POOL");
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Flow && l.B.Node == pool.Id && p.Find(l.A.Node) is ItemNode);
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Flow && l.A.Node == "internet" && l.Label == "443/tcp");
        var bond = Assert.Single(Bonds.Of(p));
        Assert.Equal(("pfsense", "switch", "LACP · 2 × 2.5G"), (bond.CardA, bond.CardB, bond.Text));
        var area = Assert.Single(p.Nodes.OfType<AreaNode>());
        Assert.Equal(["nas", "hydra", "ups"], Layout.Areas.Of(p).Children(area.Id));
    }

    [Fact]
    public void The_small_lab_is_one_network_with_a_ups_wifi_clients_a_vps_tunnel_and_an_offsite_backup()
    {
        var p = ProjectJson.Deserialize(Text("small-lab.homelab.json"));
        Assert.DoesNotContain(p.Vlans, v => v.Tag?.StartsWith("VLAN", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(p.Nodes.OfType<DeviceNode>(), d => d.IsCluster);
        Assert.Equal(3, p.Links.Count(l => l.Kind == LinkKind.Power));
        Assert.Equal(4, p.Links.Count(l => l.Kind == LinkKind.Wireless));
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Tunnel && p.Find(l.B.Node) is DeviceNode { Role: "cloud" });
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Flow && p.Find(l.A.Node) is ItemNode { Type: "POOL" } && p.Find(l.B.Node) is DeviceNode { Role: "cloud" });
        var area = Assert.Single(p.Nodes.OfType<AreaNode>());
        Assert.Equal(["vps", "storagebox"], Layout.Areas.Of(p).Children(area.Id));
    }
}

/// <summary>
/// Just enough JSON Schema for our own schema file: type, properties, required, items, anyOf, const, enum,
/// additionalProperties (as a schema) and local $ref pointers.
/// </summary>
static class SchemaCheck
{
    public static List<string> Errors(JsonNode schema, JsonNode? doc)
    {
        var errors = new List<string>();
        Check(schema, schema, doc, "$", errors);
        return errors;
    }

    private static void Check(JsonNode root, JsonNode s, JsonNode? v, string at, List<string> errors)
    {
        if (s["$ref"]?.GetValue<string>() is { } r)
        {
            var target = r.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Aggregate((JsonNode?)root, (n, part) => n is JsonArray a ? a[int.Parse(part)] : n?[part]);
            Check(root, target ?? throw new InvalidOperationException($"bad $ref {r}"), v, at, errors);
            return;
        }
        if (s["type"] is { } t)
        {
            var types = t is JsonArray ta ? ta.Select(x => x!.GetValue<string>()).ToList() : [t.GetValue<string>()];
            var actual = TypeOf(v);
            if (!types.Contains(actual) && !(actual == "integer" && types.Contains("number")))
            {
                errors.Add($"{at}: {actual} is not {string.Join(" or ", types)}");
                return;
            }
        }
        if (s["const"] is { } c && !JsonNode.DeepEquals(c, v)) { errors.Add($"{at}: not {c.ToJsonString()}"); return; }
        if (s["enum"] is JsonArray e && !e.Any(x => JsonNode.DeepEquals(x, v))) { errors.Add($"{at}: {v?.ToJsonString()} is not one of {e.ToJsonString()}"); return; }
        if (s["anyOf"] is JsonArray any)
        {
            var fits = any.Any(option =>
            {
                var sub = new List<string>();
                Check(root, option!, v, at, sub);
                return sub.Count == 0;
            });
            if (!fits) { errors.Add($"{at}: fits none of the {any.Count} shapes"); return; }
        }
        if (v is JsonObject o)
        {
            foreach (var req in (s["required"] as JsonArray ?? []).Select(x => x!.GetValue<string>()))
                if (!o.ContainsKey(req)) errors.Add($"{at}: \"{req}\" is missing");
            var props = s["properties"] as JsonObject;
            foreach (var (k, val) in o)
            {
                if (props?[k] is { } ps) Check(root, ps, val, $"{at}.{k}", errors);
                else if (s["additionalProperties"] is JsonObject extra) Check(root, extra, val, $"{at}.{k}", errors);
                else if (s["additionalProperties"] is JsonValue no && !no.GetValue<bool>()) errors.Add($"{at}: unknown \"{k}\"");
            }
        }
        if (v is JsonArray arr && s["items"] is { } items)
            for (var i = 0; i < arr.Count; i++) Check(root, items, arr[i], $"{at}[{i}]", errors);
    }

    private static string TypeOf(JsonNode? v) => v switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue x => x.GetValueKind() switch
        {
            JsonValueKind.String => "string",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Number => x.ToJsonString().Contains('.') || x.ToJsonString().Contains('e') ? "number" : "integer",
            _ => "null",
        },
        _ => "null",
    };
}
