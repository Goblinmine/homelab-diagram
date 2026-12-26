using System.Collections.Immutable;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

/// <summary>Something the import could not carry over one to one. <see cref="Text"/> is an English format string (localizable), <see cref="Args"/> fill its placeholders.</summary>
public sealed record ImportWarning(string Text, params string[] Args)
{
    /// <summary>The last of <see cref="Args"/> when it is a refusal's text: the same, to be shown in the editor's language.</summary>
    public ErrorText? Cause { get; init; }

    public override string ToString() => string.Format(Text, Args);
}

public sealed record ImportResult(Project Project, ImmutableList<ImportWarning> Warnings);

/// <summary>
/// Converts the <c>inventory.yaml</c> of the old Python tool (legacy branch: build.py) into a project.
/// The old file has a fixed shape (fritzbox, opnsense, switch, devices, terra) and no cables: build.py drew
/// them by hand, so the cables are worked out from the port lists and the internet → ISP box → firewall chain.
/// Most people who used the old tool rewrote that shape, so anything else that looks like a device (a
/// <c>name</c> plus an IP, model, OS or type), alone or in a list, becomes a device too, with its guests, apps and
/// storage pools as items; those guesses are listed in the warnings. Cloud services become cloud hosts next to the
/// internet. Port forwards, the media pipeline, backups, mounts and Wi-Fi or wired hosts become links where they name
/// something in the file (LegacyInventory.Links.cs). What names nothing, and sections the editor has no panel for, become
/// notes; details it has no place for become fields.
/// Positions are left out; the editor arranges the nodes on open.
/// </summary>
public static partial class LegacyInventory
{
    /// <summary>
    /// True when the text looks like an old inventory: a section of the old tool, or something device-like.
    /// Broken YAML counts when it has an old section, so <see cref="Import"/> can say where it breaks.
    /// </summary>
    public static bool Looks(string text)
    {
        YamlMappingNode? root;
        try
        {
            root = Parse(text);
        }
        catch (FormatException)
        {
            return OldSectionLine().IsMatch(text);
        }
        return root is not null && Recognised(root);
    }

    /// <summary>Converts the file. Throws <see cref="FormatException"/> for broken YAML or a file that isn't an inventory.</summary>
    public static ImportResult Import(string yaml) => new Importer().Run(yaml);

    private static ImportException NotAnInventory() =>
        new ImportException("this does not look like an inventory.yaml of the old tool: it has none of its sections (meta, vlans, devices, opnsense, terra …) and nothing with a name and an IP, model, OS or type");

