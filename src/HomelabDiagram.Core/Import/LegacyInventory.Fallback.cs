using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

public static partial class LegacyInventory
{
    /// <summary>Lists inside a device that hold its VMs/containers (wide item cards, or chips in a zone when there are many).</summary>
    private static readonly string[] GuestListKeys = ["guests", "vms", "containers", "lxcs", "lxc", "cts"];
    /// <summary>Lists of groups (a name plus a guests list), drawn as a zone with one group per entry.</summary>
    private static readonly string[] GroupListKeys = ["groups", "stacks", "dmz_groups"];
    /// <summary>Lists that make a mapping a container of devices (a cluster) rather than a device.</summary>
    private static readonly string[] MemberKeys = ["nodes", "members", "hosts", "servers", "devices", "machines"];
    /// <summary>Lists inside a device that name other devices (Wi-Fi clients of a router): read last, repeats left out.</summary>
    private static readonly string[] ClientKeys = ["clients", "stations"];
    /// <summary>Lists that never hold devices, even when their entries have a name and an IP.</summary>
    private static readonly HashSet<string> NotDevices = ["guests", "vms", "containers", "lxcs", "lxc", "cts", "apps", "services", "pools", "volumes", "shares", "groups", "stacks", "dmz_groups", "ssids", "port_forwards", "ports"];

    private sealed partial class Importer
    {
        private readonly List<(string Id, string Key, YamlMappingNode M)> _deviceMaps = [];
        private readonly List<(string Source, string Text)> _guessed = [];
        private readonly Dictionary<string, int> _kept = [];
        private readonly Dictionary<string, int> _dropped = [];
        private readonly List<string> _repeats = [];

