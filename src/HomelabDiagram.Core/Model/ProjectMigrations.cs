using System.Globalization;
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
        [1] = GuestsToItems,
        [2] = CablesToLinks,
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
            throw new ProjectFileException("This file was made with a newer version of the app (file format {0}, this app reads up to {1}). Update the app to open it.", version, to);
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

    // ---------------------------------------------------------------- 1 → 2: a guest becomes an item

    /// <summary>
    /// Format 1 → 2: every node of kind "guest" becomes an "item": <c>guestKind</c> → <c>type</c> (a guest without one
    /// was a CT), <c>vmid</c> (a number) → <c>ref</c> (text), <c>apps</c> → <c>rows</c>. A guest without a name keeps
    /// the old default name "Guest". Everything else stays as it is.
    /// </summary>
    private static JsonObject GuestsToItems(JsonObject o)
    {
        if (o["nodes"] is not JsonArray nodes) return o;
        for (var i = 0; i < nodes.Count; i++)
            if (nodes[i] is JsonObject n && IsGuest(n))
                nodes[i] = GuestToItem(n);
        return o;
    }

    private static bool IsGuest(JsonObject n) => n["kind"] is JsonValue k && k.TryGetValue<string>(out var s) && s == "guest";

    /// <summary>One node of format 1 in format 2 (a guest becomes an item; other nodes are returned unchanged).</summary>
    public static JsonObject GuestToItem(JsonObject n)
    {
        if (!IsGuest(n)) return n;
        var item = new JsonObject();
        foreach (var (key, value) in n.ToList())
        {
            var v = value?.DeepClone();
            switch (key)
            {
                case "kind": item["kind"] = "item"; break;
                case "guestKind": item["type"] = v; break;
                case "apps": item["rows"] = v; break;
                case "vmid": item["ref"] = RefText(v); break;
                default: item[key] = v; break;
            }
        }
        if (!item.ContainsKey("type")) item["type"] = "CT";
        if (!item.ContainsKey("name")) item["name"] = "Guest";
        return item;
    }

    private static JsonNode? RefText(JsonNode? vmid) => vmid switch
    {
        null => null,
        JsonValue v when v.TryGetValue<long>(out var l) => l.ToString(CultureInfo.InvariantCulture),
        JsonValue v when v.TryGetValue<double>(out var d) => d.ToString(CultureInfo.InvariantCulture),
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => throw new ProjectFileException("a guest's vmid must be a number, not {0}", vmid.ToJsonString()),
    };

    // ---------------------------------------------------------------- 2 → 3: cables become links

    /// <summary>
    /// Format 2 → 3: the <c>cables</c> list becomes <c>links</c>, and each cable's <c>style</c> becomes its <c>kind</c>:
    /// <c>physical</c> (or none) → <c>cable</c>, <c>logical</c> → <c>tunnel</c>, <c>console</c> stays. Ends, speed, label and
    /// route stay as they are, so every cable is drawn exactly as before.
    /// </summary>
    private static JsonObject CablesToLinks(JsonObject o)
    {
        if (o["cables"] is not JsonArray cables)
        {
            o.Remove("cables");
            return o;
        }
        var links = o["links"] as JsonArray ?? [];
        o.Remove("links");
        foreach (var c in cables.ToList())
        {
            cables.Remove(c);
            links.Add(c is JsonObject cable ? CableToLink(cable) : c);
        }
        o.Remove("cables");
        o["links"] = links;
        return o;
    }

    /// <summary>One cable of format 2 as a link of format 3 (<c>style</c> → <c>kind</c>, right after the id). A link that already
    /// has a kind and no style is returned as it is.</summary>
    public static JsonObject CableToLink(JsonObject c)
    {
        if (c.ContainsKey("kind") && !c.ContainsKey("style")) return c;
        var kind = c["style"] switch
        {
            null => "cable",
            JsonValue v when v.TryGetValue<string>(out var s) => s switch
            {
                "physical" => "cable",
                "logical" => "tunnel",
                "console" => "console",
                _ => throw new ProjectFileException("cable {0}: unknown style '{1}' (physical, logical or console)", c["id"]?.ToJsonString() ?? "", s),
            },
            var other => throw new ProjectFileException("cable {0}: style must be a text, not {1}", c["id"]?.ToJsonString() ?? "", other.ToJsonString()),
        };
        var link = new JsonObject();
        foreach (var (key, value) in c.ToList())
        {
            if (key is "style" or "kind") continue;
            link[key] = value?.DeepClone();
            if (key == "id") link["kind"] = kind;
        }
        if (!link.ContainsKey("kind")) link["kind"] = kind;
        return link;
    }
}
