// Writes advance widths (per 1000 units of em) of the Fira fonts for the code points the app ships,
// so text layout is identical in the editor, in exports and in tests. Parses cmap (format 4/12) + hmtx by hand.
using System.Buffers.Binary;
using System.Text.Json;

var dir = args.Length > 0 ? args[0] : "/usr/share/fonts/TTF";
var output = args.Length > 1 ? args[1] : "font-metrics.json";
var ranges = (args.Length > 2 ? args[2] : "U+0020-007E").Split(',').Select(r =>
{
    var parts = r.Trim()[2..].Split('-');
    var a = Convert.ToInt32(parts[0], 16);
    return (a, parts.Length > 1 ? Convert.ToInt32(parts[1], 16) : a);
}).ToArray();

var fonts = new Dictionary<string, string>
{
    ["sans-400"] = "FiraSans-Regular.ttf",
    ["sans-500"] = "FiraSans-Medium.ttf",
    ["sans-600"] = "FiraSans-SemiBold.ttf",
    ["sans-700"] = "FiraSans-Bold.ttf",
    ["mono-400"] = "FiraCode-Regular.ttf",
};

var result = new SortedDictionary<string, object>();
foreach (var (key, file) in fonts)
{
    var data = File.ReadAllBytes(Path.Combine(dir, file));
    var font = new Ttf(data);
    var widths = new SortedDictionary<int, int>();
    foreach (var (a, b) in ranges)
        for (var cp = a; cp <= b; cp++)
            if (font.Glyph(cp) is int g and > 0)
                widths[cp] = (int)Math.Round(font.Advance(g) * 1000.0 / font.UnitsPerEm);
    // Compact: runs of consecutive code points → "start": [w, w, ...]
    var runs = new SortedDictionary<string, List<int>>();
    int? runStart = null, prev = null;
    foreach (var (cp, w) in widths)
    {
        if (prev is null || cp != prev + 1) { runStart = cp; runs[cp.ToString()] = []; }
        runs[runStart!.Value.ToString()].Add(w);
        prev = cp;
    }
    result[key] = new { fallback = (int)Math.Round(font.Advance(0) * 1000.0 / font.UnitsPerEm), runs };
    Console.WriteLine($"{key}: {widths.Count} glyphs");
}
File.WriteAllText(output, JsonSerializer.Serialize(result));
Console.WriteLine($"wrote {output}");

sealed class Ttf
{
    private readonly byte[] _d;
    private readonly Dictionary<string, int> _tables = [];
    public int UnitsPerEm { get; }
    private readonly int _numHMetrics;
    private readonly Dictionary<int, int> _cmap = [];

    public Ttf(byte[] d)
    {
        _d = d;
        int n = U16(4);
        for (var i = 0; i < n; i++)
        {
            var rec = 12 + i * 16;
            _tables[System.Text.Encoding.ASCII.GetString(d, rec, 4)] = (int)U32(rec + 8);
        }
        UnitsPerEm = U16(_tables["head"] + 18);
        _numHMetrics = U16(_tables["hhea"] + 34);
        ReadCmap();
    }

    private int U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(_d.AsSpan(o));
    private short S16(int o) => BinaryPrimitives.ReadInt16BigEndian(_d.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(_d.AsSpan(o));

    private void ReadCmap()
    {
        var c = _tables["cmap"];
        int n = U16(c + 2);
        int best = -1, bestFormat = 0;
        for (var i = 0; i < n; i++)
        {
            int pid = U16(c + 4 + i * 8), eid = U16(c + 6 + i * 8);
            var off = c + (int)U32(c + 8 + i * 8);
            int fmt = U16(off);
            if ((pid == 3 && (eid == 1 || eid == 10)) || pid == 0)
                if (fmt == 12 || (fmt == 4 && bestFormat != 12)) { best = off; bestFormat = fmt; }
        }
        if (best < 0) throw new InvalidDataException("no unicode cmap");
        if (bestFormat == 12)
        {
            var groups = (int)U32(best + 12);
            for (var i = 0; i < groups; i++)
            {
                var g = best + 16 + i * 12;
                uint s = U32(g), e = U32(g + 4), gid = U32(g + 8);
                for (var cp = s; cp <= e && cp <= 0xFFFF; cp++) _cmap[(int)cp] = (int)(gid + cp - s);
            }
            return;
        }
        int segX2 = U16(best + 6);
        int ends = best + 14, starts = ends + segX2 + 2, deltas = starts + segX2, rangeOffs = deltas + segX2;
        for (var i = 0; i < segX2 / 2; i++)
        {
            int end = U16(ends + i * 2), start = U16(starts + i * 2);
            short delta = S16(deltas + i * 2);
            int ro = U16(rangeOffs + i * 2);
            for (var cp = start; cp <= end && cp != 0xFFFF; cp++)
            {
                int gid;
                if (ro == 0) gid = (cp + delta) & 0xFFFF;
                else
                {
                    var addr = rangeOffs + i * 2 + ro + (cp - start) * 2;
                    gid = U16(addr);
                    if (gid != 0) gid = (gid + delta) & 0xFFFF;
                }
                if (gid != 0) _cmap[cp] = gid;
            }
        }
    }

    public int? Glyph(int cp) => _cmap.TryGetValue(cp, out var g) ? g : null;

    public int Advance(int glyph) =>
        U16(_tables["hmtx"] + Math.Min(glyph, _numHMetrics - 1) * 4);
}
