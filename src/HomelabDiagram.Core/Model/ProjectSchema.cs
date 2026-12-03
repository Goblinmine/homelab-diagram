using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Xml.Linq;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// JSON Schemas of the .homelab.json project file and of template files (*.templates.json), so any AI or tool can write
/// valid files. Both come from the model types; a template's node is a project file's node.
/// </summary>
public static class ProjectSchema
{
    private const string Base = "https://raw.githubusercontent.com/Goblinmine/homelab-diagram/web-editor/schema/";

    public const string Id = Base + "homelab-diagram.schema.json";

    public const string TemplatesId = Base + "homelab-templates.schema.json";

    /// <summary>Properties of a project-file node that a template's node leaves out: it gets them where it is added (a card
    /// made from a template remembers the template's id).</summary>
    private static readonly string[] NotInTemplates = ["id", "parent", "x", "y", "template"];

    /// <param name="xmlDocPath">HomelabDiagram.Core.xml; its summaries become the schema descriptions.</param>
    public static string Generate(string? xmlDocPath = null)
    {
        var schema = Export(typeof(Project), LoadDocs(xmlDocPath));
        schema.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        schema.Insert(1, "$id", Id);
        schema.Insert(2, "title", "Homelab Diagram project");
        schema["description"] = "A homelab network diagram (.homelab.json). Nodes are flat; nesting is expressed with 'parent'. " +
            "Top-level nodes may omit x/y: the editor places them automatically. Links connect two nodes: a cable goes from port to port, " +
            "power, Wi-Fi, tunnel and flow links may end on any device, zone or item.";
        AddSchemaLink(schema);
        return Write(schema);
    }

    /// <summary>The schema of a template file: a list of templates, each with the project-file node it makes (without id, parent and position).</summary>
    /// <param name="xmlDocPath">HomelabDiagram.Core.xml; its summaries become the schema descriptions.</param>
    public static string GenerateTemplates(string? xmlDocPath = null)
    {
        var schema = Export(typeof(TemplateFile), LoadDocs(xmlDocPath));
        schema.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        schema.Insert(1, "$id", TemplatesId);
        schema.Insert(2, "title", "Homelab Diagram templates");
        schema["description"] = "Device templates for homelab-diagram (*.templates.json): what the palette adds and Change type applies. " +
            "Each template has an id, a name, a palette group and the node it makes, written as in a project file " +
            "(homelab-diagram.schema.json) but without id, parent and position. Templates imported into the editor make a device, " +
            "an item or an area, and name no network or card. A file with a newer schemaVersion is refused.";
        AddSchemaLink(schema);
        if (schema["properties"]?["templates"]?["items"] is JsonObject template && template["properties"] is JsonObject props)
        {
            props["children"] = new JsonObject
            {
                ["description"] = "Reserved for what is inside the card (zones, items) in a later format. Leave it out: this format has none, and the editor refuses a template that has it.",
            };
            if (props["node"] is JsonObject node)
                foreach (var shape in node["anyOf"] as JsonArray ?? [])
                    WithoutPlace(shape as JsonObject);
        }
        return Write(schema);
    }

    /// <summary>A node shape without id, parent and position: none of them is in a template.</summary>
    private static void WithoutPlace(JsonObject? shape)
    {
        if (shape is null) return;
        if (shape["properties"] is JsonObject props)
            foreach (var key in NotInTemplates) props.Remove(key);
        if (shape["required"] is JsonArray required)
        {
            foreach (var r in required.Where(r => NotInTemplates.Contains(r?.GetValue<string>())).ToList()) required.Remove(r);
            if (required.Count == 0) shape.Remove("required");
        }
    }

    private static JsonObject Export(Type type, Dictionary<string, string> docs)
    {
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
        return (JsonObject)ProjectJsonContext.Default.Options.GetJsonSchemaAsNode(type, options);
    }

    private static void AddSchemaLink(JsonObject schema)
    {
        if (schema["properties"] is JsonObject props && !props.ContainsKey("$schema"))
            props.Insert(0, "$schema", new JsonObject { ["type"] = "string", ["description"] = "Optional link to this schema." });
    }

    private static string Write(JsonObject schema) =>
        schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";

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
