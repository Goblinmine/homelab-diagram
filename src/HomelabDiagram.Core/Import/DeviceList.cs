using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Import;

/// <summary>One row of a device list: the documented columns, and any other column as a named value (a field).</summary>
public sealed record DeviceListRow(int Line)
{
    public string? Name { get; init; }
    public string? Ip { get; init; }
    public string? Mac { get; init; }
    /// <summary>The device (or zone) it runs on: a name or key. Makes a new row an item.</summary>
    public string? Parent { get; init; }
    /// <summary>ethernet (default), wifi or vpn.</summary>
    public string? Medium { get; init; }
    /// <summary>A network's name or key; an overlay network (Tailscale) makes it a member.</summary>
    public string? Network { get; init; }
    /// <summary>What it is: a device template or role (server, nas, ap, phone…) or an item type (vm, ct, docker, app…).</summary>
    public string? Kind { get; init; }
    public string? Model { get; init; }
    public string? Os { get; init; }
    public string? Url { get; init; }
    public string? Notes { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>Other columns, kept as fields (name = the column's header).</summary>
    public IReadOnlyList<(string Name, string Value)> Extra { get; init; } = [];
}

/// <summary>What importing a device list would do: one command (one undo step) and a report.</summary>
public enum DeviceListOutcome { Updated, Added, Unchanged, Skipped }

/// <summary>
/// What one row of a device list does, for the summary before the import: the card it found and how, what changes; or the
/// new card, what it is and where it goes; or why the row was skipped. Texts are English templates with values
/// (<see cref="ImportWarning"/>), translated where they are shown.
/// </summary>
public sealed record DeviceListLine(int Row, string Name, DeviceListOutcome Outcome)
{
    /// <summary>How an updated or unchanged row found its card: "by name", "by IP {0}", "by MAC {0}".</summary>
    public ImportWarning? Match { get; init; }
    /// <summary>A new card: what it is, as the editor calls it ("Docker container"; English, translated where shown).</summary>
    public string? NewKind { get; init; }
    /// <summary>A new device whose kind has no template: the tab text it gets ("printer").</summary>
    public string? NewType { get; init; }
    /// <summary>A new item: where it goes ("nas › Docker").</summary>
    public string? Place { get; init; }
    /// <summary>What changes, what a new card gets, or why the row was skipped.</summary>
    public ImmutableList<ImportWarning> Details { get; init; } = [];
}

/// <summary>What importing a device list would do: one command (one undo step), a line per row, and notes for the whole list.</summary>
public sealed record DeviceListResult(Batch? Command, ImmutableList<DeviceListLine> Lines, ImmutableList<ImportWarning> Warnings)
{
    public int Updated => Lines.Count(l => l.Outcome == DeviceListOutcome.Updated);
    public int Added => Lines.Count(l => l.Outcome == DeviceListOutcome.Added);
    public int Unchanged => Lines.Count(l => l.Outcome == DeviceListOutcome.Unchanged);
    public int Skipped => Lines.Count(l => l.Outcome == DeviceListOutcome.Skipped);
    /// <summary>Rows that found a card or made one.</summary>
    public int Rows => Updated + Added + Unchanged;
}

/// <summary>
/// Reads a device list that a collector or a spreadsheet made (CSV with a header row, or a JSON array of objects) and turns it
/// into changes to the open diagram. Columns: <c>name</c>, <c>ip</c>, <c>mac</c>, <c>parent</c>, <c>medium</c>
/// (ethernet / wifi / vpn), <c>network</c>, <c>kind</c>; also <c>model</c>, <c>os</c>, <c>url</c>, <c>notes</c>, <c>tags</c>;
/// any other column becomes a field. A row matches an existing device or item by name, then IP, then MAC and updates it;
/// other rows become devices, or items when <c>parent</c> names a device.
/// </summary>
public static class DeviceList
{
    /// <summary>Does the text look like a device list (a CSV header or a JSON list with name, ip or mac)?</summary>
    public static bool Looks(string text)
    {
        try
        {
            Parse(text);
            return true;
        }
        catch (FormatException) { return false; }
    }

    /// <summary>The rows of a CSV or JSON device list. Throws <see cref="FormatException"/> with a readable message.</summary>
    public static IReadOnlyList<DeviceListRow> Parse(string text)
    {
        text = text.TrimStart('﻿');
        var t = text.TrimStart();
        if (t.StartsWith('[') || t.StartsWith('{')) return ParseJson(t);
        return ParseCsv(text);
    }

    // ------------------------------------------------------------------ reading

    /// <summary>The documented column a header means ("IP address" → ip, "runs on" → parent), or null for another column.</summary>
    public static string? ColumnFor(string header) => Key(header) switch
    {
        "name" or "hostname" or "device" or "devicename" => "name",
        "ip" or "ipaddress" or "ipv4" or "ipv4address" or "address" => "ip",
        "mac" or "macaddress" or "hwaddress" => "mac",
        "parent" or "runson" or "host" or "node" => "parent",
        "medium" or "connection" or "connectedvia" => "medium",
        "network" or "vlan" or "net" => "network",
        "kind" or "type" or "role" => "kind",
        "model" => "model",
        "os" or "operatingsystem" => "os",
        "url" or "link" or "webui" => "url",
        "notes" or "note" or "description" or "comment" => "notes",
        "tags" or "tag" => "tags",
        _ => null,
    };

    private static string Key(string header) =>
        new([.. header.Trim().ToLowerInvariant().Where(c => c is not (' ' or '_' or '-' or '.'))]);

    private static DeviceListRow Row(int line, IEnumerable<(string Header, string Value)> cells)
    {
        var row = new DeviceListRow(line);
        var extra = new List<(string, string)>();
        foreach (var (header, raw) in cells)
        {
            var v = raw.Trim();
            if (v.Length == 0) continue;
            row = ColumnFor(header) switch
            {
                "name" when row.Name is null => row with { Name = v },
                "ip" when row.Ip is null => row with { Ip = v },
                "mac" when row.Mac is null => row with { Mac = v },
                "parent" when row.Parent is null => row with { Parent = v },
                "medium" when row.Medium is null => row with { Medium = v },
                "network" when row.Network is null => row with { Network = v },
                "kind" when row.Kind is null => row with { Kind = v },
                "model" when row.Model is null => row with { Model = v },
                "os" when row.Os is null => row with { Os = v },
                "url" when row.Url is null => row with { Url = v },
                "notes" when row.Notes is null => row with { Notes = v },
                "tags" => row with { Tags = [.. row.Tags, .. v.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] },
                _ => Extra(row, header, v, extra),
            };
        }
        return row with { Extra = extra };
    }

    private static DeviceListRow Extra(DeviceListRow row, string header, string value, List<(string, string)> extra)
    {
        if (header.Trim().Length > 0) extra.Add((header.Trim(), value));
        return row;
    }

    private static IReadOnlyList<DeviceListRow> ParseJson(string text)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException e) { throw new FormatException($"the JSON can't be read: {e.Message}"); }
        var list = root switch
        {
            JsonArray a => a,
            JsonObject o => o.FirstOrDefault(kv => kv.Value is JsonArray && Key(kv.Key) is "devices" or "hosts" or "items" or "clients" or "nodes").Value as JsonArray,
            _ => null,
        } ?? throw new FormatException("the JSON is not a list of devices (expected [ { \"name\": …, \"ip\": … }, … ])");
        var rows = new List<DeviceListRow>();
        var line = 0;
        foreach (var entry in list)
        {
            line++;
            if (entry is not JsonObject o) continue;
            rows.Add(Row(line, o.Select(kv => (kv.Key, Scalar(kv.Value)))));
        }
        if (rows.Count > 0 && rows.All(r => r.Name is null && r.Ip is null && r.Mac is null))
            throw new FormatException("the JSON objects have no name, ip or mac");
        return rows;
    }

