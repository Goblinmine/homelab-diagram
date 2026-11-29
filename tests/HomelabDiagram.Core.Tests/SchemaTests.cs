using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class SchemaTests
{
    private static string Generated() =>
        ProjectSchema.Generate(Path.Combine(AppContext.BaseDirectory, "HomelabDiagram.Core.xml"));

    /// <summary>Fails when the model changed but schema/homelab-diagram.schema.json wasn't regenerated.
    /// Regenerate with: UPDATE_SCHEMA=1 dotnet test</summary>
    [Fact]
    public void Checked_in_schema_is_up_to_date()
    {
        var path = Repo.Path_("schema", "homelab-diagram.schema.json");
        var schema = Generated();
        if (Environment.GetEnvironmentVariable("UPDATE_SCHEMA") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, schema);
        }
        Assert.True(File.Exists(path), "schema missing: run UPDATE_SCHEMA=1 dotnet test");
        Assert.Equal(schema, File.ReadAllText(path));
    }

    [Fact]
    public void Schema_knows_node_kinds_and_has_descriptions()
    {
        var s = JsonNode.Parse(Generated())!.ToJsonString();
        foreach (var kind in new[] { "internet", "device", "zone", "group", "guest", "title", "vlanTable", "legend" })
            Assert.Contains($"\"{kind}\"", s);
        Assert.Contains("Public hostname part", s);
    }
}
