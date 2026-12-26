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
    /// <summary>The row's key in the list, for other rows' <see cref="Parent"/> (a collector's "router", "switch").</summary>
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? Ip { get; init; }
    /// <summary>Gets its address by DHCP (the column dhcp, or "DHCP" as the IP); null: the list doesn't say.</summary>
    public bool? Dhcp { get; init; }
    public string? Mac { get; init; }
    /// <summary>
    /// Where it is: the device it is connected to (upstream: a switch, an access point, the router), or, without a
    /// <see cref="Medium"/>, the device (or zone) it runs on. Another row's id or name, or a card's name or key.
    /// </summary>
    public string? Parent { get; init; }
    /// <summary>How it reaches its parent: ethernet, wifi, vpn, bluetooth, zigbee…; virtual (or none) for something that runs on it.</summary>
    public string? Medium { get; init; }
    /// <summary>A network's name or key; an overlay network (Tailscale) makes it a member.</summary>
    public string? Network { get; init; }
    /// <summary>What it is: a device template or role (server, nas, ap, phone…) or an item type (vm, ct, docker, app…).</summary>
    public string? Kind { get; init; }
    /// <summary>The id of the device template a new card is made from (the inventory's add row); wins over <see cref="Kind"/>.</summary>
    public string? Template { get; init; }
    public string? Model { get; init; }
    /// <summary>The maker; joins the model ("Ubiquiti U6 Lite"), else becomes the field Vendor.</summary>
    public string? Vendor { get; init; }
    /// <summary>The firmware or software version it runs: the field Firmware.</summary>
    public string? Firmware { get; init; }
    /// <summary>A newer version that is available: the field "Update available" (while it differs from <see cref="Firmware"/>).</summary>
    public string? Update { get; init; }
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
    /// <summary>The new link to its parent: "cable from switch, port 3", "Wi-Fi from ap", "Bluetooth from host".</summary>
    public ImportWarning? Via { get; init; }
    /// <summary>The row runs inside its parent: an item there (new, moved there, or there already).</summary>
    public bool Inside { get; init; }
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
    /// <summary>Rows that get a new link to their parent (a cable, Wi-Fi, a tunnel…).</summary>
    public int Connected => Lines.Count(l => l.Via is not null);
    /// <summary>Rows that run inside their parent (items).</summary>
    public int Inside => Lines.Count(l => l.Inside);
}

