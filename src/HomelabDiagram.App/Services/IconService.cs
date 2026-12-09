using System.Net.Http;
using System.Text.Json;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Services;

/// <summary>
/// Service icons from the dashboard-icons collection (jsDelivr), and the user's own images. A chosen icon is downloaded
/// (or read from the file) once and stored in the project, so saved files and exports work offline. Also drives the icon
/// picker dialog.
/// </summary>
public sealed partial class IconService(HttpClient http, EditorState state, JsBridge js)
{
    /// <summary>The start of every name the user's own images get, so one never takes a collection icon's name.</summary>
    public const string CustomPrefix = "custom-";

    private const string Cdn = "https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons";
    private const string Raw = "https://raw.githubusercontent.com/homarr-labs/dashboard-icons/main";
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
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"{Cdn}/tree.json"));
        _index = doc.RootElement.GetProperty("svg").EnumerateArray()
            .Select(e => e.GetString()!).Where(s => s.EndsWith(".svg")).Select(s => s[..^4]).ToList();
        return _index;
    }

    public static string PreviewUrl(string name) => $"{Cdn}/svg/{name}.svg";

    /// <summary>Make sure an icon is available (bundled, in the project, or downloaded now).</summary>
    public async Task<bool> EnsureAsync(string name)
    {
        if (IconStore.Exists(state.Project, name)) return true;
        var svg = await DownloadAsync(name);
        if (svg is null) return false;
        var r = state.Dispatch(new AddIcon { Name = name, Svg = svg });
        return r.Ok;
    }

    private async Task<string?> DownloadAsync(string name)
    {
        foreach (var url in new[] { $"{Cdn}/svg/{name}.svg", $"{Raw}/svg/{name}.svg" })
        {
            try
            {
                using var resp = await http.GetAsync(url);
                if (resp.IsSuccessStatusCode) return await resp.Content.ReadAsStringAsync();
            }
            catch (HttpRequestException) { }
        }
        return null;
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
        return r.Ok ? (name, null) : (null, r.Error);
    }

    private sealed record PickedIcon(string? Name, string? Svg, string? Error);

    /// <summary>How many cards use the icon (on the card, a hardware tile, a service or a row).</summary>
    public static int UsesOf(Project p, string name) => p.Nodes.Count(n => n switch
    {
        DeviceNode d => d.Icons.Contains(name) || d.Hardware.Any(h => h.Icon == name) || d.Services.Any(s => s.Icon == name),
        ItemNode i => i.Icons.Contains(name) || i.Rows.Any(r => r.Icon == name),
        _ => false,
    });

    /// <summary>Every icon name the project uses.</summary>
    public static IEnumerable<string> Used(Project p) => p.Nodes.SelectMany(n => n switch
    {
        DeviceNode d => d.Icons.Concat(d.Hardware.Select(h => h.Icon)).Concat(d.Services.Select(s => s.Icon)),
        ItemNode i => i.Icons.Concat(i.Rows.Select(r => r.Icon)),
        _ => [],
    }).OfType<string>().Distinct();

    /// <summary>
    /// The icons <paramref name="p"/> uses but doesn't contain, downloaded now: one <see cref="AddIcon"/> each (one the
    /// collection doesn't have is left out). <paramref name="except"/>: not those this project already used (they were tried).
    /// Only plain names go into the URL.
    /// </summary>
    public async Task<IReadOnlyList<Command>> DownloadMissingAsync(Project p, Project? except = null)
    {
        var tried = except is null ? [] : Used(except).ToHashSet();
        var missing = Used(p).Where(n => !tried.Contains(n) && !IconStore.Exists(p, n) && PlainName().IsMatch(n)).ToList();
        if (missing.Count == 0) return [];
        var results = await Task.WhenAll(missing.Select(async n => (n, svg: await DownloadAsync(n))));
        return [.. results.Where(r => r.svg is not null).Select(r => (Command)new AddIcon { Name = r.n, Svg = r.svg! })];
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial System.Text.RegularExpressions.Regex PlainName();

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
