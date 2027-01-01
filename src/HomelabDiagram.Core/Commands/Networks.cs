using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Addresses that come from a network's subnet (IPv4): the IP field splits an address into the network part, prefilled from
/// the subnet, and the host part (<see cref="IpSplit"/>); <see cref="Renumber"/> gives a network another network address and
/// moves every address in it along, as one undo step.
/// </summary>
public static partial class Networks
{
    private static string N(string english) => english;

    /// <summary>
    /// An IPv4 subnet (network address with the host bits cleared, prefix length) and how the IP field splits its addresses:
    /// the network part is the octets the prefix covers in full, at most three (/24 → <c>192.168.1.</c> + <c>25</c>, /16 and
    /// /22 → <c>10.0.</c> + <c>3.25</c>, /10 → <c>100.</c> + <c>64.1.2</c>).
    /// </summary>
    public sealed record IpSplit(uint Network, int Prefix)
    {
        /// <summary>How many numbers the network part has (at most 3).</summary>
        public int Fixed => Math.Min(Prefix / 8, 3);

        /// <summary>The network part as shown: <c>192.168.1.</c> for 192.168.1.0/24.</summary>
        public string Part => string.Concat(Bytes(Network).Take(Fixed).Select(b => Num(b) + "."));

        /// <summary>The subnet as text: <c>192.168.1.0/24</c>.</summary>
        public string Subnet => $"{Text(Network)}/{Prefix.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>An example host part inside the subnet (the network address + 10, or + 1 in a small one): <c>10</c>,
        /// <c>0.10</c>, <c>4.10</c>.</summary>
        public string HostExample => At(Text(Network + (Prefix <= 28 ? 10u : 1u)), Fixed).Host;

        public bool Contains(uint address) => (address & Mask(Prefix)) == Network;

        /// <summary>
        /// A stored address split into the network part and the host part as written (<c>("192.168.1.", "25")</c>); null
        /// when it is no plain dotted IPv4 address inside the subnet (empty, DHCP, with a port, IPv6, another network).
        /// </summary>
        public (string Network, string Host)? Parts(string? ip) =>
            Leading(ip) is { After: "" } a && Contains(a.Address) ? At(ip!.Trim(), Fixed) : null;

        /// <summary>An IPv4 address (also with a port or prefix after it) that isn't inside the subnet.</summary>
        public bool Outside(string? ip) => Leading(ip) is { } a && !Contains(a.Address);

        /// <summary>A typed network part (<c>10.0.1.</c> or <c>10.0.1</c>) as its numbers; null when it doesn't have
        /// <see cref="Fixed"/> numbers from 0 to 255.</summary>
        public byte[]? ParsePart(string? text)
        {
            var s = text?.Trim().TrimEnd('.');
            if (string.IsNullOrEmpty(s)) return null;
            var nums = s.Split('.');
            if (nums.Length != Fixed) return null;
            var bytes = new byte[Fixed];
            for (var i = 0; i < Fixed; i++)
                if (!TryNum(nums[i], out bytes[i])) return null;
            return bytes;
        }

        /// <summary>
        /// The address for what was typed into the host part after the network part <paramref name="part"/> (from
        /// <see cref="ParsePart"/>): the numbers are completed from the left with the network part and the network address
        /// (<c>25</c> in 10.0.0.0/16 → <c>10.0.0.25</c>, <c>1.25</c> after <c>192.168.1.</c> → <c>192.168.1.25</c>); a
        /// whole address is taken as it is, and so is text that isn't numbers and dots (DHCP, an IPv6 address, a port). Null
        /// for nothing typed and for numbers that make no address (<c>300</c>, <c>1.2.3.4.5</c>).
        /// </summary>
        public string? Address(IReadOnlyList<byte> part, string? host)
        {
            var h = host?.Trim() ?? "";
            if (h.Length == 0) return null;
            if (!h.All(c => char.IsAsciiDigit(c) || c == '.')) return h;
            var nums = h.Trim('.').Split('.');
            if (nums.Length > 4 || !nums.All(x => TryNum(x, out _))) return null;
            var start = part.Concat(Bytes(Network).Skip(part.Count)).Select(Num);
            return string.Join('.', start.Take(4 - nums.Length).Concat(nums));
        }

