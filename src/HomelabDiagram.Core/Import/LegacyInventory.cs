using System.Collections.Immutable;
using System.Net;
using HomelabDiagram.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

/// <summary>Something the import could not carry over one to one. <see cref="Text"/> is an English format string (localizable), <see cref="Args"/> fill its placeholders.</summary>
public sealed record ImportWarning(string Text, params string[] Args)
{
    public override string ToString() => string.Format(Text, Args);
}

public sealed record ImportResult(Project Project, ImmutableList<ImportWarning> Warnings);

/// <summary>
/// Converts the <c>inventory.yaml</c> of the old Python tool (legacy branch: build.py) into a project.
/// The old file has a fixed shape (fritzbox, opnsense, switch, devices, terra) and no cables: build.py drew
/// them by hand, so the cables are worked out from the switch port list. Sections the editor has no panel
/// for yet become notes. Positions are left out; the editor arranges the nodes on open.
/// </summary>
public static class LegacyInventory
{
    /// <summary>True when the text looks like an old inventory (top-level keys of the old tool).</summary>
    public static bool Looks(string text) =>
        text.Contains("fritzbox:") || text.Contains("opnsense:") || text.Contains("terra:") || text.Contains("dmz_groups:");

    public static ImportResult Import(string yaml) => new Importer().Run(yaml);

    private sealed class Importer
    {
        private readonly List<ImportWarning> _warn = [];
        private readonly List<Node> _nodes = [];
        private readonly List<Cable> _cables = [];
        private ImmutableList<Vlan> _vlans = [];
        private string _domain = "";
        private string? _nicNote;

        private void Warn(string text, params string[] args) => _warn.Add(new ImportWarning(text, args));

        private static readonly HashSet<string> Known =
        [
            "meta", "redact", "vlans", "internet", "fritzbox", "opnsense", "switch", "devices", "ssids", "remote",
            "port_forwards", "terra",
        ];

        public ImportResult Run(string yaml)
        {
            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(yaml));
            }
            catch (YamlException e)
            {
                throw new FormatException($"not valid YAML (line {e.Start.Line}): {e.InnerException?.Message ?? e.Message}", e);
            }
            catch (InvalidOperationException e)
            {
                throw new FormatException("not valid YAML: the file ends in the middle of a value", e);
            }
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new FormatException("the file is empty or not an inventory");

