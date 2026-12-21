using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Import;

/// <summary>
/// The dashboard-icons collection (jsDelivr): the icons a project names but doesn't contain are downloaded once and stored
/// in it. For the editor and the export API.
/// </summary>
public static partial class IconCollection
{
    public const string Cdn = "https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons";
    private const string Raw = "https://raw.githubusercontent.com/homarr-labs/dashboard-icons/main";

    /// <summary>Every icon name the project uses.</summary>
    public static IEnumerable<string> Used(Project p) => p.Nodes.SelectMany(n => n switch
    {
        DeviceNode d => d.Icons.Concat(d.Hardware.Select(h => h.Icon)).Concat(d.Services.Select(s => s.Icon)),
        ItemNode i => i.Icons.Concat(i.Rows.Select(r => r.Icon)),
        _ => [],
    }).OfType<string>().Distinct();

    /// <summary>The icon's SVG, or null when the collection doesn't have it or can't be reached.</summary>
    public static async Task<string?> DownloadAsync(HttpClient http, string name)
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

    /// <summary>
    /// The icons <paramref name="p"/> uses but doesn't contain, downloaded now: one <see cref="AddIcon"/> each (one the
    /// collection doesn't have is left out). <paramref name="except"/>: not those this project already used (they were tried).
    /// Only plain names go into the URL.
    /// </summary>
    public static async Task<IReadOnlyList<Command>> DownloadMissingAsync(HttpClient http, Project p, Project? except = null)
    {
        var tried = except is null ? [] : Used(except).ToHashSet();
        var missing = Used(p).Where(n => !tried.Contains(n) && !IconStore.Exists(p, n) && PlainName().IsMatch(n)).ToList();
        if (missing.Count == 0) return [];
        var results = await Task.WhenAll(missing.Select(async n => (n, svg: await DownloadAsync(http, n))));
        return [.. results.Where(r => r.svg is not null).Select(r => (Command)new AddIcon { Name = r.n, Svg = r.svg! })];
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex PlainName();
}
