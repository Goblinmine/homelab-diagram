using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// Hides private details in the texts of redacted output, as the project's <see cref="Redaction"/> settings say: the real
/// domain (replaced by the placeholder) and public IP addresses (replaced by <see cref="HiddenIpv4"/> / <see cref="HiddenIpv6"/>).
/// The diagram (canvas preview and image export) and the inventory's CSV and Markdown export share it.
/// </summary>
public sealed partial class Redactor
{
    /// <summary>What a public IPv4 address becomes in redacted output.</summary>
    public const string HiddenIpv4 = "x.x.x.x";
    /// <summary>What a public IPv6 address becomes in redacted output.</summary>
    public const string HiddenIpv6 = "x:x::x";

    private readonly Project _p;
    private readonly bool _hideDomain, _hideIps;
    private List<Regex>? _namePatterns;

    public Redactor(Project p, bool redacted)
    {
        _p = p;
        Redacted = redacted;
        _hideDomain = redacted && p.Redaction.Domain;
        _hideIps = redacted && p.Redaction.PublicIps;
    }

    /// <summary>Redacted output (the settings decide what is hidden).</summary>
    public bool Redacted { get; }

    /// <summary>The domain as shown: the real one, or the placeholder when redacted (or none is set).</summary>
    public string ShownDomain =>
        _hideDomain || string.IsNullOrWhiteSpace(_p.Meta.Domain) ? _p.Redaction.DomainPlaceholder : _p.Meta.Domain!;

    /// <summary>Fill {domain}, and in redacted output hide the real domain and public IP addresses in any text.</summary>
    public string Sub(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("{domain}", ShownDomain);
        if (_hideDomain)
            foreach (var name in _namePatterns ??= [.. HiddenNames(_p).Select(n => DomainPattern(n, _p.Meta.ShownLocalDomain))])
                s = name.Replace(s, _p.Redaction.DomainPlaceholder.Replace("$", "$$"));
        if (_hideIps) s = HidePublicIps(s);
        return s;
    }