/// <summary>
/// Reads a device list that a collector or a spreadsheet made (CSV with a header row, or a JSON array of objects) and turns it
/// into changes to the open diagram. Columns: <c>id</c>, <c>name</c>, <c>ip</c>, <c>mac</c>, <c>parent</c>, <c>medium</c>
/// (ethernet / wifi / vpn / bluetooth… / virtual), <c>network</c>, <c>kind</c>; also <c>vendor</c>, <c>model</c>, <c>version</c>,
/// <c>available_version</c>, <c>os</c>, <c>url</c>, <c>notes</c>, <c>tags</c>; any other column becomes a field. A row matches
/// an existing device or item by name, then IP, then MAC and updates it; other rows become devices. <c>parent</c> is the device
/// a row is connected to (by its medium: a cable, Wi-Fi, a tunnel…), or the device it runs on when there is no medium, the
/// medium is virtual or the kind is an item type: then the row is an item there.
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
        "id" => "id",
        "name" or "hostname" or "device" or "devicename" => "name",
        "ip" or "ipaddress" or "ipv4" or "ipv4address" or "address" => "ip",
        "dhcp" => "dhcp",
        "mac" or "macaddress" or "hwaddress" => "mac",
        "parent" or "runson" or "host" or "node" or "uplink" or "upstream" or "connectedto" => "parent",
        "medium" or "connection" or "connectedvia" => "medium",
        "network" or "vlan" or "net" => "network",
        "kind" or "type" or "role" => "kind",
        "model" => "model",
        "vendor" or "manufacturer" or "make" or "brand" => "vendor",
        "version" or "firmware" or "firmwareversion" or "swversion" => "firmware",
        "availableversion" or "latestversion" or "updateavailable" or "newversion" => "update",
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
                "id" when row.Id is null => row with { Id = v },
                "name" when row.Name is null => row with { Name = v },
                "ip" when row.Ip is null => row with { Ip = v },
                "dhcp" when row.Dhcp is null && YesNo(v) is { } on => row with { Dhcp = on },
                "mac" when row.Mac is null => row with { Mac = v },
                "parent" when row.Parent is null => row with { Parent = v },
                "medium" when row.Medium is null => row with { Medium = v },
                "network" when row.Network is null => row with { Network = v },
                "kind" when row.Kind is null => row with { Kind = v },
                "model" when row.Model is null => row with { Model = v },
                "vendor" when row.Vendor is null => row with { Vendor = v },
                "firmware" when row.Firmware is null => row with { Firmware = v },
                "update" when row.Update is null => row with { Update = v },
                "os" when row.Os is null => row with { Os = v },
                "url" when row.Url is null => row with { Url = v },
                "notes" when row.Notes is null => row with { Notes = v },
                "tags" => row with { Tags = [.. row.Tags, .. v.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] },
                _ => Extra(row, header, v, extra),
            };
        }
        return row with { Extra = extra };
    }

    /// <summary>A yes/no cell ("DHCP" is what the inventory's own export writes); null for other text, which stays a field.</summary>
    private static bool? YesNo(string value) => value.ToLowerInvariant() switch
    {
        "yes" or "true" or "1" or "on" or "x" or "dhcp" => true,
        "no" or "false" or "0" or "off" or "static" => false,
        _ => null,
    };

    private static DeviceListRow Extra(DeviceListRow row, string header, string value, List<(string, string)> extra)
    {
        if (header.Trim().Length > 0) extra.Add((header.Trim(), value));
        return row;
    }

    private static IReadOnlyList<DeviceListRow> ParseJson(string text)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException e) { throw new ImportException("the JSON can't be read: {0}", e.Message); }
        var list = root switch
        {
            JsonArray a => a,
            JsonObject o => o.FirstOrDefault(kv => kv.Value is JsonArray && Key(kv.Key) is "devices" or "hosts" or "items" or "clients" or "nodes").Value as JsonArray,
            _ => null,
        } ?? throw new ImportException("the JSON is not a list of devices (expected [ { \"name\": …, \"ip\": … }, … ])");
        var rows = new List<DeviceListRow>();
        var line = 0;
        foreach (var entry in list)
        {
            line++;
            if (entry is not JsonObject o) continue;
            rows.Add(Row(line, o.Select(kv => (kv.Key, Scalar(kv.Value)))));
        }
        if (rows.Count > 0 && rows.All(r => r.Name is null && r.Ip is null && r.Mac is null))
            throw new ImportException("the JSON objects have no name, ip or mac");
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
        if (lines.Count == 0) throw new ImportException("the file is empty");
        var header = lines[0].Cells;
        if (!header.Any(h => ColumnFor(h) is "name" or "ip" or "mac"))
            throw new ImportException("the first line must name the columns, with at least name, ip or mac");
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
        if (quoted) throw new ImportException("line {0}: a quote is not closed", start);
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
    /// field MAC), network, model, OS, link, tags and other columns as fields. A row without a match becomes a device, or an
    /// item when it runs on its parent. A parent is another row of the list (by id, then name; rows are planned parents first,
    /// whatever their order) or a card of the diagram. A row connected to its parent gets a link from it (a cable, Wi-Fi, a
    /// tunnel…); an item that runs on it moves there. Networks the diagram doesn't have yet are added. New devices are placed
    /// beside their kind.
    /// </summary>
    public static DeviceListResult Plan(Project p, IReadOnlyList<DeviceListRow> rows) => new Planner(p).Run(rows);

    /// <summary>
    /// One new device, as the inventory's add row makes it: from the device template <paramref name="template"/> (null: Other
    /// device, with the tab text its name suggests: "printer-office" → printer), with its IP and network (a network's key, name or VLAN number; one the diagram doesn't have yet is added), and
    /// linked from <paramref name="upstream"/> (a card's key) when given, by <paramref name="medium"/> as a device list's row is
    /// (ethernet, wifi, vpn, bluetooth…; null: the link <see cref="UpstreamLink"/> picks; a cable goes into a free port at each
    /// end). Unlike a device list's row it never updates a card with the same name, IP or MAC. The new card is placed near its
    /// upstream (<see cref="AutoPlace.PlaceNew"/>). One batch, so one undo step.
    /// </summary>
    public static DeviceListResult AddDevice(Project p, string name, string? template, string? ip = null, string? network = null, string? upstream = null,
        string? medium = null)
    {
        var row = new DeviceListRow(1)
        {
            Name = name.Trim(),
            Template = template,
            Ip = string.IsNullOrWhiteSpace(ip) ? null : ip.Trim(),
            Network = string.IsNullOrWhiteSpace(network) ? null : network.Trim(),
            Medium = string.IsNullOrWhiteSpace(medium) ? null : medium.Trim(),
        };
        if (upstream is not null && p.Find(upstream) is { } up)
        {
            var probe = (TemplateSet.BuiltIn.Find(template ?? "device") ?? TemplateSet.BuiltIn.Find("device")!).Create();
            row = row with { Parent = up.Id, Medium = row.Medium ?? MediumFor(UpstreamLink(up, probe)) };
        }
        return new Planner(p, addOnly: true).Run([row]);
    }

    /// <summary>A medium that makes a device list's row an item inside its parent (none, virtual, vm, docker…), not a link.</summary>
    public static bool RunsInside(string medium) => Planner.ViaOf(new DeviceListRow(1) { Medium = medium }) == Via.Inside;

    /// <summary>
    /// The inventory's Connected to (of a device) or Runs on (of an item) set to <paramref name="target"/>: a device gets a link
    /// from it, as <see cref="AddDevice"/> links a new one (nothing when they are linked that way already; other links stay);
    /// an item moves onto that host, into its zone for the item's type. One batch; no command when nothing changes.
    /// </summary>
    public static DeviceListResult Attach(Project p, string id, string target)
    {
        if (p.Find(id) is not { } n || p.Find(target) is not { } to) return new DeviceListResult(null, [], []);
        var row = new DeviceListRow(1) { Name = Named(n), Parent = to.Id, Medium = n is ItemNode ? null : MediumFor(UpstreamLink(to, n)) };
        return new Planner(p).Run([row], card: n);
    }

    /// <summary>
    /// The link a device gets from the device it is connected to: Wi-Fi from an access point (a switch behind one is cabled) and
    /// from a router that sends Wi-Fi to a phone or client; a tunnel to or from a cloud host; else a network cable.
    /// </summary>
    public static LinkKind UpstreamLink(Node upstream, Node device)
    {
        var (up, d) = (upstream as DeviceNode, device as DeviceNode);
        if (up?.Role == "cloud" || d?.Role == "cloud") return LinkKind.Tunnel;
        if (up?.Role == "ap" && d?.Role != "switch") return LinkKind.Wireless;
        if (up is { Ssids.Count: > 0 } && d is not null && TemplateSet.BuiltIn.Find("client") is { } client && client.Matches(d)) return LinkKind.Wireless;
        return LinkKind.Cable;
    }

    /// <summary>Words in a device's name that say what it is, beyond the device list's kinds ("fritzbox", "synology", "iphone").</summary>
    private static readonly Dictionary<string, string> NameWords = new()
    {
        ["fritz"] = "isp",
        ["fritzbox"] = "isp",
        ["speedport"] = "isp",
        ["pfsense"] = "firewall",
        ["opnsense"] = "firewall",
        ["openwrt"] = "firewall",
        ["edgerouter"] = "firewall",
        ["unifi"] = "ap",
        ["uap"] = "ap",
        ["wifi"] = "ap",
        ["sw"] = "switch",
        ["synology"] = "nas",
        ["truenas"] = "nas",
        ["qnap"] = "nas",
        ["unraid"] = "nas",
        ["pve"] = "server",
        ["esxi"] = "server",
        ["raspberry"] = "sbc",
        ["rpi"] = "sbc",
        ["iphone"] = "client",
        ["ipad"] = "client",
        ["pixel"] = "client",
        ["android"] = "client",
        ["macbook"] = "workstation",
        ["imac"] = "workstation",
        ["kvm"] = "kvm",
        ["pikvm"] = "kvm",
        ["zigbee"] = "iot",
        ["hue"] = "iot",
    };

    /// <summary>
    /// Words in a device's name for things without a template of their own: an Other device with this tab text
    /// ("printer-office" → printer, "cam-door" → camera).
    /// </summary>
    private static readonly Dictionary<string, string> TypeWords = new()
    {
        ["printer"] = "printer",
        ["camera"] = "camera",
        ["cam"] = "camera",
        ["ipcam"] = "camera",
        ["webcam"] = "camera",
        ["tv"] = "tv",
        ["television"] = "tv",
    };

    /// <summary>
    /// The template a device's name suggests ("core-switch" → switch, "nas01" → nas, "Jonas iPhone" → client): a word of the
    /// name (digits dropped) that is a device-list kind or a well-known product; null when no word says, or when the first word
    /// that says something names a thing without a template (<see cref="GuessType"/>).
    /// </summary>
    public static string? GuessTemplate(string name) => Guess(name).Template;

    /// <summary>
    /// The tab text a device's name suggests for an Other device, when its first telling word names a thing without a template
    /// of its own ("printer-office" → printer, "cam-door" → camera); null otherwise.
    /// </summary>
    public static string? GuessType(string name) => Guess(name).Type;

    private static (string? Template, string? Type) Guess(string name)
    {
        var words = new string([.. name.ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words)
        {
            if (Planner.DeviceKinds.TryGetValue(w, out var id) || NameWords.TryGetValue(w, out id)) return (id, null);
            if (TypeWords.TryGetValue(w, out var type)) return (null, type);
        }
        return (null, null);
    }

    private static string MediumFor(LinkKind kind) => kind switch
    {
        LinkKind.Wireless => "wifi",
        LinkKind.Tunnel => "vpn",
        LinkKind.Powerline => "powerline",
        _ => "ethernet",
    };

    private static string Named(Node n) => string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName;

    /// <summary>How a row with a parent relates to it, from its medium and kind.</summary>
    private enum Via { Inside, Cable, Wifi, Vpn, Console, Powerline, Radio }

    /// <param name="addOnly">Every row makes a new card, whatever cards share its name, IP or MAC (the inventory's add row).</param>
    private sealed class Planner(Project start, bool addOnly = false)
    {
        private Project _p = start;
        private readonly List<Command> _cmds = [];
        private readonly List<ImportWarning> _warn = [];
        private readonly List<DeviceListLine> _lines = [];
        private readonly Dictionary<string, int> _matched = [];
        /// <summary>The card each row (by index) found or made, for the rows whose parent it is.</summary>
        private readonly Dictionary<int, string> _cardOf = [];
        /// <summary>Notes about the row being planned (what changes, what went wrong), collected into its line.</summary>
        private List<ImportWarning> _details = [];
        /// <summary>The row being planned got a link from its parent (this one), or went inside it.</summary>
        private ImportWarning? _via;
        private bool _inside;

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
                _details.Add(new ImportWarning(N("refused: {0}"), result.Error!) { Cause = result.Reason });
                return false;
            }
            _p = result.Project!;
            _cmds.Add(c);
            return true;
        }

        private bool Do(Command? c) => c is null || Do(c, out _);

        /// <param name="card">The card the (one) row stands for, instead of finding it by name, IP or MAC.</param>
        public DeviceListResult Run(IReadOnlyList<DeviceListRow> rows, Node? card = null)
        {
            var parents = ParentRows(rows);
            foreach (var index in ParentsFirst(parents))
            {
                var row = rows[index];
                // "DHCP" as the IP says how, not which: a card keeps the address it has
                if (Commands.Dhcp.Says(row.Ip, out var known)) row = row with { Ip = known, Dhcp = row.Dhcp ?? true };
                (_details, _via, _inside) = ([], null, false);
                var label = row.Name ?? row.Ip ?? row.Mac;
                if (label is null)
                {
                    Skip(row, L(row.Line), N("no name, IP or MAC"));
                    continue;
                }
                var (match, how, why) = card is not null ? (card, new ImportWarning(N("by name")), null) : addOnly ? (null, null, null) : Match(row);
                if (match is null && why is not null)
                {
                    _details.Add(why);
                    Skip(row, label);
                    continue;
                }
                if (match is not null && _matched.TryGetValue(match.Id, out var earlier))
                {
                    _cardOf[index] = match.Id;
                    Skip(row, label, N("the same card as row {0} ({1})"), L(earlier), Named(match));
                    continue;
                }
                var parent = row.Parent is { } text ? ParentCard(text, parents[index]) : null;
                if (match is not null)
                {
                    _matched[match.Id] = row.Line;
                    _cardOf[index] = match.Id;
                    var before = _cmds.Count;
                    Update(match, row, parent);
                    var changed = _cmds.Count > before;
                    if (!changed && _details.Count == 0) Note(N("nothing new"));
                    _lines.Add(new DeviceListLine(row.Line, row.Name ?? Named(match), changed ? DeviceListOutcome.Updated : DeviceListOutcome.Unchanged)
                    {
                        Match = how,
                        Via = _via,
                        Inside = _inside,
                        Details = [.. _details],
                    });
                }
                else if (Add(row, label, parent) is { } line)
                {
                    _matched[line.Id] = row.Line;
                    _cardOf[index] = line.Id;
                    _lines.Add(line.Line);
                }
                else Skip(row, label);
            }
            // the summary lists the rows in the file's order, whatever order they were planned in
            var inOrder = _lines.OrderBy(l => l.Row).ToList();
            _lines.Clear();
            _lines.AddRange(inOrder);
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

        // ---- parents

        /// <summary>For each row, the row its parent names (by id, then by name; never itself), or null.</summary>
        private static int?[] ParentRows(IReadOnlyList<DeviceListRow> rows)
        {
            var parents = new int?[rows.Count];
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Parent?.Trim() is not { Length: > 0 } t) continue;
                int? Find(Func<DeviceListRow, string?> key)
                {
                    for (var j = 0; j < rows.Count; j++)
                        if (j != i && key(rows[j])?.Trim().Equals(t, StringComparison.OrdinalIgnoreCase) == true) return j;
                    return null;
                }
                parents[i] = Find(r => r.Id) ?? Find(r => r.Name);
            }
            return parents;
        }

        /// <summary>The rows' indexes, each row's parent rows before it, else in the file's order. A loop of parents is
        /// entered at its first row in the file; that row's parent is then looked up among the cards.</summary>
        private static List<int> ParentsFirst(int?[] parents)
        {
            var order = new List<int>(parents.Length);
            var state = new byte[parents.Length];   // 0 not yet, 1 on the current chain, 2 planned
            for (var i = 0; i < parents.Length; i++)
            {
                var chain = new List<int>();
                for (int? cur = i; cur is { } c && state[c] == 0; cur = parents[c])
                {
                    state[c] = 1;
                    chain.Add(c);
                }
                for (var k = chain.Count - 1; k >= 0; k--)
                {
                    order.Add(chain[k]);
                    state[chain[k]] = 2;
                }
            }
            return order;
        }

        /// <summary>The card a row's parent stands for: the card of the row it names, else a card of the diagram.</summary>
        private Node? ParentCard(string text, int? row) =>
            row is { } j && _cardOf.TryGetValue(j, out var id) && _p.Find(id) is { } fromList ? fromList : Card(text);

        /// <summary>A card by key, else by name: a device first, then a zone or a group, then an item or the internet.</summary>
        private Node? Card(string text)
        {
            var t = text.Trim();
            if (_p.Find(t) is { } byId && byId is DeviceNode or ZoneNode or GroupNode or ItemNode or InternetNode) return byId;
            bool Is(Node n) => Named(n).Equals(t, StringComparison.OrdinalIgnoreCase);
            return _p.Nodes.OfType<DeviceNode>().FirstOrDefault(Is)
                   ?? _p.Nodes.FirstOrDefault(n => n is ZoneNode or GroupNode && Is(n))
                   ?? _p.Nodes.FirstOrDefault(n => n is ItemNode or InternetNode && Is(n));
        }

        /// <summary>
        /// How a row relates to its parent: inside it (an item) when its kind is an item type, or it has no medium, or a
        /// virtual one; else connected by its medium: a cable (ethernet), Wi-Fi, a VPN, a console cable (USB, serial, HDMI), or
        /// another radio (Bluetooth, Zigbee…).
        /// </summary>
        internal static Via ViaOf(DeviceListRow row)
        {
            if (IsItemKind(row.Kind)) return Via.Inside;
            return Key(row.Medium ?? "") switch
            {
                "" or "none" or "virtual" or "virtualised" or "virtualized" or "vm" or "container" or "ct" or "lxc" or "docker" or "guest"
                    or "hosted" or "runson" or "inside" => Via.Inside,
                "ethernet" or "wired" or "cable" or "copper" or "eth" or "lan" or "fiber" or "fibre" or "sfp" or "rj45" or "dac" => Via.Cable,
                "usb" or "serial" or "hdmi" or "console" or "kvm" => Via.Console,
                "powerline" or "plc" or "dlan" or "homeplug" => Via.Powerline,
                _ when OnWifi(row) => Via.Wifi,
                _ when OnVpn(row) => Via.Vpn,
                _ => Via.Radio,
            };
        }

        /// <summary>
        /// As <see cref="ViaOf"/>, and a medium that names one of the project's link types (its key or its name: "hdmi",
        /// "Audio") is a console link of that type.
        /// </summary>
        private Via ViaFor(DeviceListRow row) => !IsItemKind(row.Kind) && LinkTypeFor(row) is not null ? Via.Console : ViaOf(row);

        /// <summary>The project's link type the row's medium names, by key or name (case ignored), else null.</summary>
        private LinkType? LinkTypeFor(DeviceListRow row) =>
            row.Medium?.Trim() is { Length: > 0 } m
                ? _p.LinkTypes.FirstOrDefault(t => t.Id.Equals(m, StringComparison.OrdinalIgnoreCase) || t.Name.Equals(m, StringComparison.OrdinalIgnoreCase))
                : null;

        /// <summary>A kind that makes an item: vm, ct, lxc, docker, app, pod, pool, share, zb… (the item templates too).</summary>
        private static bool IsItemKind(string? kind)
        {
            if (kind is null) return false;
            var k = Key(kind);
            return ItemKinds.ContainsKey(k) || k is "share" or "zb" or "dataset"
                   || TemplateSet.BuiltIn.All.Any(t => t.Kind == "item" && (t.Id == k || Key(t.Name) == k));
        }

        /// <summary>The medium as a link's label: "Bluetooth", "Zigbee", "Z-Wave"…, or as written.</summary>
        private static string MediumName(string medium) => Key(medium) switch
        {
            "bluetooth" or "bt" => "Bluetooth",
            "ble" or "bluetoothle" or "bluetoothlowenergy" => "Bluetooth LE",
            "zigbee" => "Zigbee",
            "zwave" => "Z-Wave",
            "thread" => "Thread",
            "matter" => "Matter",
            "lora" => "LoRa",
            "lorawan" => "LoRaWAN",
            "wireguard" => "WireGuard",
            "openvpn" => "OpenVPN",
            "ipsec" => "IPsec",
            "usb" => "USB",
            "hdmi" => "HDMI",
            "serial" => "serial",
            _ => medium.Trim(),
        };

        private bool Linked(LinkKind kind, string a, string b, string? label = null) =>
            _p.Links.Any(l => l.Kind == kind && ((l.A.Node == a && l.B.Node == b) || (l.A.Node == b && l.B.Node == a))
                              && (label is null || string.Equals(l.Label, label, StringComparison.OrdinalIgnoreCase)));

        /// <summary>
        /// The link from the parent a row is connected to: a cable into a free port at each end (or a new one), Wi-Fi (labelled
        /// with the parent's SSID for the row's network, or its only one), a tunnel unless the row joined an overlay network,
        /// a console cable, or a wireless link labelled with the medium. Nothing when they are linked that way already.
        /// </summary>
        private void LinkFromParent(Node parent, string id, DeviceListRow row, Via via)
        {
            if (parent.Id == id)
            {
                Note(N("its parent “{0}” is the row itself"), row.Parent!.Trim());
                return;
            }
            var child = _p.Find(id)!;
            switch (via)
            {
                case Via.Cable:
                    if (Linked(LinkKind.Cable, parent.Id, id)) return;
                    if (Command.PortsOf(parent) is null || Command.PortsOf(child) is null)
                    {
                        Note(N("a cable needs a port at both ends, and {0} has none: draw the link in the diagram"),
                            Named(Command.PortsOf(parent) is null ? parent : child));
                        return;
                    }
                    if (!Do(Connections.NewCable(_p, parent.Id, id, downstream: true))) return;
                    var cable = _p.Links[^1];
                    var port = Command.PortOf(_p, cable.A);
                    _via = new ImportWarning(N("cable from {0}, port {1}"), Named(parent), port?.Label ?? cable.A.Port ?? "");
                    break;
                case Via.Wifi:
                    if (Linked(LinkKind.Wireless, parent.Id, id)) return;
                    _via = WifiFrom(parent, id, row.Network is null ? null : Network(row, vpn: false));
                    break;
                case Via.Vpn:
                    // (the network was found or added with the row's other details)
                    var vpn = Network(row, vpn: true, linked: true);
                    if (vpn is { Overlay: true } || Linked(LinkKind.Tunnel, parent.Id, id)) return;
                    var label = Key(row.Medium ?? "") is "vpn" or "overlay" ? null : MediumName(row.Medium!);
                    var tunnel = Connections.NewLink(_p, LinkKind.Tunnel, parent.Id, id, label);
                    if (!Do(tunnel with { Link = tunnel.Link with { Vlan = vpn?.Id } })) return;
                    _via = new ImportWarning(N("tunnel from {0}"), Named(parent));
                    break;
                case Via.Console:
                    // a medium that names a link type: a link of that type, which says what it is without a label
                    var type = LinkTypeFor(row);
                    var what = type?.Name ?? MediumName(row.Medium!);
                    if (Linked(LinkKind.Console, parent.Id, id)) return;
                    var console = Connections.NewLink(_p, LinkKind.Console, parent.Id, id, type is null ? what : null);
                    if (!Do(console with { Link = console.Link with { Type = type?.Id } })) return;
                    _via = new ImportWarning(N("{0} from {1}"), what, Named(parent));
                    break;
                case Via.Powerline:
                    if (Linked(LinkKind.Powerline, parent.Id, id)) return;
                    if (parent is not DeviceNode || child is not DeviceNode)
                    {
                        Note(N("powerline runs between devices, and {0} isn't one: draw the link in the diagram"), Named(parent is DeviceNode ? child : parent));
                        return;
                    }
                    if (!Do(Connections.NewLink(_p, LinkKind.Powerline, parent.Id, id))) return;
                    _via = new ImportWarning(N("powerline from {0}"), Named(parent));
                    break;
                case Via.Radio:
                    var radio = MediumName(row.Medium!);
                    if (Linked(LinkKind.Wireless, parent.Id, id, radio)) return;
                    var link = Connections.NewLink(_p, LinkKind.Wireless, parent.Id, id, radio);
                    // not a Wi-Fi network: no network colour
                    if (!Do(link with { Link = link.Link with { Vlan = null } })) return;
                    _via = new ImportWarning(N("{0} from {1}"), radio, Named(parent));
                    break;
            }
        }

        // ---- networks

        /// <summary>
        /// The network a row names (key, name or label), added when the diagram doesn't have it: an overlay when the row is on
        /// a VPN, unless it is <paramref name="linked"/> to a parent by a tunnel that isn't a mesh VPN (WireGuard to a VPS).
        /// A row on a VPN without a network: the overlay network its medium names ("tailscale"), else the only one unless it
        /// is linked to a parent.
        /// </summary>
        private Vlan? Network(DeviceListRow row, bool vpn, bool linked = false)
        {
            if (row.Network is not { } wanted)
            {
                if (!vpn) return null;
                var overlays = _p.Vlans.Where(v => v.Overlay).ToList();
                return overlays.FirstOrDefault(v => v.Name.Equals(row.Medium, StringComparison.OrdinalIgnoreCase) || v.Tag?.Equals(row.Medium, StringComparison.OrdinalIgnoreCase) == true)
                       ?? (!linked && overlays.Count == 1 ? overlays[0] : null);
            }
            var overlay = vpn && (!linked || Mesh(row));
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
            Mesh(row) || Key(row.Medium ?? "") is "vpn" or "wireguard" or "openvpn" or "ipsec";

        /// <summary>A mesh VPN: its networks are overlay networks, whatever the row is linked to.</summary>
        private static bool Mesh(DeviceListRow row) =>
            Key(row.Medium ?? "") is "tailscale" or "zerotier" or "netbird" or "headscale" or "nebula" or "overlay";

        private static bool OnWifi(DeviceListRow row) => Key(row.Medium ?? "") is "wifi" or "wireless" or "wlan";

        /// <summary>The node with the row's network: an overlay network makes it a member, another one is its network (an item
        /// on its zone's network keeps none of its own). <paramref name="linked"/>: on a VPN with a parent to tunnel to.</summary>
        private Node WithNetwork(Node n, DeviceListRow row, bool linked)
        {
            var net = Network(row, OnVpn(row), linked);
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

        /// <summary>The model a row gives: vendor and model ("Ubiquiti U6 Lite"), the model alone, or null.</summary>
        private static string? ModelOf(DeviceListRow row) => (row.Vendor, row.Model) switch
        {
            ({ } v, { } m) when !m.StartsWith(v, StringComparison.OrdinalIgnoreCase) => $"{v} {m}",
            (_, var m) => m,
        };

        /// <summary>
        /// The node with the row's MAC, firmware (Firmware, and "Update available" while a newer version is offered), other
        /// columns as fields, model, OS, link, notes (only where there are none yet) and tags. An item keeps a model and an OS
        /// as fields; a vendor without a model is the field Vendor.
        /// </summary>
        private static Node WithDetails(Node n, DeviceListRow row, bool fresh)
        {
            var fields = n.Fields ?? [];
            int At(string name) => fields.FindIndex(f => Key(f.Name) == Key(name) || (IsMacField(name) && IsMacField(f.Name)));
            void Set(string name, string value)
            {
                var at = At(name);
                if (at >= 0) fields = fields.SetItem(at, fields[at] with { Value = value });
                else if (fields.Count < Command.MaxFields) fields = fields.Add(new NodeField { Name = name, Value = value });
            }
            if (row.Mac is { } mac) Set("MAC", mac);
            var version = n is ItemNode ? "Version" : "Firmware";
            if (row.Firmware is { } fw) Set(version, fw);
            if (row.Update is { } update && !update.Equals(row.Firmware, StringComparison.OrdinalIgnoreCase)) Set("Update available", update);
            else if (row.Firmware is not null && At("Update available") is var stale and >= 0) fields = fields.RemoveAt(stale);   // up to date now
            if (row.Vendor is { } vendor && row.Model is null) Set("Vendor", vendor);
            if (n is ItemNode)
            {
                if (ModelOf(row) is { } itemModel) Set("Model", itemModel);
                if (row.Os is { } itemOs) Set("OS", itemOs);
            }
            foreach (var (name, value) in row.Extra) Set(name, value);
            n = n with { Fields = fields.IsEmpty ? null : fields };
            if (row.Tags.Count > 0)
            {
                var own = n.Tags ?? [];
                n = n with { Tags = own.AddRange(row.Tags.Where(t => !own.Contains(t, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)) };
            }
            if (row.Url is { } url && Command.IsWebUrl(url)) n = n with { Url = url };
            if (row.Notes is { } notes && (fresh || string.IsNullOrWhiteSpace(n.Notes))) n = n with { Notes = notes };
            if (n is DeviceNode d) n = d with { Model = ModelOf(row) ?? d.Model, Os = row.Os ?? d.Os };
            return n;
        }

        private static Node WithDhcp(Node n, DeviceListRow row) => row.Dhcp is not { } on ? n : n switch
        {
            DeviceNode d => d with { Dhcp = on },
            ItemNode i => i with { Dhcp = on },
            _ => n,
        };

        // ---- updating

        private void Update(Node n, DeviceListRow row, Node? parent)
        {
            var via = ViaFor(row);
            var after = n;
            if (row.Ip is { } ip && Redactor.ParseIp(ip) is var parsed && !(parsed is not null && Redactor.ParseIp(IpOf(n))?.Equals(parsed) == true))
                after = after switch
                {
                    DeviceNode d => d with { Ip = ip },
                    ItemNode i => i with { Ip = Inventory.IpToStore(_p, i, ip) },
                    _ => after,
                };
            after = WithDhcp(after, row);
            after = WithNetwork(after, row, linked: parent is not null && via == Via.Vpn);
            after = WithDetails(after, row, fresh: false);
            var before = _p.Find(n.Id)!;
            var was = _p;
            if (Do(Edits.Node(before, after))) Changes(was, before);

            if (row.Parent is not { } parentText)
            {
                if (OnWifi(row)) WifiLink(n.Id, row);
            }
            else if (via != Via.Inside)
            {
                if (parent is null) Note(N("there is no device called “{0}” to link it to"), parentText.Trim());
                else LinkFromParent(parent, n.Id, row, via);
            }
            else if (n is not ItemNode) Note(N("a device keeps its place: the parent “{0}” is left out"), parentText);
            else if (parent is null) Note(N("there is no device called “{0}”, so it stays where it is"), parentText);
            else if (parent is not (DeviceNode or ZoneNode or GroupNode)) Note(N("{0} can't hold items, so it stays where it is"), Named(parent));
            else
            {
                _inside = true;
                if (!(parent is DeviceNode && HostOf(n)?.Id == parent.Id) && n.Parent != parent.Id)
                {
                    var into = Into(parent, ((ItemNode)n).Type);
                    if (Do(new ReparentNode { Id = n.Id, Parent = into.Id, Index = null }) && _p.Find(n.Id) is ItemNode moved)
                    {
                        if (into is ZoneNode) Do(Edits.Node(moved, moved with { Column = LastColumn(into.Id, n.Id) }));
                        Note(N("moves to {0}"), PathOf(into));
                    }
                }
            }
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
            if (Commands.Dhcp.On(now) != Commands.Dhcp.On(before)) Note(Commands.Dhcp.On(now) ? N("address by DHCP") : N("no longer by DHCP"));
            var (netBefore, netNow) = (Search.NetworkOf(was, before), Search.NetworkOf(_p, now));
            if (netNow != netBefore && netNow is not null) Note(N("in the network {0}"), _p.FindVlan(netNow)?.Name ?? netNow);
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
            if (now.Notes != before.Notes) Note(N("the notes"));
        }

        // ---- adding

        /// <summary>
        /// A new card for a row: an item in its parent when it runs there (<see cref="ViaOf"/>), else a device, linked to its
        /// parent by its medium (or, on Wi-Fi without a parent, to the access point that sends its network).
        /// </summary>
        private (string Id, DeviceListLine Line)? Add(DeviceListRow row, string name, Node? parent)
        {
            var via = ViaFor(row);
            Node? holder = null;
            if (row.Parent is { } parentText)
            {
                if (parent is null)
                    Note(via == Via.Inside ? N("there is no device called “{0}”, so it is added as a device") : N("there is no device called “{0}” to link it to"),
                        parentText.Trim());
                else if (via == Via.Inside)
                {
                    if (parent is DeviceNode or ZoneNode or GroupNode) holder = parent;
                    else Note(N("{0} can't hold items, so it is added as a device"), Named(parent));
                }
            }
            Node n = holder is not null ? NewItem(row, name, holder) : NewDevice(NamedKind(row, name), name);
            n = WithDhcp(n, row);
            n = WithNetwork(n, row, linked: parent is not null && via == Via.Vpn);
            n = WithDetails(n, row, fresh: true);
            if (!Do(new AddNode { Node = n }, out var r)) return null;
            var id = r.Created.FirstOrDefault() ?? n.Id;
            var added = _p.Find(id)!;
            // what the new card gets, in the order the summary reads it
            if (row.Ip is not null) Note(N("IP {0}"), row.Ip.Trim());
            if (row.Dhcp == true) Note(N("address by DHCP"));
            // its own network (an item on its zone's network has none of its own; the place says the zone)
            if (((added as DeviceNode)?.Vlan ?? (added as ItemNode)?.Vlan) is { } net) Note(N("in the network {0}"), _p.FindVlan(net)?.Name ?? net);
            foreach (var o in added.OverlayIds) Note(N("member of {0}"), _p.FindVlan(o)?.Name ?? o);
            if (row.Mac is { } mac) Note(N("MAC {0}"), mac.Trim());
            if (parent is not null && via != Via.Inside) LinkFromParent(parent, id, row, via);
            else if (row.Parent is null && OnWifi(row)) WifiLink(id, row);
            var type = added is DeviceNode d && TemplateSet.BuiltIn.KindName(d) == "Device" && d.Type is { Length: > 0 } t && t != "device" ? t : null;
            return (id, new DeviceListLine(row.Line, name, DeviceListOutcome.Added)
            {
                NewKind = TemplateSet.BuiltIn.KindName(added),
                NewType = type,
                Place = added.Parent is { } ? PathOf(_p.Find(added.Parent)!) : null,
                Via = _via,
                Inside = holder is not null,
                Details = [.. _details],
            });
        }

        /// <summary>
        /// A row without a kind or template whose name says what it is beyond the templates ("cam-door"): that word as its kind,
        /// so the new device's tab says it (camera), as a kind without a template does.
        /// </summary>
        private static DeviceListRow NamedKind(DeviceListRow row, string name) =>
            row.Kind is null && row.Template is null && GuessType(name) is { } type ? row with { Kind = type } : row;

        /// <summary>"nas › Docker": the containers around a node and the node, by name.</summary>
        private string PathOf(Node n)
        {
            var names = new List<string> { Named(n) };
            for (var cur = _p.Find(n.Parent ?? ""); cur is not null; cur = _p.Find(cur.Parent ?? "")) names.Insert(0, Named(cur));
            return string.Join(" › ", names);
        }

        /// <summary>
        /// Where an item for a device goes: the device's zone for its type (<see cref="Zones.For"/>), else the device itself
        /// (a wide card). A zone or group the row names is taken as it is.
        /// </summary>
        private Node Into(Node parent, string type) =>
            parent is DeviceNode d && Zones.For(_p, d, type) is { } zone ? zone : parent;

        /// <summary>The column of the last chip or group in a zone (so a new chip goes last), 0 in an empty zone.</summary>
        private int LastColumn(string zoneId, string except) =>
            _p.Children(zoneId).Where(c => c.Id != except).LastOrDefault() switch
            {
                ItemNode i => i.Column,
                GroupNode g => g.Column,
                _ => 0,
            };

        internal static readonly Dictionary<string, string> DeviceKinds = new()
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
            if (synonyms.TryGetValue(k, out var key)) return TemplateSet.BuiltIn.Find(key);
            return TemplateSet.BuiltIn.All.FirstOrDefault(t => t.Kind == nodeKind && (t.Id == k || Key(t.Name) == k));
        }

        private static DeviceNode NewDevice(DeviceListRow row, string name)
        {
            var t = row.Template is { } id && TemplateSet.BuiltIn.Find(id) is { Kind: "device" } own ? own : TemplateFor(row.Kind, "device", DeviceKinds);
            // made from the template, so it remembers it (template, hidden sections) as a card from the palette does
            var d = (DeviceNode)(t ?? TemplateSet.BuiltIn.Find("device")!).Create();
            d = d with { Name = name, Ip = row.Ip };
            // a kind without a template: the tab says what it is ("printer"); every role has a template ("kvm", "iot")
            if (t is null && row.Kind is { } kind)
                d = d with { Type = kind.Trim().ToLowerInvariant() };
            return d;
        }

        private ItemNode NewItem(DeviceListRow row, string name, Node parent)
        {
            var t = TemplateFor(row.Kind, "item", ItemKinds) ?? (row.Kind is null ? TemplateSet.BuiltIn.ContainerFor(_p, parent.Id) : null);
            var i = (ItemNode)(t ?? TemplateSet.BuiltIn.Find("app")!).Create();
            if (t is null && row.Kind is { } kind)
                i = i with { Type = kind.Trim().ToUpperInvariant() is var ty && ty.Length <= Command.MaxTypeLength ? ty : ty[..Command.MaxTypeLength], Icons = [] };
            // into the device's zone for this type ("Docker" for a Docker container), last
            var into = Into(parent, i.Type);
            return i with { Name = name, Parent = into.Id, Ip = row.Ip, Column = into is ZoneNode ? LastColumn(into.Id, "") : 0 };
        }

        // ---- Wi-Fi

        /// <summary>A Wi-Fi link from the access point that sends the row's network (or the only one) to the node, unless it
        /// has a Wi-Fi link already. For a row without a parent.</summary>
        private void WifiLink(string id, DeviceListRow row)
        {
            if (_p.Links.Any(l => l.Kind == LinkKind.Wireless && l.Touches(id))) return;
            var net = row.Network is null ? null : Network(row, vpn: false);
            var senders = _p.Nodes.OfType<DeviceNode>().Where(d => d.Id != id && (d.Role == "ap" || d.Ssids.Count > 0)).ToList();
            var ap = (net is null ? null : senders.Where(d => d.Ssids.Any(s => s.Vlan == net.Id || s.Vlans.Contains(net.Id))).ToList() is [var one] ? one : null)
                     ?? (senders.Where(d => d.Role == "ap").ToList() is [var onlyAp] ? onlyAp : null)
                     ?? (senders is [var onlySender] ? onlySender : null);
            if (ap is null)
            {
                Note(N("on Wi-Fi, but there is no single access point to link it to: draw the Wi-Fi link in the diagram"));
                return;
            }
            if (WifiFrom(ap, id, net) is { } done) _details.Add(done);
        }

        /// <summary>
        /// A Wi-Fi link from <paramref name="sender"/> to the node, labelled with the sender's SSID on the network (or, for a row
        /// without a network, its only SSID) and coloured with the network. What it says in the summary; null when refused.
        /// </summary>
        private ImportWarning? WifiFrom(Node sender, string id, Vlan? net)
        {
            var ssids = (sender as DeviceNode)?.Ssids ?? [];
            var ssid = net is null
                ? ssids is [var only] ? only.Name : null
                : ssids.Where(s => s.Vlan == net.Id).ToList() is [var s1] ? s1.Name : null;
            var connect = Connections.NewLink(_p, LinkKind.Wireless, sender.Id, id, ssid);
            if (net is { Overlay: false }) connect = connect with { Link = connect.Link with { Vlan = net.Id } };
            if (!Do(connect)) return null;
            var netName = net is { Overlay: false } ? net.Name : _p.FindVlan(connect.Link.Vlan ?? "")?.Name;
            return netName is null
                ? new ImportWarning(N("Wi-Fi from {0}"), Named(sender))
                : new ImportWarning(N("Wi-Fi from {0} ({1})"), Named(sender), netName);
        }
    }
}
