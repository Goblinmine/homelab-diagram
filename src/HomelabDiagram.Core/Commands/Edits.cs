using System.Text.Json.Nodes;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Turns "old record → new record" edits into property patches for the commands (forms, the inventory, bulk edits).</summary>
public static class Edits
{
    private static readonly string[] Fixed = ["id", "kind", "parent", "x", "y"];

    /// <summary>The properties that differ (null for one that went away), leaving out <paramref name="skip"/>.</summary>
    public static JsonObject Diff(JsonObject before, JsonObject after, IEnumerable<string>? skip = null)
    {
        var skipSet = new HashSet<string>(skip ?? []);
        var patch = new JsonObject();
        foreach (var (k, v) in after)
        {
            if (skipSet.Contains(k)) continue;
            if (!JsonNode.DeepEquals(before[k], v)) patch[k] = v?.DeepClone();
        }
        foreach (var (k, _) in before)
            if (!after.ContainsKey(k) && !skipSet.Contains(k)) patch[k] = null;
        return patch;
    }

    /// <summary>A <see cref="SetNodeProps"/> that turns <paramref name="before"/> into <paramref name="after"/>; null when they are
    /// the same. Id, kind, parent and position never change here.</summary>
    public static SetNodeProps? Node(Node before, Node after)
    {
        if (before == after) return null;
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), Fixed);
        return patch.Count == 0 ? null : new SetNodeProps { Id = before.Id, Props = patch };
    }
}
