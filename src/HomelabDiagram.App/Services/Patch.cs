using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.App.Services;

/// <summary>Turns "old record → new record" edits from the forms into property patches for the commands.</summary>
public static class Patch
{
    public static JsonObject Diff(JsonObject before, JsonObject after, IEnumerable<string>? skip = null) => Edits.Diff(before, after, skip);

    public static Command? Node(Node before, Node after) => Edits.Node(before, after);

    public static Command? Vlan(Vlan before, Vlan after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), ["id"]);
        return patch.Count == 0 ? null : new SetVlan { Id = before.Id, Props = patch };
    }

    public static Command? Link(Link before, Link after)
    {
        var patch = Diff(ProjectJson.ToJsonObject(before), ProjectJson.ToJsonObject(after), ["id", "a", "b", "waypoints"]);
        return patch.Count == 0 ? null : new SetLink { Id = before.Id, Props = patch };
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
