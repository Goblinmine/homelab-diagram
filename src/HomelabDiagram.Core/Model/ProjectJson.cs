using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Model;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    RespectRequiredConstructorParameters = true,
    AllowOutOfOrderMetadataProperties = true)]
[JsonSerializable(typeof(Project))]
[JsonSerializable(typeof(Node))]
[JsonSerializable(typeof(Port))]
[JsonSerializable(typeof(Link))]
[JsonSerializable(typeof(LinkKind))]
[JsonSerializable(typeof(Vlan))]
[JsonSerializable(typeof(LinkType))]
[JsonSerializable(typeof(CustomPortType))]
[JsonSerializable(typeof(ProjectSsid))]
[JsonSerializable(typeof(Meta))]
[JsonSerializable(typeof(Redaction))]
[JsonSerializable(typeof(Command))]
[JsonSerializable(typeof(ImmutableList<Command>))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(ClipData))]
[JsonSerializable(typeof(TemplateFile))]
[JsonSerializable(typeof(Template))]
internal partial class ProjectJsonContext : JsonSerializerContext;

/// <summary>Read/write the .homelab.json project file and commands.</summary>
public static class ProjectJson
{
    public static JsonSerializerOptions Options => ProjectJsonContext.Default.Options;

    public static string Serialize(Project p) => JsonSerializer.Serialize(p, ProjectJsonContext.Default.Project);

    // Reject explicit nulls for non-nullable project data without changing how command patches are read.
    private static readonly ProjectJsonContext Reader = new(new JsonSerializerOptions(Options) { RespectNullableAnnotations = true });
    private static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Top-level properties only a project file has; a JSON object with none of them is something else.</summary>
    private static readonly string[] ProjectKeys = ["schemaVersion", "nodes", "links", "cables", "vlans", "meta"];

    /// <summary>
    /// False for JSON that is clearly not a project (an array, or an object without schemaVersion, nodes, links, cables, vlans
    /// or meta), so the editor can refuse it instead of opening an empty diagram. Broken JSON counts as a project:
    /// <see cref="Deserialize"/> then says where it breaks.
    /// </summary>
    public static bool LooksLikeProject(string json)
    {
        try
        {
            return JsonNode.Parse(json, documentOptions: ReadOptions) is JsonObject o && ProjectKeys.Any(o.ContainsKey);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>Read a project file of any supported version (older files are upgraded, see <see cref="ProjectMigrations"/>).</summary>
    public static Project Deserialize(string json)
    {
        var node = JsonNode.Parse(json, documentOptions: ReadOptions)
                   as JsonObject ?? throw new ProjectFileException("not a project file (expected a JSON object)");
        if (!ProjectKeys.Any(node.ContainsKey))
            throw new ProjectFileException("not a homelab-diagram project file (it has no schemaVersion, nodes, links, vlans or meta)");
        node = ProjectMigrations.Upgrade(node);
        var p = node.Deserialize(Reader.Project) ?? throw new ProjectFileException("empty project file");
        RefuseBroken(p);
        return Dhcp.Sync(ProjectSsids.Sync(p)) with { SchemaVersion = Project.CurrentSchemaVersion, Meta = p.Meta.Migrated() };
    }

    /// <summary>
    /// Refuses what the editor can't draw, which only a file written by hand or by a script has: two networks, links or cards
    /// with one key, and cards inside each other in a circle (what walks up the parents would never end). Other broken references
    /// open, and <see cref="ProjectValidator"/> lists them.
    /// </summary>
    private static void RefuseBroken(Project p)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in p.Vlans)
            if (!keys.Add(v.Id)) throw new ProjectFileException("two networks share the key “{0}”", v.Id);
        keys.Clear();
        foreach (var l in p.Links)
            if (!keys.Add(l.Id)) throw new ProjectFileException("two links share the key “{0}”", l.Id);

        var byId = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var n in p.Nodes)
            if (!byId.TryAdd(n.Id, n)) throw new ProjectFileException("Two cards share the key “{0}”", n.Id);   // worded as in Problems
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in byId.Values)
        {
            var path = new List<string>();
            var onPath = new HashSet<string>(StringComparer.Ordinal);
            for (var cur = n; cur is not null && !done.Contains(cur.Id); cur = cur.Parent is { } up ? byId.GetValueOrDefault(up) : null)
            {
                if (!onPath.Add(cur.Id))
                    throw new ProjectFileException("cards can't be inside each other: {0}", string.Join(" → ", path.Skip(path.IndexOf(cur.Id)).Append(cur.Id)));
                path.Add(cur.Id);
            }
            done.UnionWith(path);
        }
    }

    public static string Serialize(Command c) => JsonSerializer.Serialize(c, ProjectJsonContext.Default.Command);
    public static Command DeserializeCommand(string json) =>
        JsonSerializer.Deserialize(json, ProjectJsonContext.Default.Command) ?? throw new JsonException("empty command");

    public static JsonObject ToJsonObject(Node n) =>
        (JsonObject)JsonSerializer.SerializeToNode(n, ProjectJsonContext.Default.Node)!;

    public static Node NodeFromJson(JsonObject o) =>
        o.Deserialize(ProjectJsonContext.Default.Node) ?? throw new JsonException("empty node");

    public static JsonObject ToJsonObject(Port p) =>
        (JsonObject)JsonSerializer.SerializeToNode(p, ProjectJsonContext.Default.Port)!;
    public static Port PortFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.Port)!;
    public static JsonObject ToJsonObject(Link c) =>
        (JsonObject)JsonSerializer.SerializeToNode(c, ProjectJsonContext.Default.Link)!;
    public static Link LinkFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.Link)!;
    public static JsonObject ToJsonObject(Vlan v) =>
        (JsonObject)JsonSerializer.SerializeToNode(v, ProjectJsonContext.Default.Vlan)!;
    public static Vlan VlanFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.Vlan)!;
    public static JsonObject ToJsonObject(LinkType t) =>
        (JsonObject)JsonSerializer.SerializeToNode(t, ProjectJsonContext.Default.LinkType)!;
    public static LinkType LinkTypeFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.LinkType)!;
    public static JsonObject ToJsonObject(CustomPortType t) =>
        (JsonObject)JsonSerializer.SerializeToNode(t, ProjectJsonContext.Default.CustomPortType)!;
    public static CustomPortType PortTypeFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.CustomPortType)!;
    public static JsonObject ToJsonObject(ProjectSsid s) =>
        (JsonObject)JsonSerializer.SerializeToNode(s, ProjectJsonContext.Default.ProjectSsid)!;
    public static ProjectSsid SsidFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.ProjectSsid)!;
    public static JsonObject ToJsonObject(Meta m) =>
        (JsonObject)JsonSerializer.SerializeToNode(m, ProjectJsonContext.Default.Meta)!;
    public static Meta MetaFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.Meta)!;
    public static JsonObject ToJsonObject(Redaction r) =>
        (JsonObject)JsonSerializer.SerializeToNode(r, ProjectJsonContext.Default.Redaction)!;
    public static Redaction RedactionFromJson(JsonObject o) => o.Deserialize(ProjectJsonContext.Default.Redaction)!;

    /// <summary>Shallow merge: each property in <paramref name="patch"/> replaces the target's; JSON null removes it.</summary>
    public static JsonObject Merge(JsonObject target, JsonObject patch)
    {
        var result = (JsonObject)target.DeepClone();
        foreach (var (k, v) in patch)
        {
            if (v is null) result.Remove(k);
            else result[k] = v.DeepClone();
        }
        return result;
    }
}