        /// <summary>The network address with another network part: its numbers, then the old address's bits up to the prefix
        /// (<c>10.1.</c> on 10.0.4.0/22 → 10.1.4.0).</summary>
        public IPAddress NetworkWith(IReadOnlyList<byte> part) => new(part.Concat(Bytes(Network).Skip(part.Count)).ToArray());

        /// <summary>The same subnet with another network part.</summary>
        public IpSplit With(IReadOnlyList<byte> part) => this with { Network = ToUInt(NetworkWith(part)) };

        public bool SamePart(IReadOnlyList<byte> part) => part.SequenceEqual(Bytes(Network).Take(part.Count));
    }

    /// <summary>The split for a network's subnet; null for no subnet, IPv6, a prefix under /8 or text that isn't a subnet.</summary>
    public static IpSplit? SplitFor(string? subnet) => V4Subnet(subnet) is { Prefix: >= 8 } s ? s : null;

    /// <summary>A plain dotted IPv4 address: four numbers from 0 to 255 and nothing else.</summary>
    public static bool IsAddress(string? text) => Leading(text) is { After: "" };

    /// <summary>Does an IP field hold what it is for: nothing, an address (IPv4 or IPv6, with a prefix or port, a short
    /// <c>.49</c>), or several of them? The panel only hints at anything else, it isn't refused.</summary>
    public static bool LooksLikeAddress(string? text) =>
        (text ?? "").Split([' ', ',', ';', '+', '|', '·'], StringSplitOptions.RemoveEmptyEntries).Where(x => x != "/")
            .All(x => Redactor.ParseIp(x) is not null || (x[0] == '.' && x[1..].Split('.') is { Length: <= 3 } nums && nums.All(s => TryNum(s, out _))));

    /// <summary>A dotted address split after <paramref name="count"/> numbers: <c>("10.0.", "3.25")</c>.</summary>
    public static (string Network, string Host) At(string dotted, int count)
    {
        var nums = dotted.Split('.');
        return (string.Concat(nums.Take(count).Select(x => x + ".")), string.Join('.', nums.Skip(count)));
    }

    /// <summary>
    /// The devices and items whose address <see cref="Renumber"/> moves: a full IPv4 address (not a chip's short <c>.49</c>)
    /// inside the network's subnet, unless the node is on another network whose subnet holds that address too (a second
    /// site with the same subnet). File order.
    /// </summary>
    public static IReadOnlyList<Node> Members(Project p, string vlanId)
    {
        if (V4Subnet(p.FindVlan(vlanId)?.Subnet) is not { } net) return [];
        return [.. p.Nodes.Where(n => Leading(IpOf(n)) is { } a && net.Contains(a.Address) && !OnOtherNetwork(p, n, vlanId, a.Address))];
    }

    /// <summary>
    /// Renumber a network: its subnet gets <paramref name="newNetwork"/> (host bits cleared, same prefix length), and every
    /// member's address (<see cref="Members"/>) moves into it with its host bits kept (<c>192.168.1.25</c> →
    /// <c>10.0.1.25</c>; a port or <c>/24</c> after it stays). Short <c>.49</c> addresses are made from the subnet and
    /// follow by themselves. One undo step; null when there is nothing to do (an unknown network, no IPv4 subnet, the same
    /// network address).
    /// </summary>
    public static Batch? Renumber(Project p, string vlanId, IPAddress newNetwork)
    {
        if (p.FindVlan(vlanId) is not { } v || V4Subnet(v.Subnet) is not { } old || newNetwork.AddressFamily != AddressFamily.InterNetwork)
            return null;
        var mask = Mask(old.Prefix);
        var to = ToUInt(newNetwork) & mask;
        if (to == old.Network) return null;
        var cmds = ImmutableList.CreateBuilder<Command>();
        cmds.Add(new SetVlan { Id = vlanId, Props = new JsonObject { ["subnet"] = (old with { Network = to }).Subnet } });
        foreach (var n in Members(p, vlanId))
        {
            var (address, after) = Leading(IpOf(n))!.Value;
            cmds.Add(new SetNodeProps { Id = n.Id, Props = new JsonObject { ["ip"] = Text(to | (address & ~mask)) + after } });
        }
        foreach (var n in p.Nodes.Where(n => n.Nics.Any(i => NicIn(p, i, vlanId, old))))
        {
            var moved = n.WithNics(i => NicIn(p, i, vlanId, old) && Leading(i.Ip) is { } a ? i with { Ip = Text(to | (a.Address & ~mask)) + a.After } : i);
            cmds.Add(new SetNodeProps { Id = n.Id, Props = new JsonObject { ["interfaces"] = ProjectJson.ToJsonObject(moved)["interfaces"]!.DeepClone() } });
        }
        return new Batch { Commands = cmds.ToImmutable(), Name = N("Renumber {0}"), NameArgs = [v.Name] };
    }

