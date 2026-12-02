using System.Collections.Immutable;
using System.Globalization;
using HomelabDiagram.Core.Themes;

namespace HomelabDiagram.Core.Model;

/// <summary>Cables bonded into one link (LACP): the same <see cref="Link.Bond"/> text between the same two cards.</summary>
public sealed record Bond(string Name, string CardA, string CardB, ImmutableList<Link> Members)
{
    /// <summary>"LACP · 2 × 10G": the bond's name, then the number of cables × their speed (the sum when the speeds differ).</summary>
    public string Text
    {
        get
        {
            var speeds = Members.Select(m => m.Speed).ToList();
            if (speeds.All(s => s.Length > 0) && speeds.Distinct().Count() == 1) return $"{Name} · {Members.Count} × {speeds[0]}";
            var bits = speeds.Select(Theme.ParseBits).ToList();
            return bits.All(b => b is not null) ? $"{Name} · {Speed(bits.Sum(b => b!.Value))}" : Name;
        }
    }

    /// <summary>12.5e9 → "12.5G", 1.1e9 → "1.1G", 3e8 → "300M".</summary>
    private static string Speed(double bits) =>
        bits >= 1e9 ? (bits / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + "G" : (bits / 1e6).ToString("0", CultureInfo.InvariantCulture) + "M";
}

/// <summary>Finding bonds: cables are bonded by their <see cref="Link.Bond"/> text and the two cards they join.</summary>
public static class Bonds
{
    /// <summary>The bond a cable's text and ends put it in: its text and the two cards, in either order.</summary>
    private static (string Name, string A, string B)? Key(Link l) =>
        l.Kind == LinkKind.Cable && !string.IsNullOrWhiteSpace(l.Bond)
            ? string.CompareOrdinal(l.A.Node, l.B.Node) <= 0 ? (l.Bond.Trim(), l.A.Node, l.B.Node) : (l.Bond.Trim(), l.B.Node, l.A.Node)
            : null;

    /// <summary>Every bond of two or more cables, members in file order (the first one carries the label).</summary>
    public static IReadOnlyList<Bond> Of(Project p) =>
        [.. p.Links.Where(l => Key(l) is not null).GroupBy(l => Key(l)!.Value).Where(g => g.Count() > 1)
            .Select(g => new Bond(g.Key.Name, g.Key.A, g.Key.B, [.. g]))];

    /// <summary>The bond a cable is in (null when it is in none, or is the only cable with its text between its two cards).</summary>
    public static Bond? For(Project p, string linkId)
    {
        if (p.FindLink(linkId) is not { } l || Key(l) is not { } k) return null;
        var members = p.Links.Where(x => Key(x) == k).ToImmutableList();
        return members.Count > 1 ? new Bond(k.Name, k.A, k.B, members) : null;
    }

    /// <summary>Cables with a bond text but no other cable with it between the same two cards (one was plugged in elsewhere).</summary>
    public static IEnumerable<Link> Alone(Project p) =>
        p.Links.Where(l => Key(l) is not null).GroupBy(l => Key(l)!.Value).Where(g => g.Count() == 1).Select(g => g.First());
}
