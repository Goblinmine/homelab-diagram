using HomelabDiagram.App.Services;
using Microsoft.AspNetCore.Components;

namespace HomelabDiagram.App.Components.Panels;

/// <summary>A part of the Project tab without parameters: Blazor doesn't draw it again with the tab, so it follows changes
/// from elsewhere (undo, redo, an assistant) itself.</summary>
public abstract class ProjectSection : ComponentBase, IDisposable
{
    [Inject] protected EditorState State { get; set; } = null!;

    protected override void OnInitialized() => State.Changed += Changed;
    public void Dispose()
    {
        State.Changed -= Changed;
        GC.SuppressFinalize(this);
    }

    private void Changed() => InvokeAsync(StateHasChanged);
}