    private static string Scalar(JsonNode? v) => v switch
    {
        JsonValue x when x.TryGetValue<string>(out var s) => s,
        JsonValue x => x.ToJsonString(),
        JsonArray a => string.Join(", ", a.Select(Scalar).Where(s => s.Length > 0)),
        _ => "",
    };

    private static IReadOnlyList<DeviceListRow> ParseCsv(string text)
    {
        var lines = CsvRecords(text).Where(r => r.Cells.Any(c => c.Trim().Length > 0)).ToList();
        if (lines.Count == 0) throw new FormatException("the file is empty");
        var header = lines[0].Cells;
        if (!header.Any(h => ColumnFor(h) is "name" or "ip" or "mac"))
            throw new FormatException("the first line must name the columns, with at least name, ip or mac");
        return [.. lines.Skip(1).Select(r => Row(r.Line, header.Select((h, i) => (h, i < r.Cells.Count ? r.Cells[i] : ""))))];
    }

    /// <summary>RFC 4180 records: quoted cells may hold commas, quotes ("") and line breaks. The separator is the comma, the
    /// semicolon or the tab, whichever the first line uses most.</summary>
    private static IEnumerable<(int Line, List<string> Cells)> CsvRecords(string text)
    {
        var firstLine = text.Split('\n')[0];
        var sep = new[] { ',', ';', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false, any = false;
        int line = 1, start = 1;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else
                {
                    if (c == '\n') line++;
                    cell.Append(c);
                }
                continue;
            }
            if (c == '"' && cell.ToString().Trim().Length == 0) { quoted = true; cell.Clear(); any = true; }
            else if (c == sep) { cells.Add(cell.ToString()); cell.Clear(); any = true; }
            else if (c == '\n')
            {
                cells.Add(cell.ToString().TrimEnd('\r'));
                yield return (start, cells);
                (cells, any) = ([], false);
                cell.Clear();
                start = ++line;
            }
            else { cell.Append(c); any = true; }
        }
        if (quoted) throw new FormatException($"line {start}: a quote is not closed");
        if (any || cell.Length > 0)
        {
            cells.Add(cell.ToString().TrimEnd('\r'));
            yield return (start, cells);
        }
    }

    // ------------------------------------------------------------------ planning

    /// <summary>
    /// The changes the rows make to <paramref name="p"/>, as one batch, and what they are. Rows match existing devices and
    /// items by name (narrowed by parent when several share it), then by IP, then by MAC. A match gets the row's IP, MAC (as the
    /// field MAC), network, model, OS, link, tags and other columns as fields; an item moves to the row's parent. A row without a
    /// match becomes an item in its parent, or a device. Networks the diagram doesn't have yet are added. New devices are
    /// placed below the diagram.
    /// </summary>
    public static DeviceListResult Plan(Project p, IReadOnlyList<DeviceListRow> rows) => new Planner(p).Run(rows);

    private sealed class Planner(Project start)
    {
        private Project _p = start;
        private readonly List<Command> _cmds = [];
        private readonly List<ImportWarning> _warn = [];
        private readonly List<DeviceListLine> _lines = [];
        private readonly Dictionary<string, int> _matched = [];
        /// <summary>Notes about the row being planned (what changes, what went wrong), collected into its line.</summary>
        private List<ImportWarning> _details = [];

        private void Warn(string text, params string[] args) => _warn.Add(new ImportWarning(text, args));

        /// <summary>A note for the row being planned.</summary>
        private void Note(string text, params string[] args) => _details.Add(new ImportWarning(text, args));

        private static string N(string english) => english;

        private static string L(int line) => line.ToString(CultureInfo.InvariantCulture);

        /// <summary>Apply now (so later rows see it) and keep it for the batch. False when the command was refused.</summary>
        private bool Do(Command c, out CommandResult result)
        {
            result = c.Apply(_p);
            if (!result.Ok)
            {
                Note(N("refused: {0}"), result.Error!);
                return false;
            }
            _p = result.Project!;
            _cmds.Add(c);
            return true;
        }

        private bool Do(Command? c) => c is null || Do(c, out _);

        public DeviceListResult Run(IReadOnlyList<DeviceListRow> rows)
        {
            foreach (var row in rows)
            {
                _details = [];
                var label = row.Name ?? row.Ip ?? row.Mac;
                if (label is null)
                {
                    Skip(row, L(row.Line), N("no name, IP or MAC"));
                    continue;
                }
                var (match, how, why) = Match(row);
                if (match is null && why is not null)
                {
                    _details.Add(why);
                    Skip(row, label);
                    continue;
                }
                if (match is not null && _matched.TryGetValue(match.Id, out var earlier))
                {
                    Skip(row, label, N("the same card as row {0} ({1})"), L(earlier), Named(match));
                    continue;
                }
                if (match is not null)
                {
                    _matched[match.Id] = row.Line;
                    var before = _cmds.Count;
                    Update(match, row);
                    var changed = _cmds.Count > before;
                    if (!changed && _details.Count == 0) Note(N("nothing new"));
                    _lines.Add(new DeviceListLine(row.Line, row.Name ?? Named(match), changed ? DeviceListOutcome.Updated : DeviceListOutcome.Unchanged)
                    {
                        Match = how,
                        Details = [.. _details],
                    });
                }
                else if (Add(row, label) is { } line)
                {
                    _matched[line.Id] = row.Line;
                    _lines.Add(line.Line);
                }
                else Skip(row, label);
            }
            // new devices go where they belong in the diagram, never into the panels' column
            foreach (var move in AutoPlace.PlaceNew(_p))
            {
                var r = move.Apply(_p);
                if (!r.Ok) continue;
                _p = r.Project!;
                _cmds.Add(move);
            }
            var batch = _cmds.Count == 0 ? null : new Batch { Commands = [.. _cmds], Name = "Import device list" };
            return new DeviceListResult(batch, [.. _lines], [.. _warn]);
        }

        private void Skip(DeviceListRow row, string name, string? text = null, params string[] args)
        {
            if (text is not null) Note(text, args);
            _lines.Add(new DeviceListLine(row.Line, name, DeviceListOutcome.Skipped) { Details = [.. _details] });
        }

        private static string Named(Node n) => string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName;

        private IEnumerable<Node> Cards => _p.Nodes.Where(n => n is DeviceNode or ItemNode);

        // ---- matching

        /// <summary>
        /// The card a row stands for: by name (narrowed by the parent when several share it), else by IP, else by MAC; with how
        /// it was found. No card and a reason when the row could mean several cards: then it is skipped, not added again.
        /// </summary>
        private (Node? Card, ImportWarning? How, ImportWarning? Ambiguous) Match(DeviceListRow row)
        {
            ImportWarning? ambiguous = null;
            if (row.Name is { } name)
            {
                var named = Cards.Where(n => Named(n).Equals(name, StringComparison.OrdinalIgnoreCase) || n.Id == name).ToList();
                if (named.Count > 1 && row.Parent is not null && Container(row.Parent) is { } parent)
                    named = [.. named.Where(n => n.Parent == parent.Id || HostOf(n)?.Id == parent.Id)];
                if (named.Count == 1) return (named[0], new ImportWarning(N("by name")), null);
                if (named.Count > 1)
                    ambiguous = new ImportWarning(N("{0} cards are called “{1}”: give the row a parent, an IP or a MAC that tells them apart"), named.Count.ToString(CultureInfo.InvariantCulture), name);
            }
            if (Redactor.ParseIp(row.Ip) is { } ip)
            {
                var byIp = Cards.Where(n => Redactor.ParseIp(IpOf(n))?.Equals(ip) == true).ToList();
                if (byIp.Count == 1) return (byIp[0], new ImportWarning(N("by IP {0}"), ip.ToString()), null);
                if (byIp.Count > 1) ambiguous ??= new ImportWarning(N("{0} cards have the IP {1}"), byIp.Count.ToString(CultureInfo.InvariantCulture), ip.ToString());
            }
            if (MacKey(row.Mac) is { Length: > 0 } mac)
            {
                var byMac = Cards.Where(n => n.Fields?.Any(f => IsMacField(f.Name) && MacKey(f.Value) == mac) == true).ToList();
                if (byMac.Count == 1) return (byMac[0], new ImportWarning(N("by MAC {0}"), row.Mac!.Trim()), null);
                if (byMac.Count > 1) ambiguous ??= new ImportWarning(N("{0} cards have the MAC {1}"), byMac.Count.ToString(CultureInfo.InvariantCulture), row.Mac!.Trim());
            }
            return (null, null, ambiguous);
        }

        private string? IpOf(Node n) => n switch
        {
            DeviceNode d => d.Ip,
            ItemNode i => Search.FullIp(_p, i) ?? i.Ip,
            _ => null,
        };

        private static bool IsMacField(string name) => Key(name) is "mac" or "macaddress";

        private static string? MacKey(string? mac) =>
            mac is null ? null : new string([.. mac.ToLowerInvariant().Where(char.IsAsciiHexDigit)]);

        private DeviceNode? HostOf(Node n)
        {
            for (var cur = _p.Find(n.Parent ?? ""); cur is not null; cur = _p.Find(cur.Parent ?? ""))
                if (cur is DeviceNode d) return d;
            return null;
        }

        /// <summary>A node that can hold an item, by key, else by name: a device first, then a zone or a group.</summary>
        private Node? Container(string text)
        {
            var t = text.Trim();
            if (_p.Find(t) is { } byId && byId is DeviceNode or ZoneNode or GroupNode) return byId;
            bool Is(Node n) => Named(n).Equals(t, StringComparison.OrdinalIgnoreCase);
            return _p.Nodes.OfType<DeviceNode>().FirstOrDefault(Is)
                   ?? _p.Nodes.FirstOrDefault(n => n is ZoneNode or GroupNode && Is(n));
        }

        // ---- networks

        /// <summary>The network a row names (key, name or label), added when the diagram doesn't have it; an overlay when
        /// the row is on a VPN.</summary>
        private Vlan? Network(DeviceListRow row, bool overlay)
        {
            if (row.Network is not { } wanted)
            {
                if (!overlay) return null;
                // on a VPN without a network: the only overlay network, or the one the medium names ("tailscale")
                var overlays = _p.Vlans.Where(v => v.Overlay).ToList();
                return overlays.Count == 1 ? overlays[0]
                    : overlays.FirstOrDefault(v => v.Name.Equals(row.Medium, StringComparison.OrdinalIgnoreCase) || v.Tag?.Equals(row.Medium, StringComparison.OrdinalIgnoreCase) == true);
            }
            var t = wanted.Trim();
            var found = _p.FindVlan(t)
                        ?? _p.Vlans.FirstOrDefault(v => v.Name.Equals(t, StringComparison.OrdinalIgnoreCase))
                        ?? _p.Vlans.FirstOrDefault(v => v.Tag?.Equals(t, StringComparison.OrdinalIgnoreCase) == true)
                        ?? _p.Vlans.FirstOrDefault(v => v.VlanId is { } id && id.ToString(CultureInfo.InvariantCulture) == t);
            if (found is not null) return found;
            var fresh = Template.NewNetwork(_p, n => $"Network {n}") with
            {
                Id = Ids.Unique(t, _p.HasId),
                Name = t,
                Overlay = overlay,
            };
            if (!Do(new AddVlan { Vlan = fresh }, out _)) return null;
            Warn("Added the network {0} for row {1}: set its subnet and colour in the Networks tab.", t, L(row.Line));
            return fresh;
        }

        private static bool OnVpn(DeviceListRow row) =>
            Key(row.Medium ?? "") is "vpn" or "tailscale" or "zerotier" or "wireguard" or "netbird" or "headscale" or "overlay";

        private static bool OnWifi(DeviceListRow row) => Key(row.Medium ?? "") is "wifi" or "wireless" or "wlan";

        /// <summary>The node with the row's network: an overlay network makes it a member, another one is its network (an item
        /// on its zone's network keeps none of its own).</summary>
        private Node WithNetwork(Node n, DeviceListRow row)
        {
            var net = Network(row, OnVpn(row));
            if (net is null) return n;
            if (net.Overlay)
            {
                if (n.OverlayIds.Contains(net.Id)) return n;
                return n switch
                {
                    DeviceNode d => d with { Overlays = [.. d.Overlays ?? [], net.Id] },
                    ItemNode i => i with { Overlays = [.. i.Overlays ?? [], net.Id] },
                    _ => n,
                };
            }
            return n switch
            {
                DeviceNode d => d with { Vlan = net.Id },
                ItemNode i => i with { Vlan = Search.NetworkOf(_p, i with { Vlan = null }) == net.Id ? null : net.Id },
                _ => n,
            };
        }

        /// <summary>The node with the row's MAC, other columns as fields, model, OS, link, notes (only where there are none yet) and tags.</summary>
        private static Node WithDetails(Node n, DeviceListRow row, bool fresh)
        {
            var fields = n.Fields ?? [];
            void Set(string name, string value)
            {
                var at = fields.FindIndex(f => Key(f.Name) == Key(name) || (IsMacField(name) && IsMacField(f.Name)));
                if (at >= 0) fields = fields.SetItem(at, fields[at] with { Value = value });
                else if (fields.Count < Command.MaxFields) fields = fields.Add(new NodeField { Name = name, Value = value });
            }
            if (row.Mac is { } mac) Set("MAC", mac);
            foreach (var (name, value) in row.Extra) Set(name, value);
            n = n with { Fields = fields.IsEmpty ? null : fields };
            if (row.Tags.Count > 0)
            {
                var own = n.Tags ?? [];
                n = n with { Tags = own.AddRange(row.Tags.Where(t => !own.Contains(t, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)) };
            }
            if (row.Url is { } url && Command.IsWebUrl(url)) n = n with { Url = url };
            if (row.Notes is { } notes && (fresh || string.IsNullOrWhiteSpace(n.Notes))) n = n with { Notes = notes };
            if (n is DeviceNode d) n = d with { Model = row.Model ?? d.Model, Os = row.Os ?? d.Os };
            return n;
        }

        // ---- updating

        private void Update(Node n, DeviceListRow row)
        {
            var after = n;
            if (row.Ip is { } ip && Redactor.ParseIp(ip) is var parsed && !(parsed is not null && Redactor.ParseIp(IpOf(n))?.Equals(parsed) == true))
                after = after switch
                {
                    DeviceNode d => d with { Ip = ip },
                    ItemNode i => i with { Ip = Inventory.IpToStore(_p, i, ip) },
                    _ => after,
                };
            after = WithNetwork(after, row);
            after = WithDetails(after, row, fresh: false);
            var before = _p.Find(n.Id)!;
            var was = _p;
            if (Do(Edits.Node(before, after))) Changes(was, before);

            if (row.Parent is { } parentText)
            {
                if (n is not ItemNode) Note(N("a device keeps its place: the parent “{0}” is left out"), parentText);
                else if (Container(parentText) is not { } parent) Note(N("there is no device called “{0}”, so it stays where it is"), parentText);
                else if (!(parent is DeviceNode && HostOf(n)?.Id == parent.Id) && n.Parent != parent.Id)
                {
                    var into = Into(parent, ((ItemNode)n).Type);
                    if (Do(new ReparentNode { Id = n.Id, Parent = into.Id, Index = null }) && _p.Find(n.Id) is ItemNode moved)
                    {
                        if (into is ZoneNode) Do(Edits.Node(moved, moved with { Column = LastColumn(into.Id, n.Id) }));
                        Note(N("moves to {0}"), PathOf(into));
                    }
                }
            }
            if (OnWifi(row)) WifiLink(n.Id, row);
        }

        /// <summary>Notes for what an update changed on a card (before → the card now).</summary>
        private void Changes(Project was, Node before)
        {
            var now = _p.Find(before.Id)!;
            string? Ip(Node n) => n switch { DeviceNode d => d.Ip, ItemNode i => Search.FullIp(_p, i) ?? i.Ip, _ => null };
            var (ipBefore, ipNow) = (before is ItemNode ib ? Search.FullIp(was, ib) ?? ib.Ip : Ip(before), Ip(now));
            if (ipNow != ipBefore && ipNow is not null)
            {
                if (ipBefore is null) Note(N("IP {0}"), ipNow);
                else Note(N("IP {0} → {1}"), ipBefore, ipNow);
            }
            var (netBefore, netNow) = (Search.NetworkOf(was, before), Search.NetworkOf(_p, now));
            if (netNow != netBefore && netNow is not null) Note(N("network {0}"), _p.FindVlan(netNow)?.Name ?? netNow);
            foreach (var o in now.OverlayIds.Except(before.OverlayIds)) Note(N("member of {0}"), _p.FindVlan(o)?.Name ?? o);
            var oldFields = before.Fields ?? [];
            foreach (var f in now.Fields ?? [])
            {
                var old = oldFields.FirstOrDefault(x => x.Name == f.Name);
                if (old?.Value == f.Value) continue;
                if (IsMacField(f.Name)) Note(old is null ? N("MAC {0} added") : N("MAC {0} → {1}"), old is null ? [f.Value] : [old.Value, f.Value]);
                else Note(N("{0}: {1}"), f.Name, f.Value);
            }
            if (now is DeviceNode dn && before is DeviceNode db)
            {
                if (dn.Model != db.Model && dn.Model is not null) Note(N("model {0}"), dn.Model);
                if (dn.Os != db.Os && dn.Os is not null) Note(N("OS {0}"), dn.Os);
            }
            var newTags = (now.Tags ?? []).Except(before.Tags ?? []).ToList();
            if (newTags.Count > 0) Note(N("tags {0}"), string.Join(", ", newTags));
            if (now.Url != before.Url && now.Url is not null) Note(N("link {0}"), now.Url);
            if (now.Notes != before.Notes) Note(N("notes"));
        }

        // ---- adding

        private (string Id, DeviceListLine Line)? Add(DeviceListRow row, string name)
        {
            Node? parent = null;
            if (row.Parent is { } parentText)
            {
                parent = Container(parentText);
                if (parent is null) Note(N("there is no device called “{0}”, so it is added as a device"), parentText);
            }
            Node n = parent is not null ? NewItem(row, name, parent) : NewDevice(row, name);
            n = WithNetwork(n, row);
            n = WithDetails(n, row, fresh: true);
            if (!Do(new AddNode { Node = n }, out var r)) return null;
            var id = r.Created.FirstOrDefault() ?? n.Id;
            var added = _p.Find(id)!;
            // what the new card gets, in the order the summary reads it
            if (row.Ip is not null) Note(N("IP {0}"), row.Ip.Trim());
            // its own network (an item on its zone's network has none of its own; the place says the zone)
            if (((added as DeviceNode)?.Vlan ?? (added as ItemNode)?.Vlan) is { } net) Note(N("network {0}"), _p.FindVlan(net)?.Name ?? net);
            foreach (var o in added.OverlayIds) Note(N("member of {0}"), _p.FindVlan(o)?.Name ?? o);
            if (row.Mac is { } mac) Note(N("MAC {0}"), mac.Trim());
            if (OnWifi(row)) WifiLink(id, row);
            var type = added is DeviceNode d && Template.KindName(d) == "Device" && d.Type is { Length: > 0 } t && t != "device" ? t : null;
            return (id, new DeviceListLine(row.Line, name, DeviceListOutcome.Added)
            {
                NewKind = Template.KindName(added),
                NewType = type,
                Place = added.Parent is { } ? PathOf(_p.Find(added.Parent)!) : null,
                Details = [.. _details],
            });
        }

        /// <summary>"nas › Docker": the containers around a node and the node, by name.</summary>
        private string PathOf(Node n)
        {
            var names = new List<string> { Named(n) };
            for (var cur = _p.Find(n.Parent ?? ""); cur is not null; cur = _p.Find(cur.Parent ?? "")) names.Insert(0, Named(cur));
            return string.Join(" › ", names);
        }

        /// <summary>Words a zone's name may start with for an item type ("Docker", "Storage" for pools, "VMs", "Containers").</summary>
        private static string[] ZoneWords(string type) => type.Trim().ToUpperInvariant() switch
        {
            "DOCKER" => ["docker"],
            "CT" => ["ct", "lxc", "container"],
            "VM" => ["vm", "virtual"],
            "APP" => ["app"],
            "POD" => ["pod", "k8s", "kubernetes"],
            "POOL" or "SHARE" => ["storage", "pool", "share"],
            var other => [other.ToLowerInvariant()],
        };

        /// <summary>
        /// Where an item for a device goes: the device's zone that holds items of the same type already (the one with most),
        /// else a zone named like the type ("Docker", "Storage" for a pool), else the device itself (a wide card). A zone or
        /// group the row names is taken as it is.
        /// </summary>
        private Node Into(Node parent, string type)
        {
            if (parent is not DeviceNode d) return parent;
            var zones = _p.Children(d.Id).OfType<ZoneNode>().ToList();
            if (zones.Count == 0) return parent;
            var byItems = zones
                .Select(z => (Zone: z, Count: _p.Descendants(z.Id).OfType<ItemNode>().Count(i => i.Type.Equals(type, StringComparison.OrdinalIgnoreCase))))
                .Where(x => x.Count > 0).OrderByDescending(x => x.Count).FirstOrDefault().Zone;
            if (byItems is not null) return byItems;
            var words = ZoneWords(type);
            static IEnumerable<string> WordsOf(string s) => s.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(w => w.Split(['-', '_', '/', '·'], StringSplitOptions.RemoveEmptyEntries));
            return zones.FirstOrDefault(z => WordsOf(z.Name).Any(w => words.Any(w.StartsWith))) ?? parent;
        }

        /// <summary>The column of the last chip or group in a zone (so a new chip goes last), 0 in an empty zone.</summary>
        private int LastColumn(string zoneId, string except) =>
            _p.Children(zoneId).Where(c => c.Id != except).LastOrDefault() switch
            {
                ItemNode i => i.Column,
                GroupNode g => g.Column,
                _ => 0,
            };

        private static readonly Dictionary<string, string> DeviceKinds = new()
        {
            ["router"] = "firewall",
            ["gateway"] = "firewall",
            ["firewall"] = "firewall",
            ["modem"] = "isp",
            ["ont"] = "isp",
            ["isp"] = "isp",
            ["switch"] = "switch",
            ["ap"] = "ap",
            ["accesspoint"] = "ap",
            ["mesh"] = "ap",
            ["server"] = "server",
            ["hypervisor"] = "server",
            ["proxmox"] = "server",
            ["nas"] = "nas",
            ["storage"] = "nas",
            ["sbc"] = "sbc",
            ["pi"] = "sbc",
            ["raspberrypi"] = "sbc",
            ["singleboardpc"] = "sbc",
            ["workstation"] = "workstation",
            ["desktop"] = "workstation",
            ["laptop"] = "workstation",
            ["pc"] = "workstation",
            ["computer"] = "workstation",
            ["phone"] = "client",
            ["tablet"] = "client",
            ["client"] = "client",
            ["mobile"] = "client",
            ["tv"] = "client",
            ["ups"] = "ups",
            ["pdu"] = "pdu",
            ["vps"] = "cloud",
            ["cloud"] = "cloud",
        };

        private static readonly Dictionary<string, string> ItemKinds = new()
        {
            ["ct"] = "ct",
            ["lxc"] = "ct",
            ["vm"] = "vm",
            ["qemu"] = "vm",
            ["virtualmachine"] = "vm",
            ["docker"] = "docker",
            ["container"] = "docker",
            ["app"] = "app",
            ["application"] = "app",
            ["service"] = "app",
            ["pod"] = "pod",
            ["pool"] = "pool",
        };

        private static Template? TemplateFor(string? kind, string nodeKind, Dictionary<string, string> synonyms)
        {
            if (kind is null) return null;
            var k = Key(kind);
            if (synonyms.TryGetValue(k, out var key)) return Template.Find(key);
            return Template.All.FirstOrDefault(t => t.Kind == nodeKind && (t.Key == k || Key(t.Label) == k));
        }

        private static DeviceNode NewDevice(DeviceListRow row, string name)
        {
            var t = TemplateFor(row.Kind, "device", DeviceKinds);
            var d = (DeviceNode)(t ?? Template.Find("device")!).Create();
            d = d with { Name = name, Ip = row.Ip };
            // a kind without a template: the tab says what it is ("printer"), the role too where there is one ("iot", "kvm")
            if (t is null && row.Kind is { } kind)
                d = d with { Type = kind.Trim().ToLowerInvariant(), Role = Key(kind) is "iot" or "kvm" ? Key(kind) : d.Role };
            return d;
        }

        private ItemNode NewItem(DeviceListRow row, string name, Node parent)
        {
            var t = TemplateFor(row.Kind, "item", ItemKinds) ?? (row.Kind is null ? Template.ContainerFor(_p, parent.Id) : null);
            var i = (ItemNode)(t ?? Template.Find("app")!).Create();
            if (t is null && row.Kind is { } kind)
                i = i with { Type = kind.Trim().ToUpperInvariant() is var ty && ty.Length <= Command.MaxTypeLength ? ty : ty[..Command.MaxTypeLength], Icons = [] };
            // into the device's zone for this type ("Docker" for a Docker container), last
            var into = Into(parent, i.Type);
            return i with { Name = name, Parent = into.Id, Ip = row.Ip, Column = into is ZoneNode ? LastColumn(into.Id, "") : 0 };
        }

        // ---- Wi-Fi

        /// <summary>A Wi-Fi link from the access point that sends the row's network (or the only one) to the node, unless it
        /// has a Wi-Fi link already.</summary>
        private void WifiLink(string id, DeviceListRow row)
        {
            if (_p.Links.Any(l => l.Kind == LinkKind.Wireless && l.Touches(id))) return;
            var net = row.Network is null ? null : Network(row, overlay: false);
            var senders = _p.Nodes.OfType<DeviceNode>().Where(d => d.Id != id && (d.Role == "ap" || d.Ssids.Count > 0)).ToList();
            var ap = (net is null ? null : senders.Where(d => d.Ssids.Any(s => s.Vlan == net.Id || s.Vlans.Contains(net.Id))).ToList() is [var one] ? one : null)
                     ?? (senders.Where(d => d.Role == "ap").ToList() is [var onlyAp] ? onlyAp : null)
                     ?? (senders is [var onlySender] ? onlySender : null);
            if (ap is null)
            {
                Note(N("on Wi-Fi, but there is no single access point to link it to: draw the Wi-Fi link in the diagram"));
                return;
            }
            var ssid = net is null ? null : ap.Ssids.Where(s => s.Vlan == net.Id).ToList() is [var s1] ? s1.Name : null;
            var connect = Connections.NewLink(_p, LinkKind.Wireless, ap.Id, id, ssid);
            if (net is { Overlay: false }) connect = connect with { Link = connect.Link with { Vlan = net.Id } };
            if (!Do(connect)) return;
            var netName = net is { Overlay: false } ? net.Name : _p.FindVlan(connect.Link.Vlan ?? "")?.Name;
            if (netName is null) Note(N("Wi-Fi from {0}"), Named(ap));
            else Note(N("Wi-Fi from {0} ({1})"), Named(ap), netName);
        }
    }
}
