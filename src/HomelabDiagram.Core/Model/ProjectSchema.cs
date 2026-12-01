using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Xml.Linq;

namespace HomelabDiagram.Core.Model;

/// <summary>JSON Schema of the .homelab.json project file, so any AI or tool can write valid files.</summary>
public static class ProjectSchema
{
    public const string Id = "https://raw.githubusercontent.com/Goblinmine/homelab-diagram/web-editor/schema/homelab-diagram.schema.json";

    /// <param name="xmlDocPath">HomelabDiagram.Core.xml; its summaries become the schema descriptions.</param>
    public static string Generate(string? xmlDocPath = null)
    {
        var docs = LoadDocs(xmlDocPath);
        var options = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (ctx, node) =>
            {
                if (node is not JsonObject o) return node;
                string? doc = null;
                if (ctx.PropertyInfo is { } prop && prop.DeclaringType is { } t)
                    docs.TryGetValue($"P:{t.FullName}.{ToPascal(prop.Name)}", out doc);
                else if (ctx.PropertyInfo is null && ctx.TypeInfo.Type is { } type)
                    docs.TryGetValue($"T:{type.FullName}", out doc);
                if (doc is not null && !o.ContainsKey("description"))
                    o.Insert(0, "description", doc);
                return o;
            },
        };
        var schema = (JsonObject)ProjectJsonContext.Default.Options.GetJsonSchemaAsNode(typeof(Project), options);
        schema.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        schema.Insert(1, "$id", Id);
        schema.Insert(2, "title", "Homelab Diagram project");
        schema["description"] = "A homelab network diagram (.homelab.json). Nodes are flat; nesting is expressed with 'parent'. " +
            "Top-level nodes may omit x/y: the editor places them automatically. Links connect two nodes: a cable goes from port to port, " +
            "power, Wi-Fi, tunnel and flow links may end on any device, zone or item.";
        if (schema["properties"] is JsonObject props && !props.ContainsKey("$schema"))
            props.Insert(0, "$schema", new JsonObject { ["type"] = "string", ["description"] = "Optional link to this schema." });
        return schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

    private static string ToPascal(string camel) => camel.Length == 0 ? camel : char.ToUpperInvariant(camel[0]) + camel[1..];

    private static Dictionary<string, string> LoadDocs(string? path)
    {
        var result = new Dictionary<string, string>();
        if (path is null || !File.Exists(path)) return result;
        foreach (var member in XDocument.Load(path).Descendants("member"))
        {
            var name = member.Attribute("name")?.Value;
            var summary = member.Element("summary");
            if (name is null || summary is null) continue;
            var text = string.Concat(summary.Nodes().Select(n => n is XElement e
                ? (e.Attribute("cref")?.Value.Split('.').Last() ?? e.Attribute("name")?.Value ?? e.Value)
                : n.ToString()));
            result[name] = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        }
        return result;
    }
}
