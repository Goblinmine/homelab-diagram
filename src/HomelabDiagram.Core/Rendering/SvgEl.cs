using System.Globalization;
using System.Text;

namespace HomelabDiagram.Core.Rendering;

/// <summary>
/// Minimal SVG element tree. Renderers build it; the editor inserts it as markup and the exporter
/// writes it to a file, so both show exactly the same thing.
/// </summary>
public sealed class SvgEl(string tag)
{
    public string Tag { get; } = tag;
    public List<KeyValuePair<string, string>> Attrs { get; } = [];
    public List<SvgEl>? Children { get; private set; }
    public string? Text { get; set; }

    public SvgEl A(string name, string? value)
    {
        if (value is not null) Attrs.Add(new(name, value));
        return this;
    }

    public SvgEl A(string name, double value) => A(name, F(value));

    public SvgEl Add(SvgEl? child)
    {
        if (child is null) return this;
        (Children ??= []).Add(child);
        return this;
    }

    public SvgEl AddRange(IEnumerable<SvgEl> children)
    {
        foreach (var c in children) Add(c);
        return this;
    }

    public static string F(double v) => Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);

    public string ToMarkup()
    {
        var sb = new StringBuilder();
        WriteTo(sb);
        return sb.ToString();
    }

    public void WriteTo(StringBuilder sb)
    {
        sb.Append('<').Append(Tag);
        foreach (var (k, v) in Attrs)
            sb.Append(' ').Append(k).Append("=\"").Append(EscapeAttr(v)).Append('"');
        if (Children is null && Text is null)
        {
            sb.Append("/>");
            return;
        }
        sb.Append('>');
        if (Text is not null) sb.Append(EscapeText(Text));
        if (Children is not null)
            foreach (var c in Children) c.WriteTo(sb);
        sb.Append("</").Append(Tag).Append('>');
    }

    public static string EscapeText(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string EscapeAttr(string s) =>
        EscapeText(s).Replace("\"", "&quot;");
}
