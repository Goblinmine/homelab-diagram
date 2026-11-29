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

    /// <summary>Theme keys that hold a colour, in display order (JSON names).</summary>
    public static readonly IReadOnlyList<string> ColorKeys =
    [
        "background", "grid", "panel", "panel2", "chip", "border", "text", "muted", "faint", "link", "accent",
        "trunk", "trunkBorder", "hardware", "hardwareTile", "hardwareTileBorder", "switchFill",
        "jackFree", "jackTrunk", "jackHole", "unknown", "cloudFill", "cloudEdge", "selection",
    ];

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Theme, Dictionary<object, Theme>> Derived = new();

    /// <summary>This theme with some colours replaced (unknown keys and invalid colours are ignored).</summary>
    public Theme With(IReadOnlyDictionary<string, string> colors)
    {
        if (colors.Count == 0) return this;
        var cache = Derived.GetValue(this, _ => []);
        lock (cache)
        {
            if (cache.TryGetValue(colors, out var hit)) return hit;
            var o = (System.Text.Json.Nodes.JsonObject)JsonSerializer.SerializeToNode(this, ThemeJsonContext.Default.Theme)!;
            foreach (var (k, v) in colors)
                if (ColorKeys.Contains(k) && IsColor(v)) o[k] = v;
            var t = o.Deserialize(ThemeJsonContext.Default.Theme)!;
            if (cache.Count > 32) cache.Clear();
            cache[colors] = t;
            return t;
        }
    }

    /// <summary>The colour value of a theme key.</summary>
    public string Color(string key)
    {
        var o = (System.Text.Json.Nodes.JsonObject)JsonSerializer.SerializeToNode(this, ThemeJsonContext.Default.Theme)!;
        return (string?)o[key] ?? "#000000";
    }

    /// <summary>#rgb or #rrggbb.</summary>
    public static bool IsColor(string? s) =>
        s is { Length: 4 or 7 } && s[0] == '#' && s[1..].All(Uri.IsHexDigit);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Theme))]
internal partial class ThemeJsonContext : JsonSerializerContext;
