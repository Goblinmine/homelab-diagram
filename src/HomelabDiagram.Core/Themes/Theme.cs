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
    /// <summary>Power links (UPS, PDU).</summary>
    public required string Power { get; init; }
    /// <summary>Flow links (port forwards, backups, an app using a database).</summary>
    public required string Flow { get; init; }
    /// <summary>A disk in a storage pool's drawing.</summary>
    public required string Disk { get; init; }
    /// <summary>A disk's outline, and the bracket under a pool's disk group.</summary>
    public required string DiskEdge { get; init; }
    /// <summary>A hard disk's platter, an SSD's chips, and a pool's usage bar.</summary>
    public required string DiskAccent { get; init; }
    /// <summary>The empty part of a pool's usage bar.</summary>
    public required string UsageTrack { get; init; }
    /// <summary>A pool's usage bar from 85 % used.</summary>
    public required string UsageWarn { get; init; }
    /// <summary>The colours of the badges in a card's table (TCP, UDP…): each new word in a card takes the next one.</summary>
    public List<string> Badges { get; init; } = [];
    public Dictionary<string, double> SpeedWidths { get; init; } = [];
    public double TrunkExtra { get; init; } = 3.4;

    /// <summary>Line width for an access cable of the given speed (unknown speeds get the 1G width).</summary>
    public double SpeedWidth(string? speed)
    {
        if (speed is not null && SpeedWidths.TryGetValue(speed, out var w)) return w;
        return ParseBits(speed) is { } bits ? Interpolate(bits) : SpeedWidths.GetValueOrDefault("1G", 2.4);
    }

    /// <summary>"25G", "40 Gbit/s", "500M", "2.5 GbE" → bits per second; null when there is no number with a unit.</summary>
    public static double? ParseBits(string? speed)
    {
        if (speed is null) return null;
        var m = System.Text.RegularExpressions.Regex.Match(speed, @"(\d+(?:[.,]\d+)?)\s*([kKmMgGtT])");
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n)) return null;
        return n * char.ToUpperInvariant(m.Groups[2].Value[0]) switch { 'K' => 1e3, 'M' => 1e6, 'G' => 1e9, _ => 1e12 };
    }

    /// <summary>Width for a custom speed: log-scale interpolation between the theme's known speeds.</summary>
    private double Interpolate(double bits)
    {
        var known = SpeedWidths.Select(kv => (Bits: ParseBits(kv.Key), Width: kv.Value)).Where(k => k.Bits is not null)
            .Select(k => (Bits: Math.Log10(k.Bits!.Value), k.Width)).OrderBy(k => k.Bits).ToList();
        if (known.Count == 0) return 2.4;
        var x = Math.Log10(bits);
        if (x <= known[0].Bits) return Math.Max(1, known[0].Width - (known[0].Bits - x) * 0.5);
        if (x >= known[^1].Bits) return Math.Min(16, known[^1].Width + (x - known[^1].Bits) * 6);
        for (var i = 0; i < known.Count - 1; i++)
            if (x <= known[i + 1].Bits)
                return known[i].Width + (known[i + 1].Width - known[i].Width) * (x - known[i].Bits) / (known[i + 1].Bits - known[i].Bits);
        return known[^1].Width;
    }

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
        "jackFree", "jackTrunk", "jackHole", "unknown", "cloudFill", "cloudEdge", "selection", "power", "flow",
        "disk", "diskEdge", "diskAccent", "usageTrack", "usageWarn",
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
