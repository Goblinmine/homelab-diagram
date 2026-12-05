using System.Collections.Immutable;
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

    /// <summary>
    /// Moves one of a device's services or hardware parts (<paramref name="kind"/> "service" or "hardware") from
    /// <paramref name="from"/> to before the one now at <paramref name="to"/> (0…count; count = to the end), as one undo step
    /// "Move service" / "Move hardware". Null when it would stay where it is.
    /// </summary>
    public static Command? MoveTile(DeviceNode d, string kind, int from, int to)
    {
        DeviceNode? after = kind switch
        {
            "service" => Moved(d.Services, from, to) is { } s ? d with { Services = s } : null,
            "hardware" => Moved(d.Hardware, from, to) is { } h ? d with { Hardware = h } : null,
            _ => null,
        };
        if (after is null || Node(d, after) is not { } cmd) return null;
        return kind == "service" ? new Batch { Commands = [cmd], Name = "Move service" } : new Batch { Commands = [cmd], Name = "Move hardware" };
    }

    private static ImmutableList<T>? Moved<T>(ImmutableList<T> list, int from, int to)
    {
        if (from < 0 || from >= list.Count || to < 0 || to > list.Count) return null;
        if (to > from) to--;
        return to == from ? null : list.RemoveAt(from).Insert(to, list[from]);
    }
}