    /// <summary>What hiding the domain hides: the project's domains, and the cards' full public names under none of them (a
    /// DynDNS name leads to someone's home). The longest first, so nothing is left of a name that contains another.</summary>
    public static IEnumerable<string> HiddenNames(Project p) =>
        p.Meta.AllDomains
            .Concat(PublicHost.All(p).Select(h => PublicHost.FullName(p.Meta, h)).OfType<string>().Where(n => PublicHost.DomainOf(p.Meta, n) is null))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length);

    /// <summary>
    /// The domain as whole host-name labels only, so a short domain such as "lan" leaves "VLAN" and "Planet" alone:
    /// not inside a longer label ("example.com.au"), and a one-label domain only after a dot ("nas.lan", "*.lan"). With the
    /// local domain after it ("nas.example.com.internal": a full name typed as a local one) it is found as well.
    /// </summary>
    public static Regex DomainPattern(string domain, string localDomain = Meta.DefaultLocalDomain) => new(
        (domain.Contains('.') ? @"(?<![\p{L}\p{N}-])" : @"(?<=\.)") + Regex.Escape(domain) + @"(?![\p{L}\p{N}-]|\.(?!" + Regex.Escape(localDomain) + @"(?![\p{L}\p{N}-]|\.[\p{L}\p{N}]))[\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Replaces every public IPv4 and IPv6 address in a text ("WAN 85.12.33.4/29" → "WAN x.x.x.x/29"). Private,
    /// CGNAT, loopback, link-local and documentation addresses stay.</summary>
    public static string HidePublicIps(string s)
    {
        if (s.Contains('.')) s = Ipv4().Replace(s, m => IPAddress.TryParse(m.Value, out var a) && IsPublic(a) ? HiddenIpv4 : m.Value);
        if (s.Contains("::") || s.Count(c => c == ':') >= 7)
            s = Ipv6().Replace(s, m => (m.Value.Contains("::") || m.Value.Count(c => c == ':') == 7)
                && IPAddress.TryParse(m.Value, out var a) && a.AddressFamily == AddressFamily.InterNetworkV6 && IsPublic(a) ? HiddenIpv6 : m.Value);
        return s;
    }

    /// <summary>
    /// An address reachable from the internet: not private (10/8, 172.16/12, 192.168/16, fc00::/7), not CGNAT or Tailscale
    /// (100.64/10), loopback, link-local, multicast or reserved, and not one of the documentation ranges (192.0.2/24,
    /// 198.51.100/24, 203.0.113/24, 2001:db8::/32) that examples use.
    /// </summary>
    public static bool IsPublic(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        var b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork)
            return b[0] switch
            {
                0 or 10 or 127 => false,
                >= 224 => false,                                // multicast, reserved, broadcast
                100 => b[1] is < 64 or > 127,                   // 100.64/10 shared (CGNAT, Tailscale)
                169 => b[1] != 254,                             // link-local
                172 => b[1] is < 16 or > 31,
                192 => !(b[1] == 168 || (b[1] == 0 && b[2] is 0 or 2)),
                198 => !(b[1] is 18 or 19 || (b[1] == 51 && b[2] == 100)),
                203 => !(b[1] == 0 && b[2] == 113),
                _ => true,
            };
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return false;
        // global unicast 2000::/3, without the documentation prefix 2001:db8::/32
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);
    }

    /// <summary>The address in an IP field ("10.0.0.5", "10.0.0.5/24", "10.0.0.5:8123", "[fd00::5]:80"); null for anything else
    /// ("DHCP", "10.0.0.5, 10.0.0.6", ".49").</summary>
    public static IPAddress? ParseIp(string? text)
    {
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.StartsWith('[') && s.IndexOf(']') is var close and > 0) s = s[1..close];
        var slash = s.IndexOf('/');
        if (slash > 0) s = s[..slash];
        // IPv4 with a port; an IPv6 address has more than one colon
        if (s.Count(c => c == ':') == 1 && s.Contains('.')) s = s[..s.IndexOf(':')];
        if (s.Contains(':'))
            return IPAddress.TryParse(s, out var v6) && v6.AddressFamily == AddressFamily.InterNetworkV6 ? v6 : null;
        // IPAddress.TryParse takes "1" and "1.2" as IPv4: only four plain numbers count
        var parts = s.Split('.');
        if (parts.Length != 4 || !parts.All(x => x.Length is > 0 and <= 3 && x.All(char.IsAsciiDigit) && int.Parse(x, CultureInfo.InvariantCulture) <= 255))
            return null;
        return IPAddress.Parse(s);
    }

    /// <summary>A subnet such as "10.20.30.0/24" or "fd00::/64": its network address and prefix length; null for anything else
    /// ("public IPv4 + /56 IPv6").</summary>
    public static (IPAddress Network, int Prefix)? ParseSubnet(string? text)
    {
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s) || s.Split('/') is not [var addr, var len]) return null;
        if (ParseIp(addr) is not { } ip || !int.TryParse(len, NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)) return null;
        var bits = ip.GetAddressBytes().Length * 8;
        return prefix <= bits ? (ip, prefix) : null;
    }

    /// <summary>Is the address inside the subnet (same family, same first <c>prefix</c> bits)?</summary>
    public static bool InSubnet(IPAddress ip, (IPAddress Network, int Prefix) subnet)
    {
        var a = ip.GetAddressBytes();
        var n = subnet.Network.GetAddressBytes();
        if (a.Length != n.Length) return false;
        for (var bit = 0; bit < subnet.Prefix; bit++)
        {
            var mask = 0x80 >> (bit % 8);
            if ((a[bit / 8] & mask) != (n[bit / 8] & mask)) return false;
        }
        return true;
    }

    [GeneratedRegex(@"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?!\w|\.\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<![\w:])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?![\w:])", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6();
}
