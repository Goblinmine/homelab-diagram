using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.App.Services;

/// <summary>Turns "old record → new record" edits from the forms into property patches for the commands.</summary>
public static class Patch
{
    private static readonly HashSet<string> Fixed = ["id", "kind", "parent", "x", "y"];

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

    public static Command? Node(Node before, Node after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), Fixed);
        return patch.Count == 0 ? null : new SetNodeProps { Id = before.Id, Props = patch };
    }

    public static Command? Vlan(Vlan before, Vlan after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), ["id"]);
        return patch.Count == 0 ? null : new SetVlan { Id = before.Id, Props = patch };
    }

    public static Command? Cable(Cable before, Cable after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), ["id", "a", "b", "waypoints"]);
        return patch.Count == 0 ? null : new SetCable { Id = before.Id, Props = patch };
    }

    /// <summary>Network changes also go to the port at the other end of the cable.</summary>
    public static Command? Port(string node, Port before, Port after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), ["id"]);
        return patch.Count == 0 ? null : new SetPort { Node = node, Port = before.Id, Props = patch, SyncPeer = true };
    }

    public static Command? Meta(Meta before, Meta after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after));
        return patch.Count == 0 ? null : new SetMeta { Props = patch };
    }

    public static Command? Redaction(Redaction before, Redaction after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after));
        return patch.Count == 0 ? null : new SetRedaction { Props = patch };
    }
}
