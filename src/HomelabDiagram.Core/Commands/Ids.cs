using System.Text;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>Short readable ids ("terra", "ct-149", "sw1-ether3"), unique within a project.</summary>
public static class Ids
{
    public static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "item" : slug.Length > 32 ? slug[..32].TrimEnd('-') : slug;
    }

    public static string Unique(string wanted, Func<string, bool> taken)
    {
        var baseId = Slug(wanted);
        if (!taken(baseId)) return baseId;
        for (var i = 2; ; i++)
            if (!taken($"{baseId}-{i}")) return $"{baseId}-{i}";
    }

    public static string NewNodeId(Project p, string hint) => Unique(hint, p.HasId);
    public static string NewPortId(IEnumerable<Port> ports, string hint) =>
        Unique(hint, id => ports.Any(x => x.Id == id));

    public static bool IsValid(string id) =>
        id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
