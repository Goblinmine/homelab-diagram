using System.Collections.Immutable;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Devices and items that get their address by DHCP: a switch (<c>dhcp</c>) beside the IP, which stays the address alone (a
/// reserved or known one) or empty. "DHCP" written as the IP, as older files, scripts and people do, becomes the switch.
/// </summary>
public static partial class Dhcp
{
    public const string Text = "DHCP";

    [GeneratedRegex(@"^\s*(?:(?<ip>\S+)\s+)?\(?DHCP\)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Written();

    /// <summary>What an IP that says DHCP means: "DHCP" → no address, "10.0.0.5 (DHCP)" → that address. False for any other text.</summary>
    public static bool Says(string? ip, out string? address)
    {
        address = null;
        if (ip is null || Written().Match(ip) is not { Success: true } m) return false;
        if (!m.Groups["ip"].Success) return true;
        address = m.Groups["ip"].Value;
        return address.StartsWith('.') || Redactor.ParseIp(address) is not null;
    }

    /// <summary>The address as cards show it: "10.0.0.5", "10.0.0.5 (DHCP)", "DHCP" without an address, or null.</summary>
    public static string? Shown(string? ip, bool dhcp) =>
        !dhcp ? ip : string.IsNullOrWhiteSpace(ip) ? Text : $"{ip} ({Text})";

    /// <summary>Is DHCP on for a device or an item?</summary>
    public static bool On(Node n) => n is DeviceNode { Dhcp: true } or ItemNode { Dhcp: true };

    /// <summary>Every "DHCP" in an IP turned into the switch, on open and after every command; the same project when there is none.</summary>
    public static Project Sync(Project p)
    {
        static bool Typed(Node n) => n switch { DeviceNode d => Says(d.Ip, out _), ItemNode i => Says(i.Ip, out _), _ => false } || n.Nics.Any(i => Says(i.Ip, out _));
        static Node Switched(Node n) => n switch
        {
            DeviceNode d when Says(d.Ip, out var ip) => d with { Ip = ip, Dhcp = true },
            ItemNode i when Says(i.Ip, out var ip) => i with { Ip = ip, Dhcp = true },
            _ => n,
        };
        return p.Nodes.Any(Typed) ? p with { Nodes = [.. p.Nodes.Select(n => Switched(n).WithNics(i => Says(i.Ip, out var ip) ? i with { Ip = ip, Dhcp = true } : i))] } : p;
    }
}
