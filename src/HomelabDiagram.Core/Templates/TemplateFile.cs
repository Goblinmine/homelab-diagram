using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Templates;

/// <summary>
/// A template file (<c>*.templates.json</c>, schema <c>schema/homelab-templates.schema.json</c>): a list of templates. The
/// built-in templates, a user's own and shared ones all use it. Only the file format has a version; templates carry none.
/// </summary>
public sealed record TemplateFile
{
    /// <summary>The template format this version reads and writes. A file with a newer one is refused.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Most characters a template file may have (a large switch is a few kB).</summary>
    public const int MaxLength = 1_000_000;

    /// <summary>Kinds a template from outside may make: a device, an item, an area (a place). The built-in ones also make the internet, zones, groups, notes and the panels.</summary>
    public static readonly ImmutableArray<string> ImportKinds = ["device", "item", "area"];

    /// <summary>Format version of the file (1).</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>The templates, in the order the palette lists them within their groups.</summary>
    public ImmutableList<Template> Templates { get; init; } = [];

    /// <summary>Marks an English text for translation (the strings test collects these).</summary>
    private static string N(string english) => english;

    private static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>
    /// Read a template file from outside (an import, a shared file). It refuses the whole file when it is not JSON, too big,
    /// not a template file, or of a newer format; else it keeps the templates it can use and lists the others with the reason:
    /// no id or name, an id used before, a kind other than device, item or area, contents (children, a later format), or a
    /// node the editor's checks refuse (a bad port id, a network or card it names: a template names none).
    /// </summary>
    public static TemplateFileResult Read(string json) => Read(json, ImportKinds);

    /// <param name="json">The file's text.</param>
    /// <param name="kinds">Node kinds a template may make; null = every kind (the built-in file).</param>
    internal static TemplateFileResult Read(string json, IReadOnlyCollection<string>? kinds)
    {
        if (json.Length > MaxLength)
            return Refused(N("The file is too big for a template file (more than {0} MB)."), (MaxLength / 1_000_000).ToString(CultureInfo.InvariantCulture));
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: ReadOptions);
        }
        catch (JsonException e)
        {
            return Refused(N("The file is not valid JSON (line {0})."), ((e.LineNumber ?? 0) + 1).ToString(CultureInfo.InvariantCulture));
        }
        // a project file has a schemaVersion too: only a file with templates can be a newer template file
        var notTemplates = N("This is not a template file: it needs a schemaVersion and a list of templates.");
        if (root is not JsonObject o || !o.ContainsKey("templates")) return Refused(notTemplates);
        int? version = o["schemaVersion"] is JsonValue v && v.TryGetValue(out int n) ? n : null;
        if (version > CurrentSchemaVersion)
            return Refused(N("The file is from a newer version of the editor (template format {0}; this version reads format {1}). Update the editor to use it."),
                version.Value.ToString(CultureInfo.InvariantCulture), CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture));
        if (version is not >= 1 || o["templates"] is not JsonArray list) return Refused(notTemplates);

        var problems = ImmutableList.CreateBuilder<ImportWarning>();
        var templates = ImmutableList.CreateBuilder<Template>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var (t, problem) = ReadOne(list[i], i, kinds, seen);
            if (t is not null) templates.Add(t);
            if (problem is not null) problems.Add(problem);
        }
        return new(new TemplateFile { SchemaVersion = version.Value, Templates = templates.ToImmutable() }, problems.ToImmutable());
    }

    private static TemplateFileResult Refused(string text, params string[] args) => new(null, [new ImportWarning(text, args)]);

    private static (Template?, ImportWarning?) ReadOne(JsonNode? entry, int index, IReadOnlyCollection<string>? kinds, HashSet<string> seen)
    {
        static (Template?, ImportWarning?) No(string text, params string[] args) => (null, new ImportWarning(text, args));
        if (entry is not JsonObject e) return No(N("Entry {0} in the list is not a template."), (index + 1).ToString(CultureInfo.InvariantCulture));
        var id = Str(e["id"]);
        var name = Str(e["name"]);
        // messages name the template as the palette would, else by its id or its place in the list
        var called = name ?? id ?? "#" + (index + 1).ToString(CultureInfo.InvariantCulture);
        if (id is null || !Ids.IsValid(id)) return No(N("Template “{0}” needs an id of letters, digits, - _ and . (at most 64)."), called);
        if (name is null) return No(N("Template “{0}” has no name."), called);
        if (!seen.Add(id)) return No(N("Template “{0}” has the id “{1}” of a template before it; kept the first."), called, id);
        if (e["node"] is not JsonObject node) return No(N("Template “{0}” has no node (the card it makes)."), called);
        if (kinds is not null && !kinds.Contains(Str(node["kind"]) ?? ""))
            return No(N("Template “{0}” makes a “{1}”; a template makes a device, an item or an area."), called, Str(node["kind"]) ?? "");
        if (e.ContainsKey("children"))
            return No(N("Template “{0}” has contents (children), which need a newer version of the editor."), called);

        // the node has no id, parent or position of its own: it gets them where it is added; a card made from it remembers
        // this template, not one named in the node
        var copy = (JsonObject)e.DeepClone();
        var n = (JsonObject)copy["node"]!;
        foreach (var key in new[] { "id", "parent", "x", "y", "template" }) n.Remove(key);
        n["id"] = "";
        Template t;
        try
        {
            t = copy.Deserialize(ProjectJsonContext.Default.Template) ?? throw new JsonException("empty template");
        }
        catch (Exception x) when (x is JsonException or NotSupportedException or InvalidOperationException)
        {
            return No(N("Template “{0}” can't be read: {1}"), called, x.Message);
        }
        if (Command.NodeProblem(t.Node) is { } wrong) return No(N("Template “{0}” is not valid: {1}"), called, wrong);
        return (t, null);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}

/// <summary>What <see cref="TemplateFile.Read(string)"/> made of a file.</summary>
/// <param name="File">The templates it can use; null when the whole file was refused.</param>
/// <param name="Problems">Why the file or some of its templates were refused: English format strings (localizable) with their values.</param>
public sealed record TemplateFileResult(TemplateFile? File, ImmutableList<ImportWarning> Problems)
{
    /// <summary>Every template was read.</summary>
    public bool Ok => File is not null && Problems.IsEmpty;
}
