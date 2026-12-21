using System.Globalization;
using System.Text;
using System.Xml.Linq;
using HarfBuzzSharp;
using HomelabDiagram.Core.Export;
using SkiaSharp;

namespace HomelabDiagram.Server;

/// <summary>
/// Turns the text of an exported SVG into outlines before it is drawn as a PNG, so it looks as in a browser: exact weights,
/// kerning and spacing (Skia's own text is snapped to whole pixels), and letters the Fira fonts don't have (Vietnamese,
/// Cyrillic, Chinese…) from a font of this computer. Knows what the diagram's renderer writes: text with an anchor, and tspans
/// with dx.
/// </summary>
internal sealed class TextOutlines : IDisposable
{
    private readonly List<(string Family, int Weight, Shaper Font)> _fira;
    private readonly List<Shaper> _others = [];
    private readonly HashSet<string> _missing = [];

    public TextOutlines(Func<string, byte[]> ttf) =>
        _fira = [.. FontFile.Files.Select(f => (f.Family, f.Weight, new Shaper(ttf(f.File), 0)))];

    /// <summary>Letters no font here has: they are left out of the picture.</summary>
    public IReadOnlyCollection<string> Missing => _missing;

    public string Convert(string svg)
    {
        var doc = XDocument.Parse(svg, LoadOptions.PreserveWhitespace);
        foreach (var text in doc.Descendants().Where(e => e.Name.LocalName == "text").ToList())
            text.ReplaceWith(Outline(text));
        return doc.ToString(SaveOptions.DisableFormatting);
    }

    private XElement Outline(XElement text)
    {
        var parts = text.Elements().Any() ? text.Elements().ToList() : [text];
        var group = new XElement(text.Name.Namespace + "g", text.Attribute("opacity"));
        var x = 0.0;
        foreach (var part in parts)
        {
            string? Of(string name) => (part.Attribute(name) ?? text.Attribute(name))?.Value;
            double Number(string name, double other) => Of(name) is { } v ? double.Parse(v, CultureInfo.InvariantCulture) : other;
            if (part != text) x += Number("dx", 0);
            using var outline = new SKPathBuilder();
            x = Draw(outline, part.Value, x, Of("font-family") ?? "", (int)Number("font-weight", 400), (float)Number("font-size", 16), Number("letter-spacing", 0));
            using var path = outline.Detach();
            if (!path.IsEmpty) group.Add(new XElement(text.Name.Namespace + "path", new XAttribute("d", path.ToSvgPathData()), new XAttribute("fill", Of("fill") ?? "#000")));
        }
        double At(string name) => double.Parse(text.Attribute(name)?.Value ?? "0", CultureInfo.InvariantCulture);
        var left = At("x") - text.Attribute("text-anchor")?.Value switch { "middle" => x / 2, "end" => x, _ => 0 };
        group.SetAttributeValue("transform", string.Create(CultureInfo.InvariantCulture, $"translate({left:0.###},{At("y"):0.###})"));
        return group;
    }

    /// <summary>Adds the text to the path from <paramref name="x"/> on and returns where it ends.</summary>
    private double Draw(SKPathBuilder path, string text, double x, string family, int weight, float size, double spacing)
    {
        var own = _fira.Where(f => f.Family == family).DefaultIfEmpty(_fira[0]).MinBy(f => Math.Abs(f.Weight - weight));
        // the letters in runs of one font each: Fira where it has them
        var runs = new List<(Shaper? Font, StringBuilder Text)>();
        foreach (var letter in Letters(text))
        {
            var font = own.Font.Has(letter) ? own.Font : Other(letter, weight);
            if (font is null && letter.Trim().Length > 0) _missing.Add(letter);
            if (runs.Count == 0 || runs[^1].Font != font) runs.Add((font, new StringBuilder()));
            runs[^1].Text.Append(letter);
        }
        foreach (var (font, run) in runs)
            x = font is null ? x + size * run.Length / 2
                // a browser thickens a font that has no bold of its own
                : font.Draw(path, run.ToString(), x, size, spacing, embolden: weight >= 600 && font.Weight < 600);
        return x;
    }

