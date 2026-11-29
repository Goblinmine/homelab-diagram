using System.Text.Json;
using System.Text.Json.Nodes;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// Upgrades project files written by older versions of the app, step by step, on the raw JSON before it is read.
/// To change the file structure: bump <see cref="Project.CurrentSchemaVersion"/> and add a step here that turns
/// a file of the previous version into the new shape (e.g. rename a property, split a field). Steps never fail
/// silently: throw <see cref="JsonException"/> with a message the user can act on.
/// </summary>
public static class ProjectMigrations
{
    /// <summary>Step from version (key) to key + 1.</summary>
    public static IReadOnlyDictionary<int, Func<JsonObject, JsonObject>> Steps { get; } = new Dictionary<int, Func<JsonObject, JsonObject>>
    {
        // [1] = v1 => { /* turn a version 1 file into version 2 */ return v1; },
    };

    /// <summary>Version of a raw file; files without "schemaVersion" are version 1.</summary>
    public static int VersionOf(JsonObject o) =>
        o["schemaVersion"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;

    /// <summary>Bring a raw project to <paramref name="target"/> (default: the current version).</summary>
    public static JsonObject Upgrade(JsonObject o, int? target = null, IReadOnlyDictionary<int, Func<JsonObject, JsonObject>>? steps = null)
    {
        steps ??= Steps;
        var to = target ?? Project.CurrentSchemaVersion;
        var version = VersionOf(o);
        if (version > to)
            throw new JsonException($"This file was made with a newer version of the app (file format {version}, this app reads up to {to}). Update the app to open it.");
        while (version < to)
        {
            if (!steps.TryGetValue(version, out var step))
                throw new JsonException($"No converter from file format {version} to {version + 1}.");
            o = step(o);
            version++;
            o["schemaVersion"] = version;
        }
        return o;
    }
}
