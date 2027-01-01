using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

public enum AccessProtocol
{
    [JsonStringEnumMemberName("ssh")] SSH,
    [JsonStringEnumMemberName("https")] HTTPS,
    [JsonStringEnumMemberName("http")] HTTP,
    [JsonStringEnumMemberName("rdp")] RDP,
    [JsonStringEnumMemberName("vnc")] VNC,
    [JsonStringEnumMemberName("telnet")] Telnet,
}

public sealed record DeviceConnection
{
    public required AccessProtocol Protocol { get; init; }
    public string? Name { get; init; }
    public string? Host { get; init; }
    public int? Port { get; init; }
    public string? Username { get; init; }
    public string? Path { get; init; }

    [JsonIgnore]
    public bool IsWeb => Protocol is AccessProtocol.HTTP or AccessProtocol.HTTPS;

    [JsonIgnore]
    public int DefaultPort => Protocol switch
    {
        AccessProtocol.SSH => 22,
        AccessProtocol.HTTPS => 443,
        AccessProtocol.HTTP => 80,
        AccessProtocol.RDP => 3389,
        AccessProtocol.VNC => 5900,
        AccessProtocol.Telnet => 23,
        _ => 0
    };

    [JsonIgnore]
    public int EffectivePort => Port ?? DefaultPort;

    public DeviceConnection ChangeType(AccessProtocol type) => type == Protocol ? this : this with
    {
        Protocol = type,
        Port = null,
        Username = null,
        Path = type is AccessProtocol.HTTP or AccessProtocol.HTTPS ? Path : null
    };

    public bool ValidHost() => Host == null || DeviceLinks.Host(Host) != null;
    public bool ValidUsername() => Username == null || Protocol == AccessProtocol.SSH && DeviceLinks.ValidUser(Username);
    public bool ValidPath() => Path == null || IsWeb && !Path.Any(char.IsControl) && !Path.Contains('\\') &&
        !Path.StartsWith("//", StringComparison.Ordinal);
    public bool ValidName() => Name == null || !Name.Any(char.IsControl);
    public bool Valid() => DefaultPort > 0 && DeviceLinks.ValidPort(Port) &&
        ValidHost() && ValidUsername() && ValidPath() && ValidName();

    public string? CopyText(string? inherited)
    {
        var address = Destination(inherited);
        if (address == null || Protocol != AccessProtocol.SSH) return address;
        var port = EffectivePort == DefaultPort ? "" : $"-p {EffectivePort} ";
        var user = Username == null ? "" : Username + "@";
        return $"ssh {port}{user}{DeviceLinks.Host(Host ?? inherited)!.Trim('[', ']')}";
    }

    public string? Destination(string? inherited)
    {
        if (!Valid() || DeviceLinks.Host(Host ?? inherited) is not { } host) return null;
        var port = EffectivePort == DefaultPort ? "" : $":{EffectivePort}";
        if (IsWeb)
        {
            var path = "/" + Path?.TrimStart('/');
            var url = $"{Protocol.ToString().ToLowerInvariant()}://{host}{port}{path}";
            return Uri.TryCreate(url, UriKind.Absolute, out var web) ? web.AbsoluteUri : null;
        }
        return Protocol switch
        {
            AccessProtocol.SSH => $"ssh://{(Username == null ? "" : Username + "@")}{host}{port}",
            AccessProtocol.RDP => $"{host}:{EffectivePort}",
            AccessProtocol.VNC => $"vnc://{host}:{EffectivePort}",
            AccessProtocol.Telnet => $"telnet://{host}:{EffectivePort}",
            _ => null,
        };
    }
}

public sealed record DeviceLinks(string? Address, ImmutableList<DeviceConnection> Entries, string? Web)
{
    public bool Any => Web != null || Entries.Any(c => c.Destination(Address) != null);

    public static DeviceLinks For(DeviceNode device, Meta meta)
    {
        var address = Host(Redactor.ParseIp(device.Ip)?.ToString());
        if (address == null && !string.IsNullOrWhiteSpace(device.Internal))
            address = Host(meta.LocalName(device.Internal));
        if (address == null && !string.IsNullOrWhiteSpace(device.Host))
        {
            var domain = meta.Domain?.Trim().Trim('.');
            address = Host(PublicHost.FullName(meta, device.Host) ??
                (string.IsNullOrEmpty(domain) ? null : $"{device.Host.Trim()}.{domain}"));
        }
        var web = Uri.TryCreate(device.Url, UriKind.Absolute, out var url) &&
            url.Scheme is "http" or "https" && url.UserInfo.Length == 0 && url.Host.Length > 0 &&
            !device.Url!.Any(char.IsControl) ? url.AbsoluteUri : null;
        return new(address, device.Connections?.RemoveAll(c => c is null) ?? [], web);
    }

    internal static bool ValidUser(string user) => user.Length is > 0 and <= 64 && user[0] != '-' &&
        user.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    public static bool ValidPort(int? port) => port is null or (>= 1 and <= 65535);

    // One validated address, no credentials or automatic sharing of local resources.
    public static string? RdpFile(string? address)
    {
        if (address is null) return null;
        var split = address.LastIndexOf(':');
        if (split <= 0 || Host(address[..split]) != address[..split] ||
            !ushort.TryParse(address[(split + 1)..], out var port) || port == 0 ||
            port.ToString() != address[(split + 1)..]) return null;
        return $"full address:s:{address}\r\nprompt for credentials:i:1\r\n" +
            "redirectclipboard:i:0\r\nredirectprinters:i:0\r\ndrivestoredirect:s:\r\n";
    }

    // Only accept DNS names, canonical IPv4 and IPv6 literals, never paths, switches or shell syntax.
    internal static string? Host(string? value)
    {
        if (value is not { Length: > 0 and <= 253 } || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (':' or '[' or ']' or '.' or '-'))) return null;
        if (value.Contains(']') && !value.EndsWith(']')) return null;
        if (IPAddress.TryParse(value, out var ip))
        {
            if (ip.AddressFamily == AddressFamily.InterNetworkV6) return $"[{ip}]";
            return ip.ToString() == value ? value : null;
        }
        if (!value.Any(char.IsAsciiLetter)) return null;
        foreach (var part in value.Split('.'))
            if (part.Length is 0 or > 63 || part[0] == '-' || part[^1] == '-' ||
                part.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return null;
        return value;
    }
}