    private static IEnumerable<string> Letters(string text)
    {
        for (var e = StringInfo.GetTextElementEnumerator(text); e.MoveNext();) yield return e.GetTextElement();
    }

    /// <summary>A font of this computer that has the letter: one used before, else the first plain sans-serif, else any.</summary>
    private Shaper? Other(string letter, int weight)
    {
        if (_missing.Contains(letter)) return null;
        var bold = weight >= 600;
        if (_others.FirstOrDefault(f => f.Has(letter) && f.Weight >= 600 == bold) is { } known) return known;
        var rune = letter.EnumerateRunes().First().Value;
        var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        var names = SKFontManager.Default.GetFontFamilies();
        foreach (var name in names.OrderBy(n => n.Contains("Sans", StringComparison.OrdinalIgnoreCase) && !n.Contains("Mono", StringComparison.OrdinalIgnoreCase) ? n.StartsWith("Noto Sans", StringComparison.Ordinal) ? 0 : 1 : 2).ThenBy(n => n.Length))
        {
            using var face = SKFontManager.Default.MatchFamily(name, style);
            if (face is null) continue;
            using (var letters = new SKFont(face))
                if (!letters.ContainsGlyph(rune)) continue;
            using var stream = face.OpenStream(out var index);
            if (stream is null) continue;
            var data = new byte[stream.Length];
            stream.Read(data, data.Length);
            var font = new Shaper(data, index);
            if (font.Has(letter))
            {
                _others.Add(font);
                return font;
            }
            font.Dispose();
        }
        return _others.FirstOrDefault(f => f.Has(letter));
    }

    public void Dispose()
    {
        foreach (var f in _fira.Select(f => f.Font).Concat(_others)) f.Dispose();
    }

    /// <summary>One font: HarfBuzz places its glyphs (kerning, ligatures), Skia gives their outlines.</summary>
    private sealed class Shaper : IDisposable
    {
        // native memory: HarfBuzz keeps reading the font where it is, and an array may be moved
        private readonly SKData _data;
        private readonly SKTypeface _face;
        private readonly SKFont _letters;
        private readonly Font _font;
        private readonly Face _hbFace;
        private readonly Blob _blob;

        public Shaper(byte[] data, int index)
        {
            _data = SKData.CreateCopy(data);
            _face = SKTypeface.FromData(_data, index) ?? throw new InvalidDataException("a font can't be read.");
            _letters = new SKFont(_face);
            _blob = new Blob(_data.Data, (int)_data.Size, MemoryMode.ReadOnly);
            _hbFace = new Face(_blob, index);
            _font = new Font(_hbFace);
            _font.SetScale(_face.UnitsPerEm, _face.UnitsPerEm);
        }

        public int Weight => _face.FontWeight;

        public bool Has(string letter) => letter.EnumerateRunes().All(r => _letters.ContainsGlyph(r.Value) || r.Value is 0xFE0E or 0xFE0F or 0x200D);

        public double Draw(SKPathBuilder path, string text, double x, float size, double spacing, bool embolden)
        {
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            // spaced letters are drawn one by one, as in a browser
            Feature[] features = spacing == 0 ? [] : [new(new Tag('l', 'i', 'g', 'a'), 0), new(new Tag('c', 'l', 'i', 'g'), 0), new(new Tag('c', 'a', 'l', 't'), 0)];
            _font.Shape(buffer, features);
            using var font = new SKFont(_face, size) { Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true, Embolden = embolden };
            var scale = size / _face.UnitsPerEm;
            var (glyphs, places) = (buffer.GlyphInfos, buffer.GlyphPositions);
            for (var i = 0; i < glyphs.Length; i++)
            {
                using var glyph = font.GetGlyphPath((ushort)glyphs[i].Codepoint);
                if (glyph is not null) path.AddPath(glyph, (float)(x + places[i].XOffset * scale), -places[i].YOffset * scale);
                x += places[i].XAdvance * scale + spacing;
            }
            return x;
        }

        public void Dispose()
        {
            _font.Dispose();
            _hbFace.Dispose();
            _blob.Dispose();
            _letters.Dispose();
            _face.Dispose();
            _data.Dispose();
        }
    }
}