        /// <summary>
        /// Everything outside the old sections: device-like mappings (a name plus an IP, model, OS or type) become devices,
        /// lists of them too (also one level down, e.g. <c>cluster.nodes</c>), with their guests, apps and pools inside as items.
        /// Mappings typed "VM 113" add their details to that guest; lists of guest groups go to the server.
        /// </summary>
        private void Fallback(YamlMappingNode root)
        {
            var rest = Entries(root).Where(e => !Known.Contains(e.Key)).ToList();
            var handled = new HashSet<string>();
            var guestRefs = new List<(string Key, YamlMappingNode M, string Kind, int Vmid)>();
            var groupLists = new List<(string Key, List<YamlMappingNode> Groups)>();

            // 1. top-level mappings that are a device
            foreach (var (key, node) in rest)
            {
                if (node is not YamlMappingNode m || !DeviceLike(m) || IsContainer(m)) continue;
                handled.Add(key);
                if (GuestRef(Str(m, "type")) is { } r) guestRefs.Add((key, m, r.Kind, r.Vmid));
                else AddDevice(m, key, null, key);
            }

            // 2. lists of devices, at the top or one level down; groups of items; sections that become notes
            foreach (var (key, node) in rest)
            {
                if (handled.Contains(key)) continue;
                switch (node)
                {
                    case YamlSequenceNode s when !NotDeviceList(key) && DeviceItems(s):
                        Join(OverlayKey(key), AddDevices(s, key, key, null));
                        handled.Add(key);
                        break;
                    case YamlSequenceNode s when GroupItems(s) is { Count: > 0 } groups:
                        groupLists.Add((key, groups));
                        handled.Add(key);
                        break;
                    case YamlSequenceNode s when key is "cloud" or "cloud_services":
                        Cloud(s.Children);
                        handled.Add(key);
                        break;
                    case YamlSequenceNode s when key is "notes" && s.Children.All(c => c is YamlScalarNode):
                        AddNote("notes", "Notes", s.Children.Select(Scalar).Where(x => x.Length > 0));
                        handled.Add(key);
                        break;
                    case YamlMappingNode m when key is "network" && Str(m, "subnet") is not null && _vlans.Count == 1 && _vlans[0].Subnet == Str(m, "subnet"):
                        handled.Add(key);
                        break;
                    case YamlMappingNode m:
                        var found = false;
                        var device = DeviceLike(m);
                        var members = new List<string>();
                        foreach (var (ck, cv) in Entries(m))
                        {
                            if (cv is not YamlSequenceNode cs || NotDeviceList(ck) || (device && !MemberKeys.Contains(ck)) || !DeviceItems(cs)) continue;
                            // a tailnet's devices are on it: tailnet.devices, tailscale.hosts…
                            var ids = AddDevices(cs, ck, $"{key}.{ck}", Str(m, "os"));
                            Join(OverlayKey(key) ?? OverlayKey(ck), ids);
                            members.AddRange(ids);
                            found = true;
                        }
                        // a group of devices with a name of its own (a Proxmox cluster): a cluster card with them as its nodes
                        if (found && device && OverlayKey(key) is null && members.Count > 0)
                            Cluster(m, key, members);
                        if (Seq(m, "pools").Any())
                        {
                            Pools(m, null, key);
                            found = true;
                        }
                        if (found) handled.Add(key);
                        break;
                }
                if (!handled.Contains(key) && key is "media_pipeline" or "pipeline" or "backups" or "backup")
                {
                    _chains.Add((key.StartsWith("backup", StringComparison.Ordinal) ? "Backups" : "Media pipeline", node));
                    handled.Add(key);
                }
            }

            // 3. clients listed inside a device (a router's Wi-Fi clients): often the same devices again
            foreach (var (_, key, m) in _deviceMaps.ToList())
                foreach (var ck in ClientKeys)
                    if (Get(m, ck) is YamlSequenceNode cs && DeviceItems(cs))
                        AddDevices(cs, ck, $"{key}.{ck}", null);

            // 4. "type: VM 113": details of a guest listed elsewhere
            foreach (var (key, m, kind, vmid) in guestRefs)
            {
                var vmRef = vmid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var g = _nodes.OfType<ItemNode>().Where(x => x.Ref == vmRef)
                    .OrderBy(x => x.Type.Equals(kind, StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault();
                if (g is null)
                {
                    AddDevice(m, key, null, key);
                    continue;
                }
                var apps = Apps(Seq(m, "apps"));
                var merged = g with
                {
                    Rows = g.Rows.Count > 0 ? g.Rows : [.. apps],
                    Note = g.Note ?? Sub(Str(m, "note")),
                    Internal = g.Internal ?? Str(m, "internal"),
                    Docker = g.Docker || Bool(m, "docker") == true || $"{key} {Name(m)}".Contains("docker", StringComparison.OrdinalIgnoreCase),
                };
                _nodes[_nodes.IndexOf(g)] = merged;
                GuestPools(m, g.Id);
                Warn("Added \"{0}\" to the item {1} {2} it describes.", key, g.Type, vmRef);
            }

            // 5. groups of items at the top: they run on the server
            foreach (var (key, groups) in groupLists)
            {
                var devices = RealDevices.ToList();
                var others = devices.Where(d => d.Role is not ("isp" or "firewall" or "switch" or "ap")).ToList();
                var host = devices.FirstOrDefault(d => d.Role == "server") ?? devices.FirstOrDefault(d => d.Role == "nas")
                           ?? (others.Count == 1 ? others[0] : null);
                if (host is null)
                {
                    Warn("Skipped \"{0}\": groups of items, but no server to put them in.", key);
                    continue;
                }
                var (count, _) = GuestZone(host.Id, $"{host.Id}-{Ident(key)}", Title(key), host.Vlan, groups, 4, StackKind(key));
                Warn("Read \"{0}\" as {1} items in {2}: check that they run there.", key, count.ToString(), host.Name);
            }

            foreach (var (key, _) in rest)
                if (!handled.Contains(key)) Warn("Skipped the unknown section \"{0}\".", key);
        }

        /// <summary>
        /// Devices from a list; entries that repeat a device (same IP or name) are left out. Returns the devices the list
        /// names, new or repeated.
        /// </summary>
        private List<string> AddDevices(YamlSequenceNode list, string listKey, string source, string? defaultOs)
        {
            var skipped = 0;
            var ids = new List<string>();
            foreach (var item in list.Children)
            {
                if (item is not YamlMappingNode m || !DeviceLike(m))
                {
                    skipped++;
                    continue;
                }
                if (Repeats(m) is { } of)
                {
                    _repeats.Add(Name(m) == of.Name ? $"{of.Name} ({source})" : $"{Name(m)} = {of.Name} ({source})");
                    ids.Add(of.Id);
                    continue;
                }
                ids.Add(AddDevice(m, ItemKey(m)!, listKey, source, defaultOs));
            }
            if (skipped > 0)
                Warn("Skipped {0} entries in \"{1}\" that are not devices (a device needs a name and an IP, model, OS or type).", skipped.ToString(), source);
            return ids;
        }

        /// <summary>The devices of a list under an overlay's key (<c>tailnet.devices</c>) are its members.</summary>
        private void Join(Overlay? overlay, List<string> ids)
        {
            if (overlay is null) return;
            foreach (var id in ids) _members.Add((id, overlay));
        }

        /// <summary>The device this entry repeats: same IP address, or the same (not generic) name, key or local name.</summary>
        private DeviceNode? Repeats(YamlMappingNode m)
        {
            var ip = IpKey(Ip(m));
            var name = Norm(Name(m));
            foreach (var d in RealDevices)
            {
                if (ip is not null && IpKey(d.Ip) == ip) return d;
                if (name.Length > 0 && !GenericName(name) && (Norm(d.Name) == name || Norm(d.Internal) == name || Norm(_keys.GetValueOrDefault(d.Id)) == name))
                    return d;
            }
            return null;
        }

        private static bool GenericName(string norm) => norm is "unknown" or "device" or "client" or "host" or "na" or "none";

        /// <summary>A device with everything inside it: ports, hardware, services, guests, apps, pools, groups. <paramref name="source"/> = guessed by the fallback.</summary>
        private string AddDevice(YamlMappingNode m, string key, string? listKey, string? source, string? defaultOs = null)
        {
            var role = GuessRole(Str(m, "type"), Str(m, "kind"), Str(m, "role"), key, listKey);
            var d = Device(m, Ident(key), role);
            if (d.Os is null && defaultOs is not null) d = d with { Os = defaultOs };
            var (ports, links) = PortList(Get(m, "ports"));
            if (ports.Count > 0)
                d = d with { Ports = d.Ports.AddRange(ports), ShowPortRow = role == "switch" || (ports.Count >= 4 && role is "firewall" or "isp") };
            AddNode(d, key, m);
            foreach (var (port, to, speed) in links) _declared.Add(new Declared(d.Id, port, to, speed, false));
            Content(d.Id, m, skipGroups: false);
            if (source is not null) _guessed.Add((source, $"{d.Name} ({role})"));
            return d.Id;
        }

        /// <summary>
        /// A cluster card for a group of devices (<c>cluster: { name, os, nodes: […] }</c>): its own details, the devices as its
        /// nodes, and the apps and guests listed on the group itself inside it.
        /// </summary>
        private void Cluster(YamlMappingNode m, string key, List<string> members)
        {
            var d = Device(m, Ident(key), "cluster");
            d = d with
            {
                Type = Str(m, "type") ?? Str(m, "kind") ?? "cluster",
                Icons = d.Icons.IsEmpty ? ["glyph-cluster"] : d.Icons,
                Members = [.. members.Distinct()],
            };
            AddNode(d, key, m);
            Content(d.Id, m, skipGroups: false);
            Warn("Read \"{0}\" as the cluster {1} with {2} nodes: {3}.", key, d.Name, d.Members.Count.ToString(),
                string.Join(", ", d.Members.Select(id => _nodes.FirstOrDefault(n => n.Id == id)?.DisplayName ?? id)));
        }

        private void AddNode(DeviceNode d, string key, YamlMappingNode m)
        {
            _nodes.Add(Extras(d, m, DeviceKeys));
            _keys[d.Id] = key;
            _deviceMaps.Add((d.Id, key, m));
        }

        private DeviceNode Device(YamlMappingNode m, string id, string role)
        {
            var ip = Ip(m);
            var roleText = Str(m, "role");
            return new DeviceNode
            {
                Id = Unique(id),
                Role = role,
                Name = Name(m) ?? id,
                Type = Str(m, "type") ?? Str(m, "kind") ?? role,
                Model = Str(m, "model"),
                Ip = ip,
                Host = HostPart(Str(m, "host")),
                Internal = Str(m, "internal"),
                Os = Str(m, "os"),
                Config = Str(m, "config") ?? Sub(Str(m, "note")) ?? (roleText is not null && RoleOf(roleText) is null ? roleText : null),
                Icons = Icons(m),
                Vlan = Net(Str(m, "vlan") ?? Str(m, "network")) ?? VlanForIp(ip),
                Trunk = Bool(m, "trunk") ?? false,
                Hardware = Hardware(m),
                Services = [.. Services(Seq(m, "services"))],
                Ssids = [.. Seq(m, "ssids").OfType<YamlMappingNode>().Select(s => new Ssid { Name = Str(s, "name") ?? "", RedactedName = Str(s, "redacted"), Vlan = Net(Str(s, "vlan")) })],
            };
        }

        /// <summary>
        /// Guests (wide cards, or chips in a zone when there are many), apps (an item each, in an "Apps" zone when there are
        /// many; service tiles on network gear), storage pools (items in a "Storage" zone), groups.
        /// </summary>
        private void Content(string deviceId, YamlMappingNode m, bool skipGroups)
        {
            var d = (DeviceNode)_nodes.First(n => n.Id == deviceId);
            var guests = GuestListKeys.SelectMany(k => GuestItems(Get(m, k))).ToList();
            var ids = new string[guests.Count];
            InZoneIfMany(deviceId, "guests", "Guests", d.Vlan, guests.Count, (i, parent, vlan) =>
            {
                var item = Item(guests[i].M, parent, vlan, guests[i].Fallback);
                ids[i] = item.Id;
                return item;
            });
            // a guest's pools go inside it
            for (var i = 0; i < guests.Count; i++) GuestPools(guests[i].M, ids[i]);

            var apps = Seq(m, "apps").Where(a => a is YamlMappingNode or YamlScalarNode { Value.Length: > 0 }).ToList();
            if (apps.Count > 0 && d.Role is "firewall" or "isp" or "switch" or "ap")
            {
                var i = _nodes.FindIndex(n => n.Id == deviceId);
                d = (DeviceNode)_nodes[i];
                _nodes[i] = d with { Services = d.Services.AddRange(Apps(apps).Select(a => new Service { Icon = a.Icon, Name = a.Name, Note = a.Note ?? a.Host })) };
            }
            else if (apps.Count > 0)
            {
                var docker = Bool(m, "docker") == true || DockerHost(deviceId);
                var items = apps.Select(a => AppItem(a, deviceId, docker)).OfType<ItemNode>().ToList();
                InZoneIfMany(deviceId, "apps", docker ? "Docker" : "Apps", null, items.Count, (i, parent, _) => items[i] with { Parent = parent });
            }

            Pools(m, deviceId, null);

            if (!skipGroups)
                foreach (var k in GroupListKeys)
                    if (Get(m, k) is YamlSequenceNode s && GroupItems(s) is { Count: > 0 } groups)
                        GuestZone(deviceId, $"{deviceId}-{Ident(k)}", Title(k), d.Vlan, groups, 4, StackKind(k));
        }

        /// <summary>Up to two items as wide cards in the device; more as chips in a zone, eight per column, up to four columns.</summary>
        private void InZoneIfMany(string deviceId, string idPart, string zoneName, string? vlan, int count, Func<int, string, string?, ItemNode> make)
        {
            if (count is > 0 and <= 2)
            {
                for (var i = 0; i < count; i++) _nodes.Add(make(i, deviceId, null));
                return;
            }
            if (count == 0) return;
            var cols = Math.Clamp((count + 7) / 8, 1, 4);
            var perCol = (int)Math.Ceiling(count / (double)cols);
            var zone = new ZoneNode { Id = Unique($"{deviceId}-{idPart}"), Parent = deviceId, Name = zoneName, Vlan = vlan, Columns = cols };
            _nodes.Add(zone);
            for (var i = 0; i < count; i++)
                _nodes.Add(make(i, zone.Id, zone.Vlan) with { Column = i / perCol });
        }

        /// <summary>
        /// An app listed on a device (a Pi, a NAS, a laptop): an item of its own, so it can be moved and linked. DOCKER when the
        /// app or the device says <c>docker: true</c> (and the app isn't <c>native</c>), else APP.
        /// </summary>
        private ItemNode? AppItem(YamlNode a, string deviceId, bool deviceDocker)
        {
            var row = Apps([a]).FirstOrDefault();
            if (row is null) return null;
            var am = a as YamlMappingNode;
            var docker = Bool(am, "docker") ?? (deviceDocker && Bool(am, "native") != true);
            var item = new ItemNode
            {
                Id = Unique($"{deviceId}-{Ident(row.Name)}"),
                Parent = deviceId,
                Name = row.Name,
                Type = docker ? "DOCKER" : "APP",
                Icons = row.Icon is null ? [] : [row.Icon],
                Host = row.Host,
                Note = row.Note,
                Exposure = am is null ? null : Exposure(row.Name, Str(am, "exposure") ?? Str(am, "exposed")),
                Internal = Str(am, "internal"),
            };
            return am is null ? item : Extras(item, am, AppKeys);
        }

        private static readonly HashSet<string> AppKeys =
            ["name", "service", "icon", "icons", "host", "endpoint", "note", "role", "sub", "description", "docker", "native", "exposure", "exposed", "internal", "key"];

        /// <summary>Items listed under <c>stacks:</c> are Docker containers (compose stacks); other group lists say nothing.</summary>
        private static string? StackKind(string key) => key.Equals("stacks", StringComparison.OrdinalIgnoreCase) ? "DOCKER" : null;

        /// <summary>The device <paramref name="id"/> is in (or is) names Docker in its type or OS ("Docker host", "… Docker 29.1").</summary>
        private bool DockerHost(string id) =>
            DeviceOf(id) is { } did && _nodes.First(n => n.Id == did) is DeviceNode d
            && $"{d.Type} {d.Os}".Contains("docker", StringComparison.OrdinalIgnoreCase);

        /// <summary>The device an item is in (its nearest device ancestor).</summary>
        private string? DeviceOf(string id)
        {
            for (var n = _nodes.FirstOrDefault(x => x.Id == id); n is not null; n = n.Parent is null ? null : _nodes.FirstOrDefault(x => x.Id == n.Parent))
                if (n is DeviceNode) return n.Id;
            return null;
        }

        /// <summary>Devices that cabling, SSIDs and repeats can refer to: not the remote-access stand-in, not cloud hosts.</summary>
        private IEnumerable<DeviceNode> RealDevices => _nodes.OfType<DeviceNode>().Where(d => d.Type != "remote" && d.Role is not ("cloud" or "cluster"));

        private static IEnumerable<(YamlMappingNode M, string? Fallback)> GuestItems(YamlNode? node) => node switch
        {
            YamlSequenceNode s => s.Children.OfType<YamlMappingNode>().Where(g => Name(g) is not null).Select(g => (g, (string?)null)),
            YamlMappingNode m => Entries(m).Where(e => e.Value is YamlMappingNode).Select(e => ((YamlMappingNode)e.Value, (string?)e.Key)),
            _ => [],
        };

        /// <summary>A guest of the old file (VM, CT…) as an item: kind → type, VMID → ref, apps and add-ons → rows.</summary>
        /// <summary>
        /// An item (VM, container…) in <paramref name="parent"/>. Its type comes from its own <c>kind</c> or <c>type</c>; without
        /// one it is <paramref name="defaultKind"/> (DOCKER for <c>stacks:</c>), DOCKER on a Docker host, else CT.
        /// </summary>
        private ItemNode Item(YamlMappingNode g, string parent, string? zoneVlan, string? fallbackName = null, string? defaultKind = null)
        {
            var name = Name(g) ?? fallbackName ?? "Guest";
            var vmid = Number(Str(g, "vmid") ?? Str(g, "id") ?? Str(g, "ct") ?? Str(g, "vm"));
            var kind = ItemType(Str(g, "kind")) ?? GuestRef(Str(g, "type"))?.Kind ?? (Str(g, "vm") is not null ? "VM" : null)
                       ?? defaultKind ?? (DockerHost(parent) ? "DOCKER" : "CT");
            var vlan = Net(Str(g, "vlan") ?? Str(g, "network"));
            var note = Sub(Str(g, "note") ?? Str(g, "role") ?? Str(g, "sub") ?? Str(g, "description"));
            var apps = Apps(Seq(g, "apps"));
            // Home Assistant add-ons: one row each, named from addons_text when it lists them in the same order
            var addons = Strs(g, "addons").ToList();
            var addonText = Str(g, "addons_text");
            if (addons.Count > 0)
            {
                var names = addonText?.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
                apps.AddRange(addons.Select((a, i) => new ItemRow { Icon = Icon(a), Name = names.Length == addons.Count ? names[i] : a }));
                if (names.Length != addons.Count && addonText is not null) note = note is null ? addonText : $"{note} · {addonText}";
            }
            else if (addonText is not null) note = note is null ? addonText : $"{note} · {addonText}";

            var icons = Icons(g);
            if (Icon(Str(g, "badge")) is { } badge && !icons.Contains(badge)) icons = icons.Add(badge);
            var more = new List<NodeField>();
            var rawHost = Str(g, "host") ?? Str(g, "endpoint");
            var host = HostPart(rawHost);
            if (rawHost is not null && host is null) more.Add(new NodeField { Name = "host", Value = rawHost });
            var guest = new ItemNode
            {
                Id = Unique(vmid is { } v ? $"{Ident(kind)}-{v}" : Ident(name)),
                Parent = parent,
                Name = name,
                Type = kind,
                Ref = vmid?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Ip = Str(g, "ip"),
                Vlan = vlan == zoneVlan ? null : vlan,
                Icons = icons,
                Note = note,
                Host = host,
                Internal = Str(g, "internal"),
                Exposure = Exposure(name, Str(g, "exposure") ?? Str(g, "exposed")),
                Docker = kind != "DOCKER" && (Bool(g, "docker") ?? false),
                ClusterNode = Str(g, "node"),
                Rows = [.. apps],
            };
            return Extras(guest, g, GuestKeys, more);
        }

        /// <summary>public / local (LAN or VPN only); "private", "tailnet"… count as local. Anything else is reported.</summary>
        private string? Exposure(string guest, string? text)
        {
            switch (text?.Trim().ToLowerInvariant())
            {
                case null or "" or "host" or "none" or "no" or "off" or "false":
                    return null;
                case "public" or "internet" or "tunnel" or "open" or "wan":
                    return "public";
                case "local" or "private" or "lan" or "vpn" or "tailnet" or "tailscale" or "internal":
                    return "local";
                default:
                    Warn("{0}: unknown exposure \"{1}\", left out.", guest, text!);
                    return null;
            }
        }

        /// <summary>App rows (icon, name, host or note) from a list of apps.</summary>
        private List<ItemRow> Apps(IEnumerable<YamlNode> list) =>
        [
            .. list.Select(a => a switch
            {
                YamlMappingNode am => new ItemRow
                {
                    Icon = Icon(Str(am, "icon") ?? Strs(am, "icons").FirstOrDefault()),
                    Name = Name(am) ?? Str(am, "service") ?? "",
                    Host = HostPart(Str(am, "host") ?? Str(am, "endpoint")),
                    Note = Sub(Str(am, "note") ?? Str(am, "role") ?? Str(am, "sub") ?? Str(am, "description")),
                },
                YamlScalarNode { Value: { Length: > 0 } s } => new ItemRow { Name = s },
                _ => null,
            }).OfType<ItemRow>().Where(a => a.Name.Length > 0),
        ];

        private IEnumerable<Service> Services(IEnumerable<YamlNode> list) =>
            list.Select(s => s switch
            {
                YamlMappingNode sm => new Service
                {
                    Icon = Icon(Str(sm, "icon")),
                    Name = Name(sm) ?? "",
                    Note = Sub(Str(sm, "note") ?? Str(sm, "role") ?? Str(sm, "sub")),
                },
                YamlScalarNode { Value: { Length: > 0 } v } => new Service { Name = v },
                _ => null,
            }).OfType<Service>();

        /// <summary>Hardware tiles: <c>hw</c>/<c>hardware</c> (tiles or plain text), <c>specs</c>, and cpu/mem/gpu fields.</summary>
        private static ImmutableList<HardwareItem> Hardware(YamlMappingNode m)
        {
            var list = new List<HardwareItem>();
            foreach (var h in Seq(m, "hw").Concat(Seq(m, "hardware")).Concat(Seq(m, "specs")))
            {
                if (h is YamlMappingNode hm)
                {
                    var label = Str(hm, "label") ?? Str(hm, "type") ?? "";
                    var value = Str(hm, "value") ?? Name(hm) ?? "";
                    list.Add(new HardwareItem { Icon = Icon(Str(hm, "icon")) ?? PartKind($"{label} {value}").Icon, Label = label, Value = value, Sub = Str(hm, "sub") });
                }
                else if (Scalar(h) is { Length: > 0 } text)
                {
                    var (label, icon) = PartKind(text);
                    list.Add(new HardwareItem { Icon = icon, Label = label, Value = text });
                }
            }
            if (Str(m, "cpu") is { } cpu)
            {
                var threads = Str(m, "threads") is { } t ? $"{t} threads" : Str(m, "cores") is { } c ? $"{c} cores" : null;
                list.Add(new HardwareItem { Icon = "glyph-cpu", Label = "CPU", Value = cpu, Sub = threads });
            }
            if ((Str(m, "mem") ?? Str(m, "ram") ?? Str(m, "memory")) is { } mem)
                list.Add(new HardwareItem { Icon = "glyph-ram", Label = "MEMORY", Value = mem });
            if (Str(m, "gpu") is { } gpu)
                list.Add(new HardwareItem { Icon = "glyph-gpu", Label = "GPU", Value = gpu });
            return [.. list];
        }

        /// <summary>Tile label and glyph for a hardware text such as "16 GB RAM" or "2× 1 TB NVMe".</summary>
        private static (string Label, string? Icon) PartKind(string text)
        {
            var t = text.ToLowerInvariant();
            if (Regex.IsMatch(t, @"gpu|vram|radeon|geforce|rtx|nvidia|\barc\b|igpu")) return ("GPU", "glyph-gpu");
            if (Regex.IsMatch(t, @"\bram\b|memory|\bmem\b|ddr")) return ("MEMORY", "glyph-ram");
            if (Regex.IsMatch(t, @"cpu|xeon|ryzen|epyc|celeron|\bcore\b|cores|threads|\bi[3579]-")) return ("CPU", "glyph-cpu");
            if (Regex.IsMatch(t, @"nvme|ssd|\bsd\b|microsd|boot")) return ("SSD", "glyph-ssd");
            if (Regex.IsMatch(t, @"hdd|disk|\btb\b")) return ("DISK", "glyph-hdd");
            if (Regex.IsMatch(t, @"\bnic\b|network|ethernet|\blan\b|\bwan\b|sfp|\b\d+(\.\d+)?g\b")) return ("NETWORK", "glyph-nic");
            if (Regex.IsMatch(t, @"radio|wi-?fi|antenna")) return ("RADIO", "glyph-antenna");
            return ("SPEC", null);
        }

        /// <summary>Ports listed on a device: a list of {name|port|id, to, speed, untagged, tagged}, or a mapping port → "device".</summary>
        private (ImmutableList<Port> Ports, List<(string Port, string To, string? Speed)> Links) PortList(YamlNode? node)
        {
            var ports = new List<Port>();
            var links = new List<(string, string, string?)>();
            void Add(string? name, string? to, string? speed, YamlMappingNode? pm)
            {
                var id = name ?? $"port{ports.Count + 1}";
                for (var n = 2; ports.Any(p => p.Id == id); n++) id = $"{name}-{n}";
                ports.Add(new Port
                {
                    Id = id,
                    Label = PortLabel(id),
                    Type = id.StartsWith("sfp", StringComparison.OrdinalIgnoreCase) ? PortType.Sfp : PortType.Rj45,
                    Untagged = Net(Str(pm, "untagged")),
                    Tagged = [.. Strs(pm, "tagged").Select(Net).OfType<string>()],
                });
                if (to is not null) links.Add((id, to, Speed(speed)));
            }
            switch (node)
            {
                case YamlSequenceNode s when s.Children.All(c => c is YamlMappingNode):
                    foreach (var pm in s.Children.OfType<YamlMappingNode>())
                        Add(Str(pm, "name") ?? Str(pm, "port") ?? Str(pm, "id"), Str(pm, "to") ?? Str(pm, "device"), Str(pm, "speed"), pm);
                    break;
                case YamlMappingNode m:
                    foreach (var (k, v) in Entries(m))
                        if (v is YamlScalarNode) Add(k, Scalar(v), null, null);
                        else if (v is YamlMappingNode pm) Add(k, Str(pm, "to") ?? Str(pm, "device"), Str(pm, "speed"), pm);
                    break;
            }
            return ([.. ports], links);
        }

        private static string PortLabel(string id)
        {
            var digits = new string(id.SkipWhile(c => !char.IsDigit(c)).ToArray());
            if (digits.Length == 0) return id;
            return id.StartsWith("sfp", StringComparison.OrdinalIgnoreCase) ? $"SFP+{digits}" : digits;
        }

        /// <summary>The device a port's "to" text names: same name, key or local name ignoring case and spaces; then by model; then by prefix.</summary>
        private string? FindDevice(string text, string? except)
        {
            var devices = RealDevices.Where(d => d.Id != except).ToList();
            var names = devices.ToDictionary(d => d.Id, d => new[] { d.Name, d.Id, _keys.GetValueOrDefault(d.Id), d.Internal }
                .Select(Norm).Where(n => n.Length > 0).Distinct().ToList());
            string? One(Func<DeviceNode, bool> match)
            {
                var hits = devices.Where(match).Take(2).ToList();
                return hits.Count == 1 ? hits[0].Id : null;
            }
            var pieces = PartSplit().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var parts = new[] { text }.Concat(pieces).Select(Norm).Where(p => p.Length > 0).Distinct().ToList();
            foreach (var p in parts)
                if (One(d => names[d.Id].Contains(p)) is { } id) return id;
            foreach (var p in parts)
                if (One(d => d.Model is not null && Norm(d.Model) == p) is { } id) return id;
            foreach (var p in parts.Where(p => p.Length >= 3))
                if (One(d => names[d.Id].Any(n => n.Length >= 3 && (n.StartsWith(p, StringComparison.Ordinal) || p.StartsWith(n, StringComparison.Ordinal)))) is { } id)
                    return id;
            foreach (var piece in pieces)
            {
                var word = Norm(piece.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
                if (word.Length >= 3 && One(d => names[d.Id].Any(n => n.StartsWith(word, StringComparison.Ordinal))) is { } id) return id;
            }
            return null;
        }

        [GeneratedRegex(@"[·/,;()|→]")]
        private static partial Regex PartSplit();

        // ---------------------------------------------------------------- details without a place: fields

        private static readonly HashSet<string> DeviceKeys =
        [
            "name", "hostname", "type", "kind", "role", "model", "ip", "address", "lan_ip", "management_ip", "lan", "host", "internal", "os",
            "config", "note", "icons", "icon", "vlan", "network", "trunk", "hw", "hardware", "specs", "cpu", "mem", "ram", "memory", "gpu",
            "threads", "cores", "ports", "services", "apps", "ssids", "key", "id", "docker", "guests", "vms", "containers", "lxcs", "lxc", "cts",
            "clients", "stations", "nodes", "members", "hosts", "servers", "devices", "machines", "groups", "stacks", "dmz_groups",
            "other_guests", "media_pipeline", "pools", "volumes", "footer", "lan_ports", "opnsense_port", "nic_note", "wan_ip", "stub",
        ];

        private static readonly HashSet<string> GuestKeys =
        [
            "name", "hostname", "id", "vmid", "ct", "vm", "kind", "type", "ip", "vlan", "network", "icons", "icon", "note", "role", "sub",
            "description", "host", "endpoint", "internal", "exposure", "exposed", "docker", "node", "apps", "addons", "addons_text", "pools",
            "volumes", "footer", "badge", "key",
        ];

        /// <summary>Known keys that only count when they hold a list (a <c>hw:</c> mapping is a detail, not tiles).</summary>
        private static readonly HashSet<string> ListKeys =
        [
            "hw", "hardware", "specs", "services", "apps", "ssids", "guests", "vms", "containers", "lxcs", "lxc", "cts", "clients", "stations",
            "nodes", "members", "hosts", "servers", "devices", "machines", "groups", "stacks", "dmz_groups", "pools", "volumes", "lan_ports", "addons",
        ];

        /// <summary>
        /// Notes, link and tags from the file, and every other detail the card has no place for as a field (Notes and details),
        /// so nothing is dropped silently: lists of entries that can't be one line are counted in the report.
        /// </summary>
        private T Extras<T>(T node, YamlMappingNode m, HashSet<string> known, IEnumerable<NodeField>? more = null) where T : Node
        {
            var fields = new List<NodeField>(more ?? []);
            string? notes = null, url = null;
            List<string>? tags = null;
            foreach (var (key, v) in Entries(m))
            {
                var shapeOk = key switch
                {
                    "ports" => v is YamlMappingNode or YamlSequenceNode { Children.Count: 0 } || (v is YamlSequenceNode ps && ps.Children.All(c => c is YamlMappingNode)),
                    "guests" => v is YamlSequenceNode or YamlMappingNode,
                    _ => !ListKeys.Contains(key) || v is YamlSequenceNode,
                };
                if (OverlayMembership(node, key, v, fields)) continue;   // tailscale: true, tailnet: 100.x…
                if (LaterKeys.Contains(key) && !known.Contains(key))
                {
                    _later.Add((node.Id, key, v));   // mounts, link, connection: links once everything exists
                    continue;
                }
                if (known.Contains(key) && shapeOk) continue;
                switch (key)
                {
                    case "notes" when FieldValue(v, "\n") is { Length: > 0 } n:
                        notes = n;
                        continue;
                    case "url" when Command.IsWebUrl(Scalar(v)):
                        url = Scalar(v);
                        continue;
                    case "tags":
                        tags = [.. Strs(m, "tags")];
                        continue;
                }
                var value = FieldValue(v, ", ");
                if (value is null || fields.Count >= Command.MaxFields)
                {
                    _dropped[key] = _dropped.GetValueOrDefault(key) + 1;
                    continue;
                }
                if (value.Length == 0) continue;
                fields.Add(new NodeField { Name = key, Value = value });
                _kept[key] = _kept.GetValueOrDefault(key) + 1;
            }
            Node x = node;
            return (T)(x with
            {
                Notes = notes ?? x.Notes,
                Url = url ?? x.Url,
                Tags = tags is { Count: > 0 } ? [.. tags] : x.Tags,
                Fields = fields.Count > 0 ? [.. fields] : x.Fields,
            });
        }

        /// <summary>One line for a detail: a text, a list of texts, or a flat mapping ("kind: wired · speed: 100M"). Null = too deep.</summary>
        private static string? FieldValue(YamlNode v, string separator) => v switch
        {
            YamlScalarNode s => s.Value is "~" or "null" && s.Style == YamlDotNet.Core.ScalarStyle.Plain ? "" : s.Value ?? "",
            YamlSequenceNode q when q.Children.All(c => c is YamlScalarNode) => string.Join(separator, q.Children.Select(Scalar).Where(x => x.Length > 0)),
            YamlMappingNode mm when mm.Children.Values.All(c => c is YamlScalarNode) =>
                string.Join(" · ", Entries(mm).Where(e => Scalar(e.Value).Length > 0).Select(e => $"{e.Key}: {Scalar(e.Value)}")),
            _ => null,
        };

        // ---------------------------------------------------------------- report

        private void Report()
        {
            // what was guessed goes first: it is what the user most needs to check
            var others = _warn.ToList();
            _warn.Clear();
            foreach (var g in _guessed.GroupBy(x => x.Source))
                Warn("Read \"{0}\" as devices; check their role and type: {1}.", g.Key, string.Join(", ", g.Select(x => x.Text)));
            LinkReport();
            _warn.AddRange(others);
            if (_repeats.Count > 0)
                Warn("Left out entries that repeat a device: {0}.", string.Join(", ", _repeats));
            if (_unknownNets.Count > 0)
                Warn("Left out references to networks that are not in the networks list: {0}.", string.Join(", ", _unknownNets));
            if (_kept.Count > 0)
                Warn("Kept details the card has no place for as fields (Notes and details): {0}.",
                    string.Join(", ", _kept.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} ×{k.Value}")));
            if (_dropped.Count > 0)
                Warn("Left out details the editor can't hold yet: {0}.",
                    string.Join(", ", _dropped.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} ×{k.Value}")));
        }

        // ---------------------------------------------------------------- small helpers

        private string? VlanForIp(string? ip)
        {
            if (IpKey(ip) is not { } first || !IPAddress.TryParse(first, out var addr)) return null;
            foreach (var v in _vlans)
                if (v.Subnet is { } s && IPNetwork.TryParse(s, out var net) && net.Contains(addr)) return v.Id;
            return null;
        }

        /// <summary>The public host part: "cloud.{domain}" → "cloud", "pm.example.com" → "pm" (with domain example.com). Null when it isn't one.</summary>
        private string? HostPart(string? h)
        {
            if (string.IsNullOrWhiteSpace(h)) return null;
            h = Regex.Replace(h.Trim(), @"^https?://", "", RegexOptions.IgnoreCase).TrimEnd('/');
            if (Regex.Match(h, @"^([^{}\s]+)\.\{\w+\}$") is { Success: true } p) return p.Groups[1].Value;
            if (h.Contains('{') || h.Contains(' ') || h.Contains('/')) return null;
            if (_domain.Length > 0 && h.EndsWith("." + _domain, StringComparison.OrdinalIgnoreCase)) return h[..^(_domain.Length + 1)];
            return h.Equals(_domain, StringComparison.OrdinalIgnoreCase) ? null : h;
        }

        private static string? Ip(YamlMappingNode m) =>
            Str(m, "ip") ?? Str(m, "address") ?? Str(m, "lan_ip") ?? Str(m, "management_ip") ?? (Str(m, "lan") is { } l && IpKey(l) is not null ? l : null);

        private static string Title(string key)
        {
            var t = key.Replace('_', ' ').Replace('-', ' ');
            return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
        }
    }

    // -------------------------------------------------------------------- shared by the importer and Looks()

    private static bool DeviceLike(YamlMappingNode m) =>
        Name(m) is not null && (Str(m, "ip") ?? Str(m, "address") ?? Str(m, "model") ?? Str(m, "os") ?? Str(m, "type")) is not null;

    /// <summary>Has a list of devices under a member key (nodes, hosts…): a cluster, not a device.</summary>
    private static bool IsContainer(YamlMappingNode m) =>
        MemberKeys.Any(k => Get(m, k) is YamlSequenceNode s && DeviceItems(s));

    /// <summary>A list whose entries are mostly devices.</summary>
    private static bool DeviceItems(YamlSequenceNode s)
    {
        var n = s.Children.Count(c => c is YamlMappingNode m && DeviceLike(m));
        return n > 0 && n * 2 >= s.Children.Count;
    }

    /// <summary>Entries with a name and a list of guests (the old dmz_groups shape).</summary>
    private static List<YamlMappingNode> GroupItems(YamlSequenceNode s) =>
        [.. s.Children.OfType<YamlMappingNode>().Where(g => Name(g) is not null && Seq(g, "guests").Any())];

    /// <summary>Lists that never hold devices even when their entries have a name and an IP (VIPs, services, shares…).</summary>
    private static bool NotDeviceList(string key) => NotDevices.Contains(key) || Tokens(key).Overlaps(NotDeviceWords);

    private static readonly HashSet<string> NotDeviceWords =
    [
        "vip", "vips", "service", "services", "route", "routes", "forward", "forwards", "app", "apps", "share", "shares", "pool", "pools",
        "record", "records", "zone", "zones", "dns", "backup", "backups", "monitoring", "pipeline", "gateways", "ips", "addresses", "endpoints",
    ];

    private static bool HasDevices(YamlNode value) => value switch
    {
        YamlMappingNode m => DeviceLike(m) || Entries(m).Any(e => e.Value is YamlSequenceNode s && !NotDeviceList(e.Key) && DeviceItems(s)),
        YamlSequenceNode s => DeviceItems(s),
        _ => false,
    };

    private static IEnumerable<(string? Key, YamlMappingNode M)> NetworkItems(YamlNode? node) => node switch
    {
        YamlSequenceNode s => s.Children.OfType<YamlMappingNode>().Select(m => ((string?)null, m)),
        YamlMappingNode m => Entries(m).Where(e => e.Value is YamlMappingNode).Select(e => ((string?)e.Key, (YamlMappingNode)e.Value)),
        _ => [],
    };

    /// <summary>"VM 113", "CT 101": the guest a section describes.</summary>
    private static (string Kind, int Vmid)? GuestRef(string? type) =>
        type is not null && GuestRefText().Match(type) is { Success: true } m ? (m.Groups[1].Value.ToUpperInvariant(), int.Parse(m.Groups[2].Value)) : null;

    [GeneratedRegex(@"^\s*(VM|CT|LXC)\s*#?\s*(\d+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GuestRefText();

    /// <summary>An item type from a guest's kind: short ones upper case ("ct" → "CT"), longer ones as written.</summary>
    private static string? ItemType(string? kind) => kind?.Trim() switch
    {
        null or "" => null,
        { Length: <= 3 } k => k.ToUpperInvariant(),
        var k => k,
    };

    private static int? Number(string? s) => s is not null && Regex.Match(s, @"\d+") is { Success: true } m && int.TryParse(m.Value, out var n) ? n : null;

    private static string? Name(YamlMappingNode m) => Str(m, "name") ?? Str(m, "hostname");

    private static string? ItemKey(YamlMappingNode m) => Str(m, "key") ?? Name(m) ?? Str(m, "id");

    private static string? IpKey(string? ip) => ip is not null && Regex.Match(ip, @"\b\d{1,3}(\.\d{1,3}){3}\b") is { Success: true } m ? m.Value : null;

    /// <summary>Lower case, letters and digits only: "Plotter Box" → "plotterbox".</summary>
    private static string Norm(string? s) => s is null ? "" : new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static HashSet<string> Tokens(string s) => [.. Regex.Split(s.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 0)];

    private static readonly HashSet<string> IspWords = ["isp", "ont", "modem", "cgnat", "gpon", "fritzbox", "dsl", "docsis"];

    /// <summary>
    /// Role from the type, kind or role text, else from the YAML key or the list it came from (not when a type is given:
    /// a "camera" under the example's old key "jetkvm" is no KVM). ISP words win anywhere (an "ONT + router").
    /// </summary>
    private static string GuessRole(string? type, string? kind, string? role, string key, string? listKey)
    {
        string?[] texts = [type, kind, role, key, listKey];
        if (texts.Any(t => t is not null && Tokens(t).Overlaps(IspWords))) return "isp";
        foreach (var t in type is null ? texts : texts[..3])
            if (t is not null && RoleOf(t) is { } r) return r;
        return "other";
    }

    private static string? RoleOf(string text)
    {
        var t = text.ToLowerInvariant();
        var w = Tokens(t);
        if (w.Overlaps(["firewall", "router", "gateway", "opnsense", "pfsense", "vyos", "udm", "udr", "edgerouter"])) return "firewall";
        if (w.Overlaps(["switch", "switches", "switching"])) return "switch";
        if (t.Contains("access point") || w.Overlaps(["ap", "aps", "wap"])) return "ap";
        if (w.Overlaps(["kvm", "pikvm", "jetkvm", "ipkvm"])) return "kvm";
        if (w.Overlaps(["nas", "storage", "synology", "truenas", "unraid"])) return "nas";
        if (w.Overlaps(["server", "servers", "hypervisor", "host", "hosts", "node", "nodes", "proxmox", "pve", "worker", "workers", "cluster", "esxi"]))
            return "server";
        if (w.Overlaps(["workstation", "desktop", "pc", "laptop", "macbook", "computer", "notebook"])) return "workstation";
        if (w.Overlaps(["iot", "coordinator", "zigbee"])) return "iot";
        return null;
    }

    /// <summary>The old tool's local icon names → dashboard-icons names (legacy fetch_icons.py ICON_MAP and RECOLOR).</summary>
    private static readonly Dictionary<string, string> IconMap = new()
    {
        ["actual"] = "actual-budget",
        ["adguard"] = "adguard-home",
        ["homeassistant"] = "home-assistant-alt",
        ["home-assistant"] = "home-assistant-alt",
        ["matrix-l"] = "matrix-light",
        ["matter-l"] = "matter-light",
        ["mikrotik-l"] = "mikrotik-light",
        ["openwebui-l"] = "open-webui-light",
        ["paperless"] = "paperless-ngx",
        ["pelican"] = "pelican-panel",
        ["penpot-l"] = "penpot-light",
        ["stirling"] = "stirling-pdf",
        ["tandoor"] = "tandoor-recipes",
        ["truenas"] = "truenas-scale",
        ["windows"] = "windows-11",
        ["microsoft-windows"] = "windows-11",
        ["ollama-l"] = "ollama",
        ["thread-l"] = "thread",
        ["cachyos"] = "cachyos-linux",
    };

    /// <summary>An icon name as the editor knows it; "-l" (the old tool's light variant) → "-light". Null for none.</summary>
    private static string? Icon(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (name.ToLowerInvariant() is "none" or "null" or "-") return null;
        if (IconMap.TryGetValue(name, out var mapped)) return mapped;
        if (name.EndsWith("-l", StringComparison.Ordinal) && name.Length > 2) return name[..^2] + "-light";
        return name;
    }

    private static ImmutableList<string> Icons(YamlMappingNode m) =>
        [.. Strs(m, "icons").Concat(Strs(m, "icon")).Select(Icon).OfType<string>().Distinct()];

    /// <summary>"Seerr · .153 · requests": the scalar parts of an entry that say what it is.</summary>
    private static string Summary(YamlMappingNode m) =>
        Line(Name(m), Str(m, "role"), Str(m, "ip"), Str(m, "where"), Str(m, "sub"), Str(m, "pool"), Str(m, "mounts"), Str(m, "url"), Str(m, "note"));

    private static string Line(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static string Ident(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var id = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return id.Length == 0 ? "node" : id;
    }

    // -------------------------------------------------------------------- YAML access

    private static YamlNode? Get(YamlMappingNode? m, string key) =>
        m is not null && m.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v : null;

    private static YamlMappingNode? Map(YamlMappingNode? m, string key) => Get(m, key) as YamlMappingNode;

    private static IEnumerable<YamlNode> Seq(YamlMappingNode? m, string key) =>
        Get(m, key) is YamlSequenceNode s ? s.Children : [];

    private static IEnumerable<(string Key, YamlNode Value)> Entries(YamlMappingNode? m) =>
        m is null ? [] : m.Children.Select(kv => (kv.Key is YamlScalarNode k ? k.Value ?? "" : "", kv.Value));

    private static string Scalar(YamlNode n) => n is YamlScalarNode s ? s.Value ?? "" : "";

    private static string? Str(YamlMappingNode? m, string key) =>
        Get(m, key) is YamlScalarNode { Value: { Length: > 0 } v } s && !(s.Style == YamlDotNet.Core.ScalarStyle.Plain && v is "~" or "null") ? v : null;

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
