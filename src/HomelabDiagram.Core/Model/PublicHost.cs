namespace HomelabDiagram.Core.Model;

/// <summary>
/// The public host of a device, an item or a row. A short name ("photos") gets the project's main domain. A full name is
/// stored with a dot at its end, as in DNS ("router.dyndns.org."), and shown without it; a name that ends with one of the
/// project's domains is full without the dot too. Any other name with a dot in it is short ("photos.home" →
/// "photos.home.example.com"), as in files from before full names.
/// </summary>
public static class PublicHost
{
    /// <summary>The full name, without the dot at the end; null for a short name.</summary>
    public static string? FullName(Meta meta, string? host)
    {
        var h = host?.Trim() ?? "";
        var name = h.TrimEnd('.');
        return name.Length > 0 && (h.EndsWith('.') || DomainOf(meta, name) is not null) ? name : null;
    }

    /// <summary>The project's domain a name is under (or is), the longest one; null for none.</summary>
    public static string? DomainOf(Meta meta, string name) =>
        meta.AllDomains.Where(d => name.Equals(d, StringComparison.OrdinalIgnoreCase) || name.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))
            .MaxBy(d => d.Length);

    /// <summary>The stored text without the dot that marks a full name.</summary>
    public static string? Text(string? host) => host?.Trim().TrimEnd('.');

    /// <summary>
    /// What to store for a typed name. A name with a dot is a full one, unless it is under the main domain (stored short) or
    /// it replaces a short name that had a dot already.
    /// </summary>
    public static string? Store(Meta meta, string? typed, string? before)
    {
        var name = Text(typed) ?? "";
        if (name.Length == 0) return null;
        if (!name.Contains('.')) return name;
        var domain = DomainOf(meta, name);
        if (domain is not null && domain == meta.AllDomains.First() && name.Length > domain.Length && !string.IsNullOrWhiteSpace(meta.Domain))
            return name[..^(domain.Length + 1)];
        var wasShort = before?.Contains('.') == true && FullName(meta, before) is null;
        return domain is null && wasShort && !typed!.Trim().EndsWith('.') ? name : name + ".";
    }

    /// <summary>Every public host in the project, as stored.</summary>
    public static IEnumerable<string> All(Project p) => p.Nodes.SelectMany(n => n switch
    {
        DeviceNode d => [d.Host],
        ItemNode i => i.Rows.Select(r => r.Host).Prepend(i.Host),
        _ => Enumerable.Empty<string?>(),
    }).OfType<string>();
}