            foreach (var key in root.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? ""))
                if (!Known.Contains(key)) Warn("Skipped the unknown section \"{0}\".", key);

            var meta = Map(root, "meta");
            _domain = Str(meta, "domain") ?? "";
            var labels = new[] { Str(meta, "date"), Str(meta, "watermark") }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!);
            var redact = Map(root, "redact");
            var redaction = new Redaction();
            redaction = redaction with
            {
                Domain = Bool(redact, "domain") ?? redaction.Domain,
                DomainPlaceholder = Str(redact, "domain_placeholder") ?? redaction.DomainPlaceholder,
                SsidNames = Bool(redact, "ssid_names") ?? redaction.SsidNames,
            };

            _vlans = [.. Seq(root, "vlans").OfType<YamlMappingNode>().Select(v => new Vlan
            {
                Id = Str(v, "key") ?? Str(v, "id") ?? Str(v, "name") ?? "?",
                Tag = Str(v, "tag"),
                Name = Str(v, "name") ?? Str(v, "key") ?? "?",
                Subnet = Str(v, "subnet"),
                Color = Str(v, "color") ?? "#58a6ff",
                Note = Str(v, "note"),
            })];

            _nodes.Add(new TitleNode { Id = "title" });
            _nodes.Add(new VlanTableNode { Id = "networks" });
            _nodes.Add(new LegendNode { Id = "legend" });

            var internet = Internet(Map(root, "internet"));
            var fw = Firewall(Map(root, "opnsense"));
            Isp(Map(root, "fritzbox"), fw);
            var sw = Map(root, "switch");
            var devices = Devices(Map(root, "devices"), Seq(root, "ssids"));
            var server = Server(Map(root, "terra"));
            if (server is not null) devices.Add((server.Value.Key, server.Value.Name, server.Value.Id));
            Switch(sw, fw, devices);
            Remote(Map(root, "remote"), internet);
            PortForwards(Seq(root, "port_forwards"));

            var p = new Project
            {
                Meta = new Meta { Title = Str(meta, "title") ?? "My Homelab", Labels = [.. labels], Domain = Str(meta, "domain") },
                Redaction = redaction,
                Vlans = _vlans,
                Nodes = [.. _nodes],
                Cables = [.. _cables],
            };
            if (_cables.Count > 0)
                Warn("The old file has no link speeds: check the speed of each cable in the editor.");
            return new ImportResult(p, [.. _warn]);
        }

        // ---------------------------------------------------------------- sections

        private InternetNode? Internet(YamlMappingNode? m)
        {
            var speed = Map(m, "speed");
            var n = new InternetNode { Id = "internet", Down = Str(speed, "down"), Up = Str(speed, "up"), Ports = [new Port { Id = "wan" }] };
            _nodes.Add(n);
            var cloud = Seq(m, "cloud_services").OfType<YamlMappingNode>().ToList();
            if (cloud.Count > 0)
            {
                AddNote("cloud-services", "Cloud services", cloud.Select(c => Line(Str(c, "name"), Sub(Str(c, "note")))));
                Warn("Imported the cloud services as a note; a dedicated panel is planned.");
            }
            return n;
        }

        private string? Firewall(YamlMappingNode? m)
        {
            if (m is null) return null;
            var wanVlan = FindVlan("wan");
            var wanIp = Str(m, "wan_ip");
            _nicNote = Str(m, "nic_note");
            var d = Device(m, "firewall", "firewall") with
            {
                Trunk = true,
                Ports = [new Port { Id = "wan", Label = "WAN", Untagged = wanVlan, Short = wanIp }],
                Services = [.. Seq(m, "services").OfType<YamlMappingNode>().Select(s => new Service { Icon = Str(s, "icon"), Name = Str(s, "name") ?? "", Note = Sub(Str(s, "note")) })],
            };
            _nodes.Add(d);
            return d.Id;
        }

        private void Isp(YamlMappingNode? m, string? fw)
        {
            if (m is null) return;
            var wanVlan = FindVlan("wan");
            var lanSpeeds = Seq(m, "lan_ports").Select(Scalar).ToList();
            var ports = ImmutableList.CreateBuilder<Port>();
            ports.Add(new Port { Id = "cable", Label = "Cable", Type = PortType.Coax });
            for (var i = 0; i < lanSpeeds.Count; i++)
                ports.Add(new Port { Id = $"lan{i + 1}", Label = lanSpeeds[i], Untagged = wanVlan });
            var d = Device(m, "isp", "isp") with { Ports = ports.ToImmutable(), ShowPortRow = lanSpeeds.Count > 0, Vlan = Str(m, "vlan") ?? wanVlan };
            _nodes.Add(d);
            Connect("internet", "wan", d.Id, "cable", null);
            if (fw is not null && lanSpeeds.Count > 0)
            {
                var idx = int.TryParse(Str(m, "opnsense_port"), out var k) && k >= 0 && k < lanSpeeds.Count ? k : 0;
                Connect(d.Id, $"lan{idx + 1}", fw, "wan", "1G");
            }
        }

        private List<(string Key, string Name, string Id)> Devices(YamlMappingNode? m, IEnumerable<YamlNode> ssids)
        {
            var list = new List<(string, string, string)>();
            if (m is null) return list;
            var ssidList = ssids.OfType<YamlMappingNode>().Select(s => new Ssid
            {
                Name = Str(s, "name") ?? "",
                RedactedName = Str(s, "redacted"),
                Vlan = Str(s, "vlan"),
            }).ToImmutableList();
            var apDone = false;
            foreach (var (key, node) in Entries(m))
            {
                if (node is not YamlMappingNode dm) continue;
                var role = Role(Str(dm, "type"), key);
                var d = Device(dm, Ident(key), role);
                if (role == "ap" && !apDone && ssidList.Count > 0)
                {
                    d = d with { Ssids = ssidList };
                    apDone = true;
                }
                _nodes.Add(d);
                list.Add((key, d.Name, d.Id));
            }
            if (!apDone && ssidList.Count > 0)
                Warn("Found {0} SSIDs but no access point to put them on.", ssidList.Count.ToString());
            return list;
        }

        private (string Key, string Name, string Id)? Server(YamlMappingNode? m)
        {
            if (m is null) return null;
            var d = Device(m, "server", "server") with { Trunk = true };
            if (Bool(m, "trunk") is false) d = d with { Trunk = false };
            _nodes.Add(d);

            var groups = Seq(m, "dmz_groups").OfType<YamlMappingNode>().ToList();
            if (groups.Count > 0)
            {
                var zoneVlan = _vlans.FirstOrDefault(v => v.Name.Equals("DMZ", StringComparison.OrdinalIgnoreCase))?.Id ?? FindVlan("20");
                var zone = new ZoneNode
                {
                    Id = "dmz",
                    Parent = d.Id,
                    Vlan = zoneVlan,
                    Columns = 4,
                    Name = zoneVlan is not null ? _vlans.First(v => v.Id == zoneVlan).Name : "DMZ",
                };
                _nodes.Add(zone);
                var columns = Columns(groups.Select(g => Seq(g, "guests").Count()).ToList(), zone.Columns);
                for (var i = 0; i < groups.Count; i++)
                {
                    var name = Str(groups[i], "name") ?? $"Group {i + 1}";
                    var gid = Unique("g-" + Ident(name));
                    _nodes.Add(new GroupNode { Id = gid, Parent = zone.Id, Name = name, Column = columns[i] });
                    foreach (var g in Seq(groups[i], "guests").OfType<YamlMappingNode>())
                        _nodes.Add(Guest(g, gid, zoneVlan));
                }
                Warn("The DMZ groups were spread over {0} columns; drag them where you had them.", zone.Columns.ToString());
            }

            foreach (var (key, node) in Entries(Map(m, "other_guests")))
            {
                if (node is not YamlMappingNode g) continue;
                _nodes.Add(Guest(g, d.Id, null));
                var name = Str(g, "name") ?? key;
                var pools = Seq(g, "pools").OfType<YamlMappingNode>().ToList();
                if (pools.Count > 0)
                {
                    var lines = new List<string>();
                    foreach (var pool in pools)
                    {
                        lines.Add(Line(Str(pool, "name"), Str(pool, "layout"), Str(pool, "used")));
                        foreach (var grp in Seq(pool, "groups").OfType<YamlMappingNode>())
                            lines.Add("  " + Line(Str(grp, "label"), Str(grp, "sub"), Str(grp, "sub2")));
                    }
                    if (Str(g, "footer") is { } f) lines.Add(Sub(f)!);
                    AddNote("pools-" + Ident(key), $"Storage pools · {name}", lines);
                    Warn("Imported the storage pools of {0} as a note; a dedicated panel is planned.", name);
                }
                if (Str(g, "badge") is not null) Warn("Dropped the badge of {0}: add it as an icon if you want it.", name);
            }

            if (Map(m, "media_pipeline") is { } mp) MediaPipeline(mp);
            return (Str(m, "name") ?? "terra", d.Name, d.Id);
        }

        private GuestNode Guest(YamlMappingNode g, string parent, string? zoneVlan)
        {
            var name = Str(g, "name") ?? "Guest";
            var vlan = Str(g, "vlan");
            var note = Sub(Str(g, "note"));
            if (Str(g, "addons_text") is { } add) note = note is null ? add : $"{note} · {add}";
            var icons = Strs(g, "icons").ToList();
            var exposure = Str(g, "exposure");
            if (exposure is not null and not ("public" or "local"))
            {
                Warn("{0}: unknown exposure \"{1}\", left out.", name, exposure);
                exposure = null;
            }
            return new GuestNode
            {
                Id = Unique(Str(g, "id") is { } vmid ? $"ct-{vmid}" : Ident(name)),
                Parent = parent,
                Name = name,
                GuestKind = Str(g, "kind") ?? "CT",
                Vmid = int.TryParse(Str(g, "id"), out var v) ? v : null,
                Ip = Str(g, "ip"),
                Vlan = vlan == zoneVlan ? null : vlan,
                Icons = [.. icons],
                Note = note,
                Host = Str(g, "host"),
                Internal = Str(g, "internal"),
                Exposure = exposure,
                Docker = Bool(g, "docker") ?? false,
                Apps = [.. Seq(g, "apps").OfType<YamlMappingNode>().Select(a => new GuestApp
                {
                    Icon = Str(a, "icon"), Name = Str(a, "name") ?? "", Host = Str(a, "host"), Note = Sub(Str(a, "note")),
                })],
            };
        }

        private void MediaPipeline(YamlMappingNode mp)
        {
            var lines = new List<string>();
            foreach (var (_, n) in Entries(Map(mp, "nodes")))
                if (n is YamlMappingNode m) lines.Add(Line(Str(m, "name"), Str(m, "ip"), Str(m, "sub")));
            foreach (var a in Seq(mp, "arrs").OfType<YamlMappingNode>())
                lines.Add(Line(Str(a, "name"), Str(a, "ip")));
            foreach (var (_, s) in Entries(Map(mp, "shares")))
                if (s is YamlMappingNode m) lines.Add(Line(Str(m, "name"), Str(m, "pool"), Str(m, "mounts")));
            AddNote("media-pipeline", "Media pipeline", lines);
            Warn("Imported the media pipeline as a note; a dedicated panel is planned.");
        }

        private void Switch(YamlMappingNode? m, string? fw, List<(string Key, string Name, string Id)> devices)
        {
            if (m is null) return;
            var ports = new List<Port>();
            var links = new List<(string Port, string To, Port P)>();
            foreach (var pm in Seq(m, "ports").OfType<YamlMappingNode>())
            {
                var id = Str(pm, "name") ?? $"port{ports.Count + 1}";
                var p = new Port
                {
                    Id = id,
                    Label = PortLabel(id),
                    Type = id.StartsWith("sfp", StringComparison.OrdinalIgnoreCase) ? PortType.Sfp : PortType.Rj45,
                    Untagged = Str(pm, "untagged"),
                    Tagged = [.. Strs(pm, "tagged")],
                };
                ports.Add(p);
                if (Str(pm, "to") is { } to) links.Add((id, to, p));
            }
            var sw = Device(m, "switch", "switch") with { Trunk = true, ShowPortRow = true, Ports = [.. ports] };
            _nodes.Add(sw);

            var fwName = fw is null ? null : ((DeviceNode)_nodes.First(n => n.Id == fw)).Name;
            var lacp = 0;
            var skipped = new List<string>();
            foreach (var (port, to, p) in links)
            {
                if (fw is not null && to.Equals(fwName, StringComparison.OrdinalIgnoreCase))
                {
                    lacp++;
                    var fwPort = AddPort(fw, "lacp", p, false);
                    Connect(sw.Id, port, fw, fwPort, "2.5G");
                    continue;
                }
                var target = devices.FirstOrDefault(d => d.Name.Equals(to, StringComparison.OrdinalIgnoreCase) || d.Key.Equals(to, StringComparison.OrdinalIgnoreCase));
                if (target.Id is null)
                {
                    skipped.Add($"{port} → {to}");
                    continue;
                }
                var sfp = p.Type == PortType.Sfp;
                var tp = AddPort(target.Id, sfp ? "sfp" : "eth", p, sfp);
                Connect(sw.Id, port, target.Id, tp, sfp ? "10G" : null);
            }
            if (lacp >= 2)
            {
                var label = _nicNote is { } nn && nn.Contains("LACP", StringComparison.OrdinalIgnoreCase) ? nn : "LACP";
                var first = _cables.First(c => c.B.Node == fw && c.B.Port.StartsWith("lacp"));
                _cables[_cables.IndexOf(first)] = first with { Label = label }; // one label for the bundle
            }
            if (skipped.Count > 0)
                Warn("No device found for these switch ports, left them empty: {0}", string.Join(", ", skipped));
        }

        private void Remote(YamlMappingNode? m, InternetNode? internet)
        {
            if (m is null) return;
            var d = new DeviceNode
            {
                Id = "remote",
                Role = "other",
                Name = Str(m, "name") ?? "Remote access",
                Type = "remote",
                Model = Sub(Str(m, "note")),
                Vlan = FindVlan("vpn"),
                Ports = [new Port { Id = "vpn" }],
            };
            _nodes.Add(d);
            if (internet is null) return;
            var i = _nodes.IndexOf(internet);
            _nodes[i] = internet with { Ports = internet.Ports.Add(new Port { Id = "remote" }) };
            _cables.Add(new Cable { Id = Unique("remote-internet"), A = new PortRef("remote", "vpn"), B = new PortRef("internet", "remote"), Style = CableStyle.Logical });
        }

        private void PortForwards(IEnumerable<YamlNode> list)
        {
            var rows = list.OfType<YamlMappingNode>()
                .Select(f => $"{Str(f, "port")} {Str(f, "proto")} → {Str(f, "to")}" + (Str(f, "what") is { } w ? $" · {Sub(w)}" : ""))
                .ToList();
            if (rows.Count == 0) return;
            AddNote("port-forwards", "Open to the internet", rows);
            Warn("Imported the port forwards as a note; a dedicated panel is planned.");
        }

        // ---------------------------------------------------------------- helpers

        private DeviceNode Device(YamlMappingNode m, string id, string role)
        {
            var icons = Strs(m, "icons").ToList();
            var ip = Str(m, "ip");
            return new DeviceNode
            {
                Id = Unique(id),
                Role = role,
                Name = Str(m, "name") ?? id,
                Type = Str(m, "type") ?? role,
                Model = Str(m, "model"),
                Ip = ip,
                Host = Str(m, "host"),
                Internal = Str(m, "internal"),
                Os = Str(m, "os"),
                Config = Str(m, "config"),
                Icons = [.. icons],
                Vlan = Str(m, "vlan") ?? VlanForIp(ip),
                Trunk = Bool(m, "trunk") ?? false,
                Hardware = [.. Seq(m, "hw").OfType<YamlMappingNode>().Select(h => new HardwareItem
                {
                    Icon = Str(h, "icon"), Label = Str(h, "label") ?? "", Value = Str(h, "value") ?? "", Sub = Str(h, "sub"),
                })],
            };
        }

        /// <summary>Adds a port mirroring the switch port's VLANs to a device; returns its id.</summary>
        private string AddPort(string nodeId, string prefix, Port like, bool sfp)
        {
            var i = _nodes.FindIndex(n => n.Id == nodeId);
            var d = (DeviceNode)_nodes[i];
            var start = prefix == "lacp" ? 1 : 0;
            var n = start;
            while (d.Ports.Any(p => p.Id == $"{prefix}{n}")) n++;
            var id = $"{prefix}{n}";
            _nodes[i] = d with
            {
                Ports = d.Ports.Add(new Port { Id = id, Type = sfp ? PortType.Sfp : PortType.Rj45, Untagged = like.Untagged, Tagged = like.Tagged }),
            };
            return id;
        }

        private void Connect(string a, string ap, string b, string bp, string? speed)
        {
            var c = new Cable { Id = Unique($"{a}-{b}"), A = new PortRef(a, ap), B = new PortRef(b, bp) };
            _cables.Add(speed is null ? c : c with { Speed = speed });
        }

        private void AddNote(string id, string title, IEnumerable<string> lines)
        {
            _nodes.Add(new NoteNode { Id = Unique(id), Text = string.Join("\n", new[] { title }.Concat(lines)), Size = 14 });
        }

        private string Unique(string id)
        {
            id = string.IsNullOrEmpty(id) ? "node" : id;
            var taken = _nodes.Select(n => n.Id).Concat(_cables.Select(c => c.Id)).ToHashSet();
            if (!taken.Contains(id)) return id;
            var n = 2;
            while (taken.Contains($"{id}-{n}")) n++;
            return $"{id}-{n}";
        }

        private string? FindVlan(string id) => _vlans.Any(v => v.Id == id) ? id : null;

        private string? VlanForIp(string? ip)
        {
            if (ip is null || !IPAddress.TryParse(ip.Split(' ', '/')[0], out var addr)) return null;
            foreach (var v in _vlans)
                if (v.Subnet is { } s && IPNetwork.TryParse(s, out var net) && net.Contains(addr)) return v.Id;
            return null;
        }

        private string? Sub(string? s) => s?.Replace("{domain}", string.IsNullOrEmpty(_domain) ? "example.com" : _domain);

        private static string Line(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        private static string PortLabel(string id)
        {
            var digits = new string(id.SkipWhile(c => !char.IsDigit(c)).ToArray());
            if (digits.Length == 0) return id;
            return id.StartsWith("sfp", StringComparison.OrdinalIgnoreCase) ? $"SFP+{digits}" : digits;
        }

        private static string Role(string? type, string key)
        {
            var t = (type ?? key).ToLowerInvariant();
            if (t.Contains("workstation") || t.Contains("desktop") || t.Contains("pc")) return "workstation";
            if (t.Contains("kvm")) return "kvm";
            if (t.Contains("access point") || t == "ap") return "ap";
            if (t.Contains("coordinator") || t.Contains("iot") || t.Contains("zigbee")) return "iot";
            if (t.Contains("nas")) return "nas";
            if (t.Contains("server")) return "server";
            if (t.Contains("switch")) return "switch";
            if (t.Contains("firewall") || t.Contains("router")) return "firewall";
            return "other";
        }

        /// <summary>Spreads groups (by guest count, in order) over the zone columns.</summary>
        private static List<int> Columns(List<int> sizes, int columns)
        {
            var total = sizes.Sum();
            var target = Math.Max(1, (int)Math.Ceiling(total / (double)columns));
            var result = new List<int>();
            int col = 0, fill = 0;
            foreach (var s in sizes)
            {
                if (fill > 0 && fill + s > target && col < columns - 1)
                {
                    col++;
                    fill = 0;
                }
                result.Add(col);
                fill += s;
            }
            return result;
        }

        private static string Ident(string s)
        {
            var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
            var id = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
            return id.Length == 0 ? "node" : id;
        }

        private static YamlNode? Get(YamlMappingNode? m, string key) =>
            m is not null && m.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v : null;

        private static YamlMappingNode? Map(YamlMappingNode? m, string key) => Get(m, key) as YamlMappingNode;

        private static IEnumerable<YamlNode> Seq(YamlMappingNode? m, string key) =>
            Get(m, key) is YamlSequenceNode s ? s.Children : [];

        private static IEnumerable<(string, YamlNode)> Entries(YamlMappingNode? m) =>
            m is null ? [] : m.Children.Select(kv => (((YamlScalarNode)kv.Key).Value ?? "", kv.Value));

        private static string Scalar(YamlNode n) => n is YamlScalarNode s ? s.Value ?? "" : "";

        private static string? Str(YamlMappingNode? m, string key) =>
            Get(m, key) is YamlScalarNode { Value: { Length: > 0 } v } s && !(s.Style == ScalarStyle.Plain && v is "~" or "null") ? v : null;

        private static IEnumerable<string> Strs(YamlMappingNode? m, string key) => Get(m, key) switch
        {
            YamlSequenceNode s => s.Children.Select(Scalar).Where(x => x.Length > 0),
            YamlScalarNode { Value: { Length: > 0 } v } => [v],
            _ => [],
        };

        private static bool? Bool(YamlMappingNode? m, string key) => Str(m, key)?.ToLowerInvariant() switch
        {
            "true" or "yes" or "on" => true,
            "false" or "no" or "off" => false,
            _ => null,
        };
    }
}
