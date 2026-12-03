using System.Collections.Immutable;
using HomelabDiagram.App.Resources;
using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace HomelabDiagram.App.Components.Panels;

/// <summary>What the node forms share (<c>DeviceProps</c>, <c>ItemProps</c>, <c>AreaProps</c>, <c>SmallProps</c>, picked by
/// <c>NodeProps</c>): the node they edit, the edit as one command (undo), the network lists, the icon picker and list helpers.
/// <c>NodeProps</c> gets a new instance per selected node (<c>@key</c>), and with it a new form: per-node state such as an
/// open section lives in the form.</summary>
public abstract class NodePropsBase<TNode> : ComponentBase where TNode : Node
{
    [Parameter, EditorRequired] public TNode Node { get; set; } = null!;

    [Inject] protected EditorState State { get; set; } = null!;
    [Inject] protected IconService Icons { get; set; } = null!;
    // the forms' own L comes from _Imports.razor, which a base class can't see
    [Inject] private IStringLocalizer<Strings> Localizer { get; set; } = null!;

    protected IEnumerable<(string, string)> VlanOptions =>
        State.Project.Vlans.Select(v => (v.Id, v.VlanId is { } n ? $"{v.Name} · VLAN {n}" : v.Name));

    protected IReadOnlyList<Vlan> OverlayNetworks => [.. State.Project.Vlans.Where(v => v.Overlay)];

    /// <summary>Translate the display texts of an option list.</summary>
    protected IEnumerable<(string, string)> Loc(IEnumerable<(string Value, string Text)> options) =>
        options.Select(o => (o.Value, Localizer[o.Text].Value));

    /// <summary>Change the node: one <see cref="SetNodeProps"/> with what differs, nothing when nothing does.</summary>
    protected void Set(Node before, Node after)
    {
        if (Patch.Node(before, after) is { } cmd) State.Dispatch(cmd);
    }

    protected async Task PickIcon(Action<string> apply)
    {
        var name = await Icons.PickAsync();
        if (name is not null) apply(name);
    }

    protected static ImmutableList<T> Move<T>(ImmutableList<T> list, int idx, int delta)
    {
        var j = idx + delta;
        if (j < 0 || j >= list.Count) return list;
        var item = list[idx];
        return list.RemoveAt(idx).Insert(j, item);
    }
}