    private static YamlMappingNode? Parse(string yaml)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(yaml));
        }
        catch (YamlException e)
        {
            throw new ImportException("not valid YAML (line {0}): {1}", e.Start.Line, e.InnerException?.Message ?? e.Message);
        }
        catch (InvalidOperationException)
        {
            throw new ImportException("not valid YAML: the file ends in the middle of a value");
        }
        return stream.Documents.Count > 0 ? stream.Documents[0].RootNode as YamlMappingNode : null;
    }

    /// <summary>Has a section of the old tool or anything the structural fallback would turn into a device.</summary>
    private static bool Recognised(YamlMappingNode root)
    {
        foreach (var (key, value) in Entries(root))
        {
            switch (key)
            {
                case "fritzbox" or "opnsense" or "terra" or "switch" when value is YamlMappingNode:
                case "devices" when value is YamlMappingNode or YamlSequenceNode:
                case "meta" when value is YamlMappingNode m && (Str(m, "title") ?? Str(m, "domain")) is not null:
                case "vlans" or "networks" when NetworkItems(value).Any(n => n.M.Children.Count > 0 && (Str(n.M, "subnet") ?? Str(n.M, "key")) is not null):
                    return true;
            }
            if (HasDevices(value)) return true;
        }
        return false;
    }

    [GeneratedRegex(@"^(fritzbox|opnsense|terra|vlans|networks|devices|meta):", RegexOptions.Multiline)]
    private static partial Regex OldSectionLine();

    private sealed partial class Importer
    {
        private readonly List<ImportWarning> _warn = [];
        private readonly List<Node> _nodes = [];
        private readonly List<Link> _cables = [];
        private ImmutableList<Vlan> _vlans = [];
        private string _domain = "";
        private string? _nicNote;
        private string? _fwId;
        /// <summary>The YAML key each device came from (matching cable targets by key).</summary>
        private readonly Dictionary<string, string> _keys = [];
        /// <summary>Ports that name the device on their other end ("to"), cabled once every device exists.</summary>
        private readonly List<Declared> _declared = [];
        /// <summary>ISP box ports from the old fritzbox section: the coax uplink and the LAN port the firewall uses.</summary>
        private (string Id, string Uplink, string? Lan, string? Speed)? _isp;
        private readonly SortedSet<string> _unknownNets = new(StringComparer.Ordinal);

        private sealed record Declared(string Node, string Port, string To, string? Speed, bool FromSwitch);

        private void Warn(string text, params string[] args) => _warn.Add(new ImportWarning(text, args));

        /// <summary>Top-level sections of the old file read by name; everything else goes to the structural fallback.</summary>
        private static readonly HashSet<string> Known =
        [
            "meta", "redact", "vlans", "networks", "internet", "fritzbox", "opnsense", "switch", "devices", "ssids", "remote",
            "port_forwards", "public_routes", "terra",
        ];

        public ImportResult Run(string yaml)
        {
            var root = Parse(yaml) ?? throw (string.IsNullOrWhiteSpace(yaml) ? new ImportException("the file is empty") : NotAnInventory());
            if (!Recognised(root)) throw NotAnInventory();

            var meta = Map(root, "meta");
            _domain = Str(meta, "domain") ?? "";
            var labels = new[] { Str(meta, "subtitle"), Str(meta, "date"), Str(meta, "watermark") }
                .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!);
            var redact = Map(root, "redact");
            var redaction = new Redaction();
            redaction = redaction with
            {
                Domain = Bool(redact, "domain") ?? redaction.Domain,
                DomainPlaceholder = Str(redact, "domain_placeholder") ?? redaction.DomainPlaceholder,
                SsidNames = Bool(redact, "ssid_names") ?? redaction.SsidNames,
            };

            _vlans = Networks(root);

            _nodes.Add(new TitleNode { Id = "title" });
            _nodes.Add(new VlanTableNode { Id = "networks" });
            _nodes.Add(new LegendNode { Id = "legend" });

            var internet = Get(root, "internet") is { } inet ? Internet(inet as YamlMappingNode) : null;
            Firewall(Map(root, "opnsense"));
            Isp(Map(root, "fritzbox"));
            Switch(Map(root, "switch"));
            Devices(Get(root, "devices"));
            Server(Map(root, "terra"));
            Fallback(root);
            Ssids(Seq(root, "ssids"));
            OverlayNetworks();
            Cabling(internet);
            Remote(Map(root, "remote"), internet);
            Later();
            SpeedReport();
            PortForwards(Seq(root, "port_forwards").Concat(Seq(root, "public_routes")), internet);
            Chains();
            Report();

            var p = new Project
            {
                Meta = new Meta
                {
                    Title = Str(meta, "title") ?? Str(root, "title") ?? "My Homelab",
                    Labels = [.. labels],
                    Domain = Str(meta, "domain"),
                },
                Redaction = redaction,
                Vlans = _vlans,
                Nodes = [.. _nodes.Select(WithTemplate)],
                Links = [.. _cables],
            };
            return new ImportResult(Commands.Dhcp.Sync(Commands.ProjectSsids.Sync(p)), [.. _warn]);
        }

        /// <summary>A device with the built-in template of its role and tab text (the role's when the text is its own), as if
        /// it had been made from it: the panel's Type shows it and the panel hides what that kind of device doesn't need.</summary>
        private static Node WithTemplate(Node n) =>
            n is DeviceNode { Template: null } d && Templates.TemplateSet.BuiltIn.Current(d) is { Node: DeviceNode f } t
                ? d with { Template = t.Id, Hide = f.Hide }
                : n;

        // ---------------------------------------------------------------- networks

        private static readonly string[] Palette = ["#58a6ff", "#f0883e", "#bc8cff", "#3fb950", "#e3b341", "#39c5cf", "#f85149", "#f778ba"];

        /// <summary><c>vlans:</c> or <c>networks:</c>, as a list or as a mapping by id; a single <c>network:</c> with a subnet.</summary>
        private ImmutableList<Vlan> Networks(YamlMappingNode root)
        {
            var list = new List<Vlan>();
            var section = Get(root, "vlans") is not null ? "vlans" : "networks";
            var items = NetworkItems(Get(root, section)).ToList();
            foreach (var (key, v) in items)
            {
                var vlanNo = Str(v, "vlan");
                var id = Str(v, "key") ?? Str(v, "id") ?? key ?? vlanNo ?? Str(v, "name");
                if (id is null) continue;
                if (list.Any(x => x.Id == id)) id = $"{id}-{list.Count + 1}";
                var tag = Str(v, "tag") ?? (int.TryParse(vlanNo ?? id, out var n) && n is > 0 and < 4095 ? $"VLAN {n}" : null);
                list.Add(new Vlan
                {
                    Id = id,
                    Tag = tag,
                    Name = Str(v, "name") ?? key ?? id,
                    Subnet = Str(v, "subnet") ?? Str(v, "cidr"),
                    Color = Str(v, "color") ?? Palette[list.Count % Palette.Length],
                    Note = Sub(Str(v, "note")),
                });
            }
            if (items.Count > list.Count)
                Warn("Skipped {0} networks without a key, id or name.", (items.Count - list.Count).ToString());
            if (list.Count == 0 && Get(root, section) is YamlNode { } raw && raw is not YamlMappingNode { Children.Count: 0 } and not YamlSequenceNode { Children.Count: 0 })
                Warn("Could not read the \"{0}\" section: expected a list of networks with key, name and subnet.", section);
            if (list.Count == 0 && Map(root, "network") is { } one && (Str(one, "subnet") ?? Str(one, "cidr")) is { } subnet)
                list.Add(new Vlan
                {
                    Id = "lan",
                    Name = Str(one, "name") ?? "LAN",
                    Tag = Str(one, "tag"),
                    Subnet = subnet,
                    Color = Palette[0],
                    Note = Sub(Str(one, "note")),
                });
            return [.. list];
        }

        /// <summary>A network id from the file's text: its id, or a network's name or tag. Unknown ones are reported once.</summary>
        private string? Net(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (_vlans.Any(v => v.Id == text)) return text;
            var hit = _vlans.FirstOrDefault(v => v.Id.Equals(text, StringComparison.OrdinalIgnoreCase)
                                                || v.Name.Equals(text, StringComparison.OrdinalIgnoreCase)
                                                || (v.Tag is { } t && (t.Equals(text, StringComparison.OrdinalIgnoreCase) || t == $"VLAN {text}")));
            if (hit is not null) return hit.Id;
            _unknownNets.Add(text);
            return null;
        }

        private string? FindVlan(string id) => _vlans.Any(v => v.Id == id) ? id : null;

        // ---------------------------------------------------------------- old sections

        private InternetNode Internet(YamlMappingNode? m)
        {
            var speed = Map(m, "speed");
            var n = new InternetNode
            {
                Id = "internet",
                Note = Sub(Str(m, "note")) ?? Str(m, "isp") ?? Str(m, "provider"),
                Down = Str(speed, "down") ?? Str(m, "down"),
                Up = Str(speed, "up") ?? Str(m, "up"),
                Ports = [new Port { Id = "wan" }],
            };
            if (m is not null) n = Extras(n, m, InternetKeys);
            _nodes.Add(n);
            Cloud(Seq(m, "cloud_services"));
            return n;
        }

        private static readonly HashSet<string> InternetKeys = ["speed", "note", "isp", "provider", "down", "up", "cloud_services"];

        /// <summary>Cloud services (DNS provider, off-site backup, VPN coordination…): a cloud host each, placed next to the internet.</summary>
        private void Cloud(IEnumerable<YamlNode> list)
        {
            foreach (var c in list)
            {
                var m = c as YamlMappingNode;
                var name = m is null ? Scalar(c) : Name(m) ?? Str(m, "service");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var d = new DeviceNode
                {
                    Id = Unique(Ident(name)),
                    Role = "cloud",
                    Name = name,
                    Type = Str(m, "type") ?? "cloud",
                    Ip = m is null ? null : Ip(m),
                    Host = HostPart(Str(m, "host")),
                    Config = Sub(Str(m, "note") ?? Str(m, "role") ?? Str(m, "description")),
                    Icons = m is null ? [] : Icons(m),
                };
                _nodes.Add(m is null ? d : Extras(d, m, CloudKeys));
            }
        }

        private static readonly HashSet<string> CloudKeys = ["name", "service", "type", "ip", "address", "host", "note", "role", "description", "icon", "icons"];

        private void Firewall(YamlMappingNode? m)
        {
            if (m is null) return;
            var wanVlan = FindVlan("wan");
            var wanIp = Str(m, "wan_ip");
            _nicNote = Str(m, "nic_note");
            var d = Device(m, "firewall", "firewall") with
            {
                Trunk = Bool(m, "trunk") ?? true,
                Ports = [new Port { Id = "wan", Label = "WAN", Untagged = wanVlan, Short = wanIp }],
            };
            AddNode(d, "opnsense", m);
            _fwId = d.Id;
        }

        private void Isp(YamlMappingNode? m)
        {
            if (m is null) return;
            var wanVlan = FindVlan("wan");
            var lanSpeeds = Seq(m, "lan_ports").Select(Scalar).ToList();
            var ports = ImmutableList.CreateBuilder<Port>();
            ports.Add(new Port { Id = "cable", Label = "Cable", Type = PortType.Coax });
            for (var i = 0; i < lanSpeeds.Count; i++)
                ports.Add(new Port { Id = $"lan{i + 1}", Label = lanSpeeds[i], Untagged = wanVlan });
            var d = Device(m, "isp", "isp") with { Ports = ports.ToImmutable(), ShowPortRow = lanSpeeds.Count > 0, Vlan = Net(Str(m, "vlan")) ?? wanVlan };
            AddNode(d, "fritzbox", m);
            string? lan = null, speed = null;
            if (lanSpeeds.Count > 0)
            {
                var idx = int.TryParse(Str(m, "opnsense_port"), out var k) && k >= 0 && k < lanSpeeds.Count ? k : 0;
                lan = $"lan{idx + 1}";
                speed = Speed(lanSpeeds[idx]);
            }
            _isp = (d.Id, "cable", lan, speed);
        }

        private void Switch(YamlMappingNode? m)
        {
            if (m is null) return;
            var d = Device(m, "switch", "switch") with { Trunk = Bool(m, "trunk") ?? true, ShowPortRow = true };
            var (ports, links) = PortList(Get(m, "ports"));
            d = d with { Ports = ports };
            AddNode(d, "switch", m);
            foreach (var (port, to, speed) in links) _declared.Add(new Declared(d.Id, port, to, speed, true));
        }

        /// <summary>The old <c>devices:</c> mapping (key → device), or a list of devices.</summary>
        private void Devices(YamlNode? node)
        {
            var items = node switch
            {
                YamlMappingNode m => Entries(m).Where(e => e.Value is YamlMappingNode).Select(e => (Key: e.Key, M: (YamlMappingNode)e.Value)).ToList(),
                YamlSequenceNode s => s.Children.OfType<YamlMappingNode>().Where(x => Name(x) is not null).Select(x => (Key: ItemKey(x)!, M: x)).ToList(),
                _ => [],
            };
            var total = node switch { YamlMappingNode m => m.Children.Count, YamlSequenceNode s => s.Children.Count, _ => 0 };
            foreach (var (key, dm) in items) AddDevice(dm, key, "devices", null);
            if (total > items.Count)
                Warn("Skipped {0} entries under \"devices\" that are not devices (a device needs at least a name).", (total - items.Count).ToString());
        }

        private void Server(YamlMappingNode? m)
        {
            if (m is null) return;
            var d = Device(m, "server", "server") with { Trunk = Bool(m, "trunk") ?? true };
            AddNode(d, "terra", m);

            var groups = Seq(m, "dmz_groups").OfType<YamlMappingNode>().ToList();
            if (groups.Count > 0)
            {
                // the old tool always drew the DMZ in VLAN 20; use the network called DMZ instead of guessing by id
                var dmz = _vlans.FirstOrDefault(v => v.Name.Contains("DMZ", StringComparison.OrdinalIgnoreCase) || v.Id.Equals("dmz", StringComparison.OrdinalIgnoreCase));
                if (dmz is null)
                    Warn("The file has no network called DMZ, so the DMZ zone has none: pick its network in the editor.");
                var (_, cols) = GuestZone(d.Id, "dmz", dmz?.Name ?? "DMZ", dmz?.Id, groups, 4);
                Warn("The DMZ groups were spread over {0} columns; drag them where you had them.", cols.ToString());
            }

            foreach (var (key, node) in Entries(Map(m, "other_guests")))
            {
                if (node is not YamlMappingNode g) continue;
                var item = Item(g, d.Id, null);
                _nodes.Add(item);
                GuestPools(g, item.Id);
            }

            if (Get(m, "media_pipeline") is { } mp) _chains.Add(("Media pipeline", mp));
            Content(d.Id, m, skipGroups: true);
        }

        /// <summary>A zone in a device with one group per entry (heading + item chips), spread over the columns by size.</summary>
        private (int Guests, int Columns) GuestZone(string deviceId, string id, string name, string? vlan, List<YamlMappingNode> groups, int maxColumns, string? defaultKind = null)
        {
            var cols = Math.Clamp(groups.Count, 1, maxColumns);
            var zone = new ZoneNode { Id = Unique(id), Parent = deviceId, Vlan = vlan, Columns = cols, Name = name };
            _nodes.Add(zone);
            var columns = Columns(groups.Select(g => Seq(g, "guests").Count()).ToList(), cols);
            var count = 0;
            for (var i = 0; i < groups.Count; i++)
            {
                var gname = Name(groups[i]) ?? $"Group {i + 1}";
                var gid = Unique("g-" + Ident(gname));
                _nodes.Add(new GroupNode { Id = gid, Parent = zone.Id, Name = gname, Column = columns[i] });
                foreach (var g in Seq(groups[i], "guests").OfType<YamlMappingNode>())
                {
                    var item = Item(g, gid, vlan, defaultKind: defaultKind);
                    _nodes.Add(item);
                    GuestPools(g, item.Id);
                    count++;
                }
            }
            return (count, cols);
        }

        /// <summary>
        /// The storage pools or volumes of a guest (a TrueNAS VM) as POOL items inside it, as the old tool drew them in its card;
        /// its footer goes to the end of its note (a note too long for the header is drawn under the pools).
        /// </summary>
        private void GuestPools(YamlMappingNode g, string guestId)
        {
            var pools = Seq(g, "pools").Concat(Seq(g, "volumes")).OfType<YamlMappingNode>().ToList();
            if (pools.Count == 0) return;
            var at = _nodes.FindIndex(n => n.Id == guestId);
            if (at < 0 || _nodes[at] is not ItemNode guest) return;
            if (Sub(Str(g, "footer")) is { } footer)
                _nodes[at] = guest with { Note = string.IsNullOrWhiteSpace(guest.Note) ? footer : $"{guest.Note} · {footer}" };
            foreach (var pool in pools) _nodes.Add(Pool(pool, guestId));
        }

        /// <summary>
        /// Storage pools or volumes (old: <c>pools</c> with disk groups; forks: <c>volumes</c> with shares) of a device as POOL
        /// items in a "Storage" zone of it (a guest's pools go inside the guest: <see cref="GuestPools"/>). <paramref name="hostId"/>
        /// null = the NAS (else the server). Without any, they become a note as before.
        /// </summary>
        private void Pools(YamlMappingNode g, string? hostId, string? from)
        {
            var pools = Seq(g, "pools").Concat(Seq(g, "volumes")).OfType<YamlMappingNode>().ToList();
            if (pools.Count == 0) return;
            var footer = Sub(Str(g, "footer"));
            var devices = _nodes.OfType<DeviceNode>().ToList();
            var guessed = hostId is null;
            hostId ??= (devices.FirstOrDefault(d => d.Role == "nas") ?? devices.FirstOrDefault(d => d.Role == "server"))?.Id;
            if (hostId is null)
            {
                var lines = pools.Select(pool => Line(Name(pool), Str(pool, "layout") ?? Str(pool, "size"), Str(pool, "used"))).ToList();
                if (footer is not null) lines.Add(footer);
                AddNote("pools", $"Storage pools · {from ?? "storage"}", lines);
                Warn("Imported the storage pools as a note: there is no NAS or server to put them in.");
                return;
            }
            var host = devices.First(d => d.Id == hostId);
            var name = guessed || from is null || from == host.Name ? "Storage" : $"Storage · {from}";
            var cols = Math.Min(2, pools.Count);
            var zone = new ZoneNode { Id = Unique($"{hostId}-storage"), Parent = hostId, Name = name, Columns = cols, Note = footer is null ? null : $"{name} · {footer}" };
            _nodes.Add(zone);
            for (var i = 0; i < pools.Count; i++)
                _nodes.Add(Pool(pools[i], zone.Id) with { Column = i % cols });
            if (guessed)
                Warn("The storage pools under \"{0}\" are items in a Storage zone on {1}: move them if they belong elsewhere.", from ?? "storage", host.Name);
            else if (from is not null && from != host.Name)
                Warn("The storage pools of {0} are items in a Storage zone on {1}: move them if you like.", from, host.Name);
        }

        /// <summary>
        /// A pool or volume. Its disk groups become the pool's vdevs (kind, count, "data · RAIDZ1" as role and layout, the
        /// model, the last line as the note), pct and the used text ("48 % used · 44.2 TiB free · 85.6 TiB usable") how full it
        /// is, layout the summary; datasets and shares are rows. A pool with none of those keeps its layout or size and its use
        /// as the note, as before.
        /// </summary>
        private ItemNode Pool(YamlMappingNode pool, string parent)
        {
            var name = Name(pool) ?? "Pool";
            var rows = new List<ItemRow>();
            foreach (var s in Seq(pool, "datasets").Concat(Seq(pool, "shares")))
                rows.Add(s is YamlMappingNode sm
                    ? new ItemRow { Name = Name(sm) ?? Str(sm, "path") ?? "", Note = Sub(Str(sm, "note") ?? Str(sm, "protocol") ?? Str(sm, "export")) }
                    : new ItemRow { Name = Scalar(s) });
            var vdevs = Seq(pool, "groups").OfType<YamlMappingNode>().Select(Vdev).ToList();
            var used = UsedParts(Str(pool, "used"));
            var pct = Percent(Str(pool, "pct")) ?? used.Percent;
            PoolInfo? info = null;
            string note;
            if (vdevs.Count > 0 || pct is not null || used.Free is not null || used.Usable is not null)
            {
                info = new PoolInfo
                {
                    UsedPercent = pct,
                    WarnPercent = Percent(Str(pool, "warn")),
                    Free = used.Free,
                    Usable = used.Usable ?? Str(pool, "size"),
                    Vdevs = [.. vdevs],
                };
                // the summary only when it says something the disks don't ("7 HDD + 2 SSD" is what they count to)
                var layout = Str(pool, "layout");
                if (layout is not null && !layout.Equals(info.Summary, StringComparison.OrdinalIgnoreCase)) info = info with { Layout = layout };
                note = used.Other;
            }
            else note = Line(Str(pool, "layout") ?? Str(pool, "size"), Str(pool, "used"));
            var item = new ItemNode
            {
                Id = Unique("pool-" + Ident(name)),
                Parent = parent,
                Name = name,
                Type = "POOL",
                Icons = Icons(pool) is { Count: > 0 } icons ? icons : ["glyph-pool"],
                Note = note.Length > 0 ? Sub(note) : null,
                Rows = [.. rows.Where(r => r.Name.Length > 0)],
                Pool = info,
            };
            return Extras(item, pool, PoolKeys);
        }

        /// <summary>"48" or "48 %" as a number; null when it is none from 0 to 100.</summary>
        private static double? Percent(string? s) => double.TryParse(s?.TrimEnd('%', ' '), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100 ? v : null;

        private static readonly HashSet<string> PoolKeys = ["name", "hostname", "layout", "size", "used", "pct", "warn", "groups", "datasets", "shares", "icon", "icons"];

        /// <summary>
        /// An old disk group as a vdev: kind (hdd, ssd, nvme), count, label "data · RAIDZ1" (role · layout; a label that is only
        /// a layout, "mirror", is the layout), sub as the model without a leading "7× " that repeats the count, sub2 as the note.
        /// </summary>
        private static PoolVdev Vdev(YamlMappingNode g)
        {
            var count = Math.Clamp(Number(Str(g, "count")) ?? 1, 1, Commands.Command.MaxDisks);
            var kind = (Str(g, "kind") ?? Str(g, "type") ?? "").Trim().ToLowerInvariant() switch
            {
                "nvme" or "m.2" or "m2" => DiskKind.Nvme,
                "ssd" or "sata ssd" => DiskKind.Ssd,
                _ => DiskKind.Hdd,
            };
            string? role = null, layout = null;
            var parts = (Str(g, "label") ?? Name(g) ?? "").Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 1 && LayoutWord().IsMatch(parts[0])) layout = parts[0];
            else if (parts.Length > 0)
            {
                role = parts[0];
                layout = parts.Length > 1 ? string.Join(" · ", parts[1..]) : null;
            }
            var model = Str(g, "sub")?.Trim();
            if (model is not null && CountPrefix().Match(model) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) && n == count)
                model = model[m.Length..].Trim();
            var vdev = new PoolVdev
            {
                Role = role,
                Layout = layout,
                Disk = kind,
                Count = count,
                Model = string.IsNullOrEmpty(model) ? null : model,
                Note = Str(g, "sub2")?.Trim(),
            };
            // "1 disk may fail" is what the layout says anyway: left out, it follows a change of the layout
            var derived = vdev.DisksMayFail switch { null => null, 0 => "no redundancy", 1 => "1 disk may fail", var k => $"{k} disks may fail" };
            return vdev.Note is not null && vdev.Note.Equals(derived, StringComparison.OrdinalIgnoreCase) ? vdev with { Note = null } : vdev;
        }

        /// <summary>The old used text, "48 % used · 44.2 TiB free · 85.6 TiB usable": its percent, free and usable parts, and what
        /// else it says (kept as the note).</summary>
        private static (double? Percent, string? Free, string? Usable, string Other) UsedParts(string? used)
        {
            if (string.IsNullOrWhiteSpace(used)) return (null, null, null, "");
            double? pct = null;
            string? free = null, usable = null;
            var rest = new List<string>();
            foreach (var part in used.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (UsedPercentPart().Match(part) is { Success: true } pm && double.TryParse(pm.Groups[1].Value.Replace(',', '.'),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v <= 100)
                    pct = v;
                else if (SpacePart().Match(part) is { Success: true } sm)
                {
                    if (sm.Groups[2].Value.ToLowerInvariant() is "free" or "available") free = sm.Groups[1].Value.Trim();
                    else usable = sm.Groups[1].Value.Trim();
                }
                else rest.Add(part);
            }
            return (pct, free, usable, Line([.. rest]));
        }

        [GeneratedRegex(@"^(\d+)\s*[×x]\s*", RegexOptions.IgnoreCase)]
        private static partial Regex CountPrefix();

        [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*%(\s*used)?$", RegexOptions.IgnoreCase)]
        private static partial Regex UsedPercentPart();

        [GeneratedRegex(@"^(\d+(?:[.,]\d+)?\s*[KMGTP]i?B)\s+(free|usable|available|size|total)$", RegexOptions.IgnoreCase)]
        private static partial Regex SpacePart();

        [GeneratedRegex(@"^(raid[\s-]?z?\d*|mirror|stripe|single( disk)?|shr(-?\d)?|jbod|basic|draid\S*)$", RegexOptions.IgnoreCase)]
        private static partial Regex LayoutWord();

        private void Remote(YamlMappingNode? m, InternetNode? internet)
        {
            if (m is null) return;
            var d = new DeviceNode
            {
                Id = Unique("remote"),
                Role = "other",
                Name = Str(m, "name") ?? "Remote access",
                Type = "remote",
                Model = Sub(Str(m, "note")),
                Vlan = FindVlan("vpn"),
                Ports = [new Port { Id = "vpn" }],
            };
            _nodes.Add(d);
            if (internet is null) return;
            var i = _nodes.FindIndex(n => n.Id == internet.Id);
            _nodes[i] = (InternetNode)_nodes[i] with { Ports = ((InternetNode)_nodes[i]).Ports.Add(new Port { Id = "remote" }) };
            _cables.Add(new Link { Id = Unique("remote-internet"), Kind = LinkKind.Tunnel, A = new PortRef(d.Id, "vpn"), B = new PortRef(internet.Id, "remote"), Speed = "" });
        }

        /// <summary>
        /// SSIDs go to the device named in their <c>ap</c> field, else the first access point, else the device that
        /// mentions Wi-Fi (router first, then the ISP box), else the router or the ISP box: any card can carry SSIDs.
        /// </summary>
        private void Ssids(IEnumerable<YamlNode> list)
        {
            var ssids = list.OfType<YamlMappingNode>().ToList();
            if (ssids.Count == 0) return;
            var devices = RealDevices.ToList();
            var wifi = devices.Where(d => WifiWords().IsMatch($"{d.Type} {d.Model} {d.Name}"))
                .OrderBy(d => d.Role switch { "firewall" => 0, "isp" => 1, _ => 2 }).ToList();
            var fallback = devices.FirstOrDefault(d => d.Role == "ap") ?? wifi.FirstOrDefault()
                           ?? devices.FirstOrDefault(d => d.Role == "firewall") ?? devices.FirstOrDefault(d => d.Role == "isp");
            if (fallback is { Role: not "ap" } && ssids.Any(s => Str(s, "ap") is null))
                Warn("The file has no access point, so its SSIDs are on {0}: move them if another device sends them.", fallback.Name);
            var homeless = 0;
            foreach (var s in ssids)
            {
                var ssid = new Ssid { Name = Str(s, "name") ?? "", RedactedName = Str(s, "redacted"), Vlan = Net(Str(s, "vlan")) };
                var target = Str(s, "ap") is { } ap ? FindDevice(ap, null) : null;
                target ??= fallback?.Id;
                if (target is null)
                {
                    homeless++;
                    continue;
                }
                var i = _nodes.FindIndex(n => n.Id == target);
                var d = (DeviceNode)_nodes[i];
                _nodes[i] = d with { Ssids = d.Ssids.Add(ssid) };
            }
            if (homeless > 0)
                Warn("Found {0} SSIDs but no device to put them on.", homeless.ToString());
            if (ssids.Any(s => Get(s, "band") is not null || Get(s, "bands") is not null))
                Warn("Left out the Wi-Fi bands of the SSIDs: the editor has no place for them yet.");
        }

        [GeneratedRegex(@"wi-?fi|wireless|wlan|802\.11|\bap\b|access point", RegexOptions.IgnoreCase)]
        private static partial Regex WifiWords();

        // ---------------------------------------------------------------- cables

        /// <summary>
        /// Cables from the port lists ("to" names a device, matched loosely), then the internet → ISP box → firewall
        /// chain where the file doesn't cable it. Speeds only where the file gives one.
        /// </summary>
        private void Cabling(InternetNode? internet)
        {
            var resolved = _declared.Select(d => (D: d, Target: IsFree(d.To) ? null : FindDevice(d.To, d.Node))).ToList();
            var unmatched = new List<string>();
            var lacp = 0;
            var bundle = resolved.Count(r => r.D.FromSwitch && r.Target is not null && r.Target == _fwId) >= 2; // LACP: two switch ports to the firewall
            foreach (var (d, target) in resolved)
            {
                if (IsFree(d.To) || CableAt(d.Node, d.Port)) continue;
                var port = PortOf(d.Node, d.Port);
                if (target is null)
                {
                    SetPort(d.Node, port with { Short = d.To });
                    unmatched.Add($"{port.Label ?? port.Id} → {d.To}");
                    continue;
                }
                // a port on the target that names this device and is still free (both ends listed)
                var back = resolved.FirstOrDefault(r => r.D.Node == target && r.Target == d.Node && !CableAt(target, r.D.Port)).D;
                string tp;
                if (back is not null) tp = back.Port;
                else if (bundle && d.FromSwitch && target == _fwId)
                {
                    lacp++;
                    tp = AddPort(target, "lacp", port, false);
                }
                else tp = AddPort(target, port.Type == PortType.Sfp ? "sfp" : "eth", port, port.Type == PortType.Sfp);
                Connect(d.Node, d.Port, target, tp, d.Speed ?? back?.Speed);
            }
            if (lacp >= 2)
            {
                // one bond, drawn side by side with one label ("LACP · 2 × 2.5G"); the file's note on the NICs stays on the first
                // cable (its panel shows it)
                var firstOfBond = true;
                for (var i = 0; i < _cables.Count; i++)
                    if (_cables[i].B.Node == _fwId && _cables[i].B.Port?.StartsWith("lacp", StringComparison.Ordinal) == true)
                    {
                        var note = firstOfBond && _nicNote is { } nn && nn.Contains("LACP", StringComparison.OrdinalIgnoreCase) ? nn : null;
                        _cables[i] = _cables[i] with { Bond = "LACP", Label = note ?? _cables[i].Label };
                        firstOfBond = false;
                    }
            }
            if (unmatched.Count > 0)
                Warn("No device found for these ports, kept the text under the jack: {0}", string.Join(", ", unmatched));

            var devices = _nodes.OfType<DeviceNode>().ToList();
            var isp = _isp?.Id ?? devices.FirstOrDefault(d => d.Role == "isp")?.Id;
            var fw = _fwId ?? devices.FirstOrDefault(d => d.Role == "firewall")?.Id;
            var old = _isp is { } o && o.Id == isp ? o : ((string Id, string Uplink, string? Lan, string? Speed)?)null;
            if (internet is not null && (isp ?? fw) is { } first && !Linked(internet.Id, first))
                Connect(internet.Id, "wan", first, old is { } ob && ob.Id == first ? ob.Uplink : FreePort(first, "wan"), null);
            if (isp is not null && fw is not null && !Linked(isp, fw))
                Connect(isp, old?.Lan ?? FreePort(isp, "lan"), fw, FreePort(fw, "wan"), old?.Speed);
        }

        /// <summary>Cables (from the port lists, the chain and the hosts marked wired) the old file gives no speed for.</summary>
        private void SpeedReport()
        {
            var noSpeed = _cables.Count(c => c.Kind == LinkKind.Cable && c.Speed.Length == 0 && c.A.Node != "internet" && c.B.Node != "internet");
            if (noSpeed > 0)
                Warn("{0} cables have no link speed because the old file gives none: set it on each cable in the editor.", noSpeed.ToString());
        }

        private static bool IsFree(string to) =>
            to.Trim().ToLowerInvariant() is "" or "free" or "empty" or "unused" or "spare" or "none" or "-" or "—" or "n/a" or "reserved";

        private bool CableAt(string node, string port) => _cables.Any(c => c.A.Matches(node, port) || c.B.Matches(node, port));

        private bool Linked(string a, string b) => _cables.Any(c => (c.A.Node == a && c.B.Node == b) || (c.A.Node == b && c.B.Node == a));

        private Port PortOf(string node, string port) => PortsOf(_nodes.First(n => n.Id == node)).First(p => p.Id == port);

        private static ImmutableList<Port> PortsOf(Node n) => n switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };

        private void SetPort(string node, Port port)
        {
            var i = _nodes.FindIndex(n => n.Id == node);
            var d = (DeviceNode)_nodes[i];
            _nodes[i] = d with { Ports = d.Ports.Replace(d.Ports.First(p => p.Id == port.Id), port) };
        }

        /// <summary>A free port with this id, or a new one (wan, wan2…).</summary>
        private string FreePort(string nodeId, string id)
        {
            var i = _nodes.FindIndex(n => n.Id == nodeId);
            var d = (DeviceNode)_nodes[i];
            if (d.Ports.Any(p => p.Id == id) && !CableAt(nodeId, id)) return id;
            var pid = id;
            for (var n = 2; d.Ports.Any(p => p.Id == pid); n++) pid = $"{id}{n}";
            _nodes[i] = d with { Ports = d.Ports.Add(new Port { Id = pid, Label = id.ToUpperInvariant() }) };
            return pid;
        }

        /// <summary>Adds a port mirroring the switch port's VLANs to a device; returns its id.</summary>
        private string AddPort(string nodeId, string prefix, Port like, bool sfp)
        {
            var i = _nodes.FindIndex(n => n.Id == nodeId);
            var d = (DeviceNode)_nodes[i];
            var n = prefix == "lacp" ? 1 : 0;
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
            // no invented speeds: the old file has none, so the cable says "not set" until the user picks one
            _cables.Add(new Link { Id = Unique($"{a}-{b}"), A = new PortRef(a, ap), B = new PortRef(b, bp), Speed = speed ?? "" });
        }

        /// <summary>"2.5G", "1 Gbit/s", "100M" → the editor's speed names; anything else → null (no invented speeds).</summary>
        private static string? Speed(string? s)
        {
            if (s is null) return null;
            var m = SpeedText().Match(s);
            if (!m.Success) return null;
            var v = $"{m.Groups[1].Value}{char.ToUpperInvariant(m.Groups[2].Value[0])}";
            return v is "10G" or "5G" or "2.5G" or "1G" or "100M" ? v : v == "1000M" ? "1G" : null;
        }

        [GeneratedRegex(@"^\s*(\d+(?:\.\d+)?)\s*([GM])", RegexOptions.IgnoreCase)]
        private static partial Regex SpeedText();

        private void AddNote(string id, string title, IEnumerable<string> lines) =>
            _nodes.Add(new NoteNode { Id = Unique(id), Text = string.Join("\n", new[] { title }.Concat(lines)), Size = 14 });

        private string Unique(string id)
        {
            id = string.IsNullOrEmpty(id) ? "node" : id;
            var taken = _nodes.Select(n => n.Id).Concat(_cables.Select(c => c.Id)).ToHashSet();
            if (!taken.Contains(id)) return id;
            var n = 2;
            while (taken.Contains($"{id}-{n}")) n++;
            return $"{id}-{n}";
        }

        private string? Sub(string? s) => s?.Replace("{domain}", string.IsNullOrEmpty(_domain) ? "example.com" : _domain);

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
    }
}
