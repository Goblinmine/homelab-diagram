using System.Net.Http;
using System.Text.Json;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Services;

/// <summary>
/// Service icons from the dashboard-icons collection (jsDelivr), and the user's own images. A chosen icon is downloaded
/// (or read from the file) once and stored in the project, so saved files and exports work offline. Also drives the icon
/// picker dialog.
/// </summary>
public sealed class IconService(HttpClient http, EditorState state, JsBridge js)
{
    /// <summary>The start of every name the user's own images get, so one never takes a collection icon's name.</summary>
    public const string CustomPrefix = "custom-";

    private List<string>? _index;
    private TaskCompletionSource<string?>? _pick;

    public bool PickerOpen => _pick is not null;
    public event Action? PickerChanged;

    /// <summary>Open the picker; completes with the chosen icon name (already stored in the project) or null.</summary>
    public Task<string?> PickAsync()
    {
        _pick?.TrySetResult(null);
        _pick = new TaskCompletionSource<string?>();
        PickerChanged?.Invoke();
        return _pick.Task;
    }

    public void ClosePicker(string? result)
    {
        var p = _pick;
        _pick = null;
        PickerChanged?.Invoke();
        p?.TrySetResult(result);
    }

    public async Task<IReadOnlyList<string>> IndexAsync()
    {
        if (_index is not null) return _index;
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"{IconCollection.Cdn}/tree.json"));
        _index = doc.RootElement.GetProperty("svg").EnumerateArray()
            .Select(e => e.GetString()!).Where(s => s.EndsWith(".svg")).Select(s => s[..^4]).ToList();
        return _index;
    }

    public static string PreviewUrl(string name) => $"{IconCollection.Cdn}/svg/{name}.svg";

    /// <summary>Make sure an icon is available (bundled, in the project, or downloaded now).</summary>
    public async Task<bool> EnsureAsync(string name)
    {
        if (IconStore.Exists(state.Project, name)) return true;
        var svg = await IconCollection.DownloadAsync(http, name);
        if (svg is null) return false;
        var r = state.Dispatch(new AddIcon { Name = name, Svg = svg });
        return r.Ok;
    }

    public static bool IsCustom(string name) => name.StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Let the user pick an image file and store it in the project as a new icon (<c>custom-</c> + the file name).
    /// Returns its name, or an error code ("not-image", "too-big", or the command's message); both null when cancelled.
    /// </summary>
    public async Task<(string? Name, string? Error)> UploadAsync()
    {
        var file = await js.Invoke<PickedIcon?>("pickIconFile");
        if (file is null) return (null, null);
        if (file.Error is not null || file.Svg is null) return (null, file.Error ?? "not-image");
        var stem = Ids.Slug(Path.GetFileNameWithoutExtension(file.Name ?? ""));
        var name = Ids.Unique(CustomPrefix + (stem == "item" ? "icon" : stem), n => IconStore.Exists(state.Project, n));
        var r = state.Dispatch(new AddIcon { Name = name, Svg = file.Svg });
        return r.Reason is { } why ? (null, state.Describe(why)) : (name, null);
    }

    private sealed record PickedIcon(string? Name, string? Svg, string? Error);

    /// <summary>How many cards use the icon (on the card, a hardware tile, a service or a row).</summary>
    public static int UsesOf(Project p, string name) => p.Nodes.Count(n => n switch
    {
        DeviceNode d => d.Icons.Contains(name) || d.Hardware.Any(h => h.Icon == name) || d.Services.Any(s => s.Icon == name),
        ItemNode i => i.Icons.Contains(name) || i.Rows.Any(r => r.Icon == name),
        _ => false,
    });

    /// <summary>The icons <paramref name="p"/> uses but doesn't contain (<see cref="IconCollection.DownloadMissingAsync"/>).</summary>
    public Task<IReadOnlyList<Command>> DownloadMissingAsync(Project p, Project? except = null) => IconCollection.DownloadMissingAsync(http, p, except);

    /// <summary>Download icons a project references but doesn't contain (e.g. a file written by an AI). Silent.</summary>
    public async Task<int> FetchMissingAsync()
    {
        var cmds = await DownloadMissingAsync(state.Project);
        if (cmds.Count == 0) return 0;
        // icons are content, not an edit the user made: fold them into the current state without an undo step
        var res = new Batch { Commands = [.. cmds] }.Apply(state.Project);
        if (res.Ok) state.ReplaceSilently(res.Project!);
        return cmds.Count;
    }
}
