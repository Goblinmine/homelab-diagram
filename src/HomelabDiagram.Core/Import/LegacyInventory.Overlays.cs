using System.Collections.Immutable;
using HomelabDiagram.Core.Model;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

public static partial class LegacyInventory
{
    /// <summary>An overlay network the old files mark hosts with (<c>tailscale: true</c>): its name and the words its network goes by.</summary>
    private sealed record Overlay(string Key, string Name, string Subnet, string Color, string[] Words);

    private static readonly Overlay[] Overlays =
    [
        new("tailscale", "Tailscale", "100.64.0.0/10", "#39c5cf", ["tailscale", "tailnet", "headscale", "ts"]),
        new("zerotier", "ZeroTier", "10.147.0.0/16", "#e3b341", ["zerotier", "zt"]),
        new("netbird", "NetBird", "100.64.0.0/10", "#f778ba", ["netbird"]),
    ];

    /// <summary>The overlay a host's key marks it with: <c>tailscale</c>, <c>tailnet</c>, <c>zerotier</c>, <c>netbird</c>… Null for other keys.</summary>
    private static Overlay? OverlayKey(string key) => key.ToLowerInvariant() switch
    {
        "tailscale" or "tailnet" or "headscale" or "ts_ip" or "tailscale_ip" => Overlays[0],
        "zerotier" or "zt" or "zerotier_ip" => Overlays[1],
        "netbird" => Overlays[2],
        _ => null,
    };

    private sealed partial class Importer
    {
        /// <summary>Hosts and items an old file marks as overlay members (<c>tailscale: true</c>, or an address on the tailnet).</summary>
        private readonly List<(string NodeId, Overlay Overlay)> _members = [];

        /// <summary>
        /// A key such as <c>tailscale: true</c> or <c>tailnet: 100.70.1.2</c> on a host: it joins the overlay. Also a list
        /// (<c>overlays: [tailscale]</c>). Returns a field to keep when the value says more than yes (its address). False when
        /// the key isn't about an overlay.
        /// </summary>
        private bool OverlayMembership(Node node, string key, YamlNode v, List<NodeField> fields)
        {
            if (key is "overlays" or "overlay" or "vpns")
            {
                var names = v switch
                {
                    YamlSequenceNode q => q.Children.Select(Scalar),
                    YamlScalarNode s => [s.Value ?? ""],
                    _ => [],
                };
                var found = names.Select(n => OverlayKey(n) ?? Overlays.FirstOrDefault(o => o.Words.Contains(n.ToLowerInvariant()))).OfType<Overlay>().ToList();
                foreach (var o in found) _members.Add((node.Id, o));
                return found.Count > 0;
            }
            if (OverlayKey(key) is not { } overlay || v is not YamlScalarNode scalar) return false;
            var value = scalar.Value?.Trim() ?? "";
            switch (value.ToLowerInvariant())
            {
                case "false" or "no" or "off" or "none" or "~" or "null" or "":
                    return true;   // explicitly not a member: nothing to keep
                case "true" or "yes" or "on":
                    _members.Add((node.Id, overlay));
                    return true;
                default:
                    // an address on the overlay (or a note): a member, and the value stays as a field
                    _members.Add((node.Id, overlay));
                    if (fields.Count < Commands.Command.MaxFields) fields.Add(new NodeField { Name = $"{overlay.Name} IP", Value = value });
                    return true;
            }
        }

        /// <summary>
        /// The overlay networks the hosts were marked with: a network of the file that goes by its name (tag, name or key
        /// "Tailscale", "tailnet") becomes the overlay; otherwise one is added. Members get it in their <c>overlays</c>.
        /// Networks named like an overlay are marked as one even without members.
        /// </summary>
        private void OverlayNetworks()
        {
            bool Named(Vlan v, Overlay o) =>
                new[] { v.Id, v.Tag, v.Name }.OfType<string>().Any(s => o.Words.Contains(s.Trim().ToLowerInvariant()));
            foreach (var o in Overlays)
            {
                var net = _vlans.FirstOrDefault(v => Named(v, o));
                var members = _members.Where(m => m.Overlay == o).Select(m => m.NodeId).Distinct().ToList();
                if (net is null && members.Count == 0) continue;
                if (net is null)
                {
                    var id = o.Key;
                    for (var n = 2; _vlans.Any(v => v.Id == id) || _nodes.Any(x => x.Id == id); n++) id = $"{o.Key}-{n}";
                    net = new Vlan { Id = id, Name = o.Name, Subnet = o.Subnet, Color = o.Color, Overlay = true };
                    _vlans = _vlans.Add(net);
                }
                else if (!net.Overlay) _vlans = _vlans.Replace(net, net with { Overlay = true });
                foreach (var id in members)
                {
                    var i = _nodes.FindIndex(x => x.Id == id);
                    _nodes[i] = _nodes[i] switch
                    {
                        DeviceNode d => d with { Overlays = [.. (d.Overlays ?? []).Append(net.Id).Distinct()] },
                        ItemNode it => it with { Overlays = [.. (it.Overlays ?? []).Append(net.Id).Distinct()] },
                        var other => other,
                    };
                }
                var names = string.Join(", ", members.Select(m => _nodes.First(x => x.Id == m).DisplayName));
                if (members.Count == 1) Warn("Made 1 host a member of the overlay network \"{0}\": {1}.", net.Name, names);
                else if (members.Count > 1) Warn("Made {0} hosts members of the overlay network \"{1}\": {2}.", members.Count.ToString(), net.Name, names);
            }
        }
    }
}