    /// <summary>How many addresses renumbering the network changes: its members' and the short ones (<c>.49</c>, or the ID
    /// as the last part) completed from its subnet.</summary>
    public static int AddressCount(Project p, string vlanId) =>
        Members(p, vlanId).Count
        + (V4Subnet(p.FindVlan(vlanId)?.Subnet) is { } net ? p.Nodes.Sum(n => n.Nics.Count(i => NicIn(p, i, vlanId, net))) : 0)
        + p.Nodes.OfType<ItemNode>().Count(i =>
            Search.ShownIp(p, i) is ['.', ..] && Search.FullIp(p, i) is not null && ShortIpNetwork(p, i) == vlanId);

    /// <summary>The network whose subnet completes an item's short address, as <see cref="Search.FullIp"/> finds it.</summary>
    private static string? ShortIpNetwork(Project p, ItemNode g)
    {
        var vlan = g.Vlan;
        for (var cur = p.Find(g.Parent ?? ""); vlan is null && cur is not null; cur = p.Find(cur.Parent ?? ""))
            vlan = cur switch { ItemNode holder => holder.Vlan, ZoneNode z => z.Vlan, DeviceNode d => d.Vlan, _ => null };
        return vlan;
    }

    /// <summary>Is an interface's address in the network, as <see cref="Members"/> decides it for a card's main address?</summary>
    private static bool NicIn(Project p, NetInterface i, string vlanId, IpSplit net) =>
        Leading(i.Ip) is { } a && net.Contains(a.Address)
        && !(i.Vlan is { } other && other != vlanId && V4Subnet(p.FindVlan(other)?.Subnet) is { } s && s.Contains(a.Address));

    /// <summary>A typed address completed from the network's subnet ("5" in 10.0.20.0/24 → 10.0.20.5); anything that isn't the
    /// last part of one stays as typed.</summary>
    public static string? Complete(string? subnet, string? typed) =>
        SplitFor(subnet) is { } s && s.ParsePart(s.Part) is { } part ? s.Address(part, typed) ?? typed : typed;

    private static string? IpOf(Node n) => n switch { DeviceNode d => d.Ip, ItemNode i => i.Ip, _ => null };

    private static bool OnOtherNetwork(Project p, Node n, string vlanId, uint address) =>
        Search.NetworkOf(p, n) is { } other && other != vlanId && V4Subnet(p.FindVlan(other)?.Subnet) is { } s && s.Contains(address);

    private static IpSplit? V4Subnet(string? subnet) =>
        Redactor.ParseSubnet(subnet) is { } s && s.Network.AddressFamily == AddressFamily.InterNetwork
            ? new IpSplit(ToUInt(s.Network) & Mask(s.Prefix), s.Prefix)
            : null;

    /// <summary>The dotted IPv4 address an IP field starts with (<c>10.0.0.5</c>, <c>10.0.0.5/24</c>, <c>10.0.0.5:8123</c>),
    /// read as decimal, and what follows it; null when it doesn't start with one.</summary>
    private static (uint Address, string After)? Leading(string? text)
    {
        if (text is null || LeadingV4().Match(text) is not { Success: true } m) return null;
        uint a = 0;
        foreach (var x in m.Groups[1].Value.Split('.'))
        {
            if (!TryNum(x, out var b)) return null;
            a = (a << 8) | b;
        }
        return (a, text[(m.Index + m.Length)..].TrimEnd());
    }

    private static bool TryNum(string s, out byte b)
    {
        b = 0;
        return s.Length is > 0 and <= 3 && s.All(char.IsAsciiDigit) && byte.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out b);
    }

    private static uint Mask(int prefix) => prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);

    private static uint ToUInt(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static byte[] Bytes(uint a) => [(byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a];

    private static string Num(byte b) => b.ToString(CultureInfo.InvariantCulture);

    private static string Text(uint a) => string.Join('.', Bytes(a).Select(Num));

    [GeneratedRegex(@"^\s*(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})(?=\s*$|[/:])", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingV4();
}
