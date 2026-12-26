using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Serialization;

namespace HomelabDiagram.Core.Model;

public enum AccessProtocol { SSH, HTTPS, HTTP, RDP, VNC, Telnet }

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

    public bool Valid() =>
        DefaultPort > 0 && DeviceLinks.ValidPort(Port) &&
        (Host == null || DeviceLinks.Host(Host) != null) &&
        (Username == null || Protocol == AccessProtocol.SSH && DeviceLinks.ValidUser(Username)) &&
        (Path == null || IsWeb && !Path.Any(char.IsControl) && !Path.Contains('\\') &&
            !Path.StartsWith("//", StringComparison.Ordinal)) &&
        (Name == null || !Name.Any(char.IsControl));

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

    public static DeviceLinks For(DeviceNode device, string? domain)
    {
        var address = device.Ip ??
            (device.Internal is { Length: > 0 } local ? $"{local}.internal" :
            device.Host is { Length: > 0 } host && !string.IsNullOrWhiteSpace(domain) ? $"{host}.{domain}" : null);
        var web = Uri.TryCreate(device.Url, UriKind.Absolute, out var url) &&
            url.Scheme is "http" or "https" && url.UserInfo.Length == 0 && url.Host.Length > 0 &&
            !device.Url!.Any(char.IsControl) ? url.AbsoluteUri : null;
        var hostAddress = Host(address);
        var entries = device.Connections?.RemoveAll(c => c is null) ??
            (hostAddress == null || device.Template == "patch-panel" ? [] : Defaults);
        return new(hostAddress, entries, web);
    }

    private static readonly ImmutableList<DeviceConnection> Defaults = [
        new() { Protocol = AccessProtocol.SSH },
        new() { Protocol = AccessProtocol.HTTPS }
    ];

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
