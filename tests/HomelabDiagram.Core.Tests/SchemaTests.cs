using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class SchemaTests
{
    private static string Xml => Path.Combine(AppContext.BaseDirectory, "HomelabDiagram.Core.xml");

    private static string Generated(string file) => file == "homelab-templates.schema.json"
        ? ProjectSchema.GenerateTemplates(Xml)
        : ProjectSchema.Generate(Xml);

    /// <summary>Fails when the model changed but schema/homelab-diagram.schema.json or schema/homelab-templates.schema.json
    /// wasn't regenerated. Regenerate with: UPDATE_SCHEMA=1 dotnet test</summary>
    [Theory]
    [InlineData("homelab-diagram.schema.json")]
    [InlineData("homelab-templates.schema.json")]
    public void Checked_in_schema_is_up_to_date(string file)
    {
        var path = Repo.Path_("schema", file);
        var schema = Generated(file);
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
        var s = JsonNode.Parse(Generated("homelab-diagram.schema.json"))!.ToJsonString();
        foreach (var kind in new[] { "internet", "device", "zone", "group", "item", "title", "vlanTable", "legend" })
            Assert.Contains($"\"{kind}\"", s);
        Assert.Contains("Public hostname part", s);
        // the built-in templates are a valid template file
        var templates = JsonNode.Parse(Generated("homelab-templates.schema.json"))!;
        var builtIn = JsonNode.Parse(File.ReadAllText(Repo.Path_("src", "HomelabDiagram.Core", "Templates", "builtin.templates.json")));
        Assert.Empty(SchemaCheck.Errors(templates, builtIn));
    }
}
