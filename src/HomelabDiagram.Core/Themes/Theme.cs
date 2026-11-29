using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Themes;

/// <summary>Every colour and line width the renderer uses. Themes are data (embedded JSON).</summary>
public sealed record Theme
{
    public string Name { get; init; } = "dark";
    public required string Background { get; init; }
    public required string Grid { get; init; }
    public required string Panel { get; init; }
    public required string Panel2 { get; init; }
    public required string Chip { get; init; }
    public required string Border { get; init; }
    public required string Text { get; init; }
    public required string Muted { get; init; }
    public required string Faint { get; init; }
    public required string Trunk { get; init; }
    public required string TrunkBorder { get; init; }
    public required string Link { get; init; }
    public required string Accent { get; init; }
    public required string Hardware { get; init; }
    public required string HardwareTile { get; init; }
    public required string HardwareTileBorder { get; init; }
    public required string SwitchFill { get; init; }
    public required string JackFree { get; init; }
    public required string JackTrunk { get; init; }
    public required string JackHole { get; init; }
    public required string Unknown { get; init; }
    public required string CloudFill { get; init; }
    public required string CloudEdge { get; init; }
    public required string Selection { get; init; }
    public Dictionary<string, double> SpeedWidths { get; init; } = [];
    public double TrunkExtra { get; init; } = 3.4;

    /// <summary>Line width for an access cable of the given speed (unknown speeds get the 1G width).</summary>
    public double SpeedWidth(string? speed) =>
        speed is not null && SpeedWidths.TryGetValue(speed, out var w) ? w : SpeedWidths.GetValueOrDefault("1G", 2.4);

    public double TrunkWidth(string? speed) => SpeedWidth(speed) + TrunkExtra;

    private static readonly Dictionary<string, Theme> Cache = [];

    public static IReadOnlyList<string> Available => ["dark"];

    public static Theme Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var t)) return t;
            using var s = typeof(Theme).Assembly.GetManifestResourceStream($"HomelabDiagram.Core.Themes.{name}.json")
                          ?? typeof(Theme).Assembly.GetManifestResourceStream("HomelabDiagram.Core.Themes.dark.json")!;
            t = JsonSerializer.Deserialize(s, ThemeJsonContext.Default.Theme)!;
            Cache[name] = t;
            return t;
        }
    }

    public static Theme Dark => Load("dark");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Theme))]
internal partial class ThemeJsonContext : JsonSerializerContext;
