using System.Globalization;
using System.Net;
using System.Text;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// One device, internet node or item in the inventory, with the columns worked out from the diagram: what it runs on, its
/// network (its own, or its zone's), the full IP of a short ".49" address, what it is linked to and what powers it.
/// </summary>
public sealed record InventoryRow
{
    public required Node Node { get; init; }
    public string Id => Node.Id;
    /// <summary>0 for a top-level card, 1 for an item (whatever zone or group it sits in), 2 for an item inside an item.</summary>
    public int Depth { get; init; }
    public required string Name { get; init; }
    /// <summary>What it is, as the editor calls it ("NAS", "Docker container"; English, translated where it is shown), or a
    /// device's own tab text where that isn't its template's, with a capital first letter ("Off-site backup", "IP-KVM";
    /// see <see cref="TypeIsOwn"/> and <see cref="Inventory.AsTypeName"/>).</summary>
    public required string Type { get; init; }
    /// <summary><see cref="Type"/> is the card's own tab text: never translated.</summary>
    public bool TypeIsOwn { get; init; }
    /// <summary>An item's ID where it runs (a VMID, a container name).</summary>
    public string? Ref { get; init; }
    /// <summary>The IP as a full address where one is known: an item's ".49" completed with its network's subnet.</summary>
    public string? Ip { get; init; }
    /// <summary>It gets its address by DHCP; <see cref="Ip"/> is then a reserved or known one, or null.</summary>
    public bool Dhcp { get; init; }
    /// <summary>The IP is a short ".49" (or the ref of a chip in a zone) completed with the network's subnet.</summary>
    public bool IpFromSubnet { get; init; }
    /// <summary>"photos.example.com" for a public host, "nas.internal" for a local name.</summary>
    public string? Hostname { get; init; }
    /// <summary>The interfaces besides the main address, in one line; empty without any.</summary>
    public string Interfaces { get; init; } = "";
    /// <summary>Network id: the node's own, else (items) that of the item it is inside, else its zone's, else the device's when
    /// that isn't on a trunk.</summary>
    public string? Network { get; init; }
    public string? NetworkName { get; init; }
    /// <summary>The network comes from the zone or device around the item, not the item itself.</summary>
    public bool NetworkInherited { get; init; }
    /// <summary>Overlay networks the node is a member of (ids and names, those that exist).</summary>
    public IReadOnlyList<Vlan> Overlays { get; init; } = [];
    /// <summary>The nearest device around an item (id and name; for an item inside an item, "terra / TrueNAS SCALE"). For a
    /// cluster: no id, and its nodes' names as the name.</summary>
    public string? RunsOn { get; init; }
    public string? RunsOnName { get; init; }
    /// <summary>The clusters a device or an item is a node of (names).</summary>
    public IReadOnlyList<string> Clusters { get; init; } = [];
    /// <summary>Names at the other end of its links (cables, Wi-Fi, tunnels, flows; not power).</summary>
    public IReadOnlyList<string> ConnectedTo { get; init; } = [];
    /// <summary>What feeds it, from power links: "UPS (outlet 2)".</summary>
    public IReadOnlyList<string> PoweredBy { get; init; } = [];
    /// <summary>The areas it is in, outermost first: "Basement / Rack 1" (an item: its device's).</summary>
    public string? Location { get; init; }
}

/// <summary>A column of the inventory: a built-in one, or "field:Serial" for every field name in use.</summary>
public sealed record InventoryColumn(string Key, string Header, bool Default = false)
{
    public const string FieldPrefix = "field:";
    public bool IsField => Key.StartsWith(FieldPrefix, StringComparison.Ordinal);
    /// <summary>The field name of a field column ("Serial"); null for a built-in column.</summary>
    public string? FieldName => IsField ? Key[FieldPrefix.Length..] : null;
    /// <summary>Built-in header texts are English and translated where they are shown; a field column shows the field's name.</summary>
    public bool Translated => !IsField;
}

/// <summary>Options for the CSV and Markdown export of the inventory.</summary>
public sealed record InventoryExport
{
    /// <summary>Hide private details as the project's redaction settings say: the domain and public IPs are replaced, notes
    /// and links are left out, and so are the fields while <see cref="Redaction.Fields"/> is on.</summary>
    public bool Redacted { get; init; } = true;
    /// <summary>Translates the built-in headers and type names. Null = English.</summary>
    public Func<string, string>? Localize { get; init; }
}

/// <summary>
/// The diagram as a list: every device, the internet node and every item, with derived columns. The editor's Inventory view,
/// its CSV and Markdown export and the planned MCP tools use it.
/// </summary>
public static class Inventory
{
    private static string N(string english) => english;

    /// <summary>The built-in columns in their default order; <see cref="InventoryColumn.Default"/> ones are shown at first.</summary>
    public static IReadOnlyList<InventoryColumn> Builtin { get; } =
    [
        new("name", N("Name"), true),
        new("type", N("Type"), true),
        new("ref", N("ID")),
        new("ip", N("IP"), true),
        new("dhcp", N("DHCP")),
        new("interfaces", N("Interfaces")),
        new("hostname", N("Hostname"), true),
        new("network", N("Network"), true),
        new("runsOn", N("Runs on"), true),
        new("location", N("Location"), true),
        new("cluster", N("Cluster")),
        new("connected", N("Connected to")),
        new("power", N("Powered by")),
        new("tags", N("Tags"), true),
        new("model", N("Model")),
        new("os", N("OS")),
        new("host", N("Public host")),
        new("exposure", N("Exposure")),
        new("internal", N("Local name")),
        new("url", N("Link")),
        new("notes", N("Notes")),
    ];

    /// <summary>The built-in columns plus one per field name in use (first spelling wins; names differing only in case are one column).
    /// Location only when the diagram has areas (rooms, racks, sites) to be in.</summary>
    public static IReadOnlyList<InventoryColumn> Columns(Project p)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in p.Nodes)
            foreach (var f in n.Fields ?? [])
                if (!string.IsNullOrWhiteSpace(f.Name) && seen.Add(f.Name.Trim())) names.Add(f.Name.Trim());
        var areas = p.Nodes.Any(n => n is AreaNode { Parent: null });
        return [.. Builtin.Where(c => areas || c.Key != "location"), .. names.Select(n => new InventoryColumn(InventoryColumn.FieldPrefix + n, n))];
    }

    /// <summary>
    /// One row per device, internet node and item, top-level cards from the top of the diagram down (internet, routers,
    /// switches, devices, servers, power), each followed by the items it holds in file order. Nodes whose parent is missing
    /// come last. <paramref name="areas"/> fills the Location column (where each card is, from the editor's layout), an area
    /// named with its kind of place where its name doesn't say it (<see cref="TemplateSet.PlaceName"/>).
    /// </summary>
    /// <param name="p">The project.</param>
    /// <param name="areas">Which area each card is in; null: no Location.</param>
    /// <param name="localize">Translates the names of the kinds of place (the editor's language); null: English.</param>
    public static IReadOnlyList<InventoryRow> Rows(Project p, Layout.AreaMap? areas = null, Func<string, string>? localize = null)
    {
        var byId = new Dictionary<string, Node>();
        foreach (var n in p.Nodes) byId.TryAdd(n.Id, n);
        var vlans = new Dictionary<string, Vlan>();
        foreach (var v in p.Vlans) vlans.TryAdd(v.Id, v);
        var children = p.Nodes.Where(n => n.Parent is not null).ToLookup(n => n.Parent!);
        string NameOf(string id) => byId.TryGetValue(id, out var n) ? Named(n) : id;
        // the top-level card around a node (an item's location is its device's)
        string TopOf(Node n)
        {
            for (var guard = 0; n.Parent is { } up && byId.TryGetValue(up, out var parent) && guard < 16; guard++) n = parent;
            return n.Id;
        }

        var peers = new Dictionary<string, List<string>>();
        var power = new Dictionary<string, List<string>>();
        static void Add(Dictionary<string, List<string>> map, string key, string value)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            if (!list.Contains(value)) list.Add(value);
        }
        foreach (var l in p.Links)
        {
            if (l.Kind == LinkKind.Power)
            {
                var detail = l.Label?.Trim();
                if (l.A.Outlet is { } number && string.IsNullOrWhiteSpace(detail))
                    detail = string.Format(localize?.Invoke(N("Outlet {0}")) ?? N("Outlet {0}"), number);
                Add(power, l.B.Node, string.IsNullOrEmpty(detail) ? NameOf(l.A.Node) : $"{NameOf(l.A.Node)} ({detail})");
                continue;
            }
            if (l.A.Node == l.B.Node) continue;
            Add(peers, l.A.Node, NameOf(l.B.Node));
            Add(peers, l.B.Node, NameOf(l.A.Node));
        }

        // the clusters each device or item is a node of
        var clustersOf = new Dictionary<string, List<string>>();
        foreach (var c in p.Nodes.OfType<DeviceNode>().Where(d => d.Members is { Count: > 0 }))
            foreach (var m in c.Members!)
                Add(clustersOf, m, Named(c));

        var domain = new Redactor(p, false).ShownDomain;
        var rows = new List<InventoryRow>();
        var done = new HashSet<string>();

        InventoryRow Row(Node n, int depth, DeviceNode? host, ZoneNode? zone, ItemNode? holder)
        {
            string? network = null, ip = null, hostname = null;
            var inherited = false;
            var fromSubnet = false;
            switch (n)
            {
                case DeviceNode d:
                    network = d.Vlan;
                    ip = d.Ip;
                    hostname = Hostname(d.Host, d.Internal, domain, p.Meta);
                    break;
                case ItemNode i:
                    network = i.Vlan ?? holder?.Vlan ?? zone?.Vlan ?? (host is { Trunk: false } ? host.Vlan : null);
                    inherited = i.Vlan is null && network is not null;
                    var shown = Search.ShownIp(p, i);
                    var full = Search.FullIp(p, i);
                    ip = full ?? shown;
                    fromSubnet = full is not null && shown?.StartsWith('.') == true;
                    hostname = Hostname(i.Host, i.Internal, domain, p.Meta);
                    break;
            }
            var ownType = OwnType(n);
            return new InventoryRow
            {
                Node = n,
                Depth = depth,
                Name = Named(n),
                Type = ownType is { } own ? AsTypeName(own) : TemplateSet.BuiltIn.KindName(n),
                TypeIsOwn = ownType is not null,
                Ref = (n as ItemNode)?.Ref,
                Ip = string.IsNullOrWhiteSpace(ip) ? null : ip.Trim(),
                Dhcp = Commands.Dhcp.On(n),
                IpFromSubnet = fromSubnet,
                Hostname = hostname,
                Interfaces = string.Join(", ", n.Nics.Select(i => NicText(i, p.Meta, vlans.GetValueOrDefault(i.Vlan ?? "")))),
                Network = network,
                NetworkName = network is null ? null : vlans.TryGetValue(network, out var v) ? v.Name : network,
                NetworkInherited = inherited,
                Overlays = [.. n.OverlayIds.Select(o => vlans.GetValueOrDefault(o)).OfType<Vlan>()],
                RunsOn = n is ItemNode ? host?.Id : null,
                // a cluster runs on its nodes
                RunsOnName = n is ItemNode && host is not null ? holder is null ? Named(host) : $"{Named(host)} / {Named(holder)}"
                    : n is DeviceNode { Members.Count: > 0 } cluster ? string.Join(", ", cluster.Members.Select(NameOf)) : null,
                Clusters = clustersOf.TryGetValue(n.Id, out var cl) ? cl : [],
                ConnectedTo = peers.TryGetValue(n.Id, out var c) ? c : [],
                PoweredBy = power.TryGetValue(n.Id, out var pw) ? pw : [],
                Location = areas is null || areas.IsEmpty ? null : areas.Location(TopOf(n), a => TemplateSet.BuiltIn.PlaceName(a, localize)),
            };
        }

        void Walk(Node n, int depth, DeviceNode? host, ZoneNode? zone, ItemNode? holder)
        {
            if (!done.Add(n.Id)) return;
            if (n is DeviceNode or InternetNode or ItemNode) rows.Add(Row(n, holder is null ? Math.Min(depth, 1) : 2, host, zone, holder));
            foreach (var child in children[n.Id])
                Walk(child, depth + 1, n as DeviceNode ?? host, child is ZoneNode z ? z : zone, n as ItemNode ?? holder);
        }

        foreach (var (top, _) in p.Nodes.Select((n, i) => (n, i)).Where(x => x.n.Parent is null && x.n is DeviceNode or InternetNode)
                     .OrderBy(x => Layout.AutoPlace.Tier(x.n)).ThenBy(x => x.i))
            Walk(top, 0, top as DeviceNode, null, null);
        // items whose parent is missing (Problems reports them), and items in a top-level node that isn't a card; not the boxes
        // of a card (they picture something: the users, an app of a VM; not something of the lab of their own)
        foreach (var n in p.Nodes.Where(n => n is DeviceNode or InternetNode or ItemNode && !done.Contains(n.Id) && !Layout.CardGrid.IsBox(p, n)))
        {
            done.Add(n.Id);
            rows.Add(Row(n, 0, null, null, null));
        }
        return rows;
    }

    private static string Named(Node n) => string.IsNullOrWhiteSpace(n.DisplayName) ? n.Id : n.DisplayName;

    /// <summary>
    /// A device's own tab text where it isn't that of its template (a cloud host typed "off-site backup", a KVM typed "IP-KVM",
    /// an Other device typed "printer"): the Type column shows it instead of the general name. Null for a device with its
    /// template's tab text and for other nodes.
    /// </summary>
    public static string? OwnType(Node n)
    {
        if (n is not DeviceNode d || d.Type.Trim() is not { Length: > 0 } type) return null;
        return TemplateSet.BuiltIn.Current(d) is { } t && t.HasTabText(d) ? null : type;
    }

    /// <summary>
    /// An own tab text as the inventory and its exports show it: with a capital first letter, like the editor's names beside
    /// it ("fibre modem" → "Fibre modem"), unless its first word has capitals of its own ("iPhone dock", "IP-KVM"). The file
    /// and the card's tab keep the text as typed.
    /// </summary>
    public static string AsTypeName(string type)
    {
        var first = type.Split(' ', 2)[0];
        return type.Length == 0 || !char.IsLower(type[0]) || first.Any(char.IsUpper)
            ? type
            : char.ToUpperInvariant(type[0]) + type[1..];
    }

    /// <summary>An interface in one line: "eth1 10.0.20.5 nas-dmz.internal (DMZ)".</summary>
    public static string NicText(NetInterface i, Meta meta, Vlan? network) =>
        string.Join(" ", new[]
        {
            i.Name, Commands.Dhcp.Shown(i.Ip, i.Dhcp), string.IsNullOrWhiteSpace(i.Internal) ? null : meta.LocalName(i.Internal),
            network is null ? null : $"({network.Name})",
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

    private static string? Hostname(string? host, string? @internal, string domain, Meta meta) =>
        !string.IsNullOrWhiteSpace(host) ? PublicHost.FullName(meta, host) ?? $"{host.Trim()}.{domain}"
        : !string.IsNullOrWhiteSpace(@internal) ? meta.LocalName(@internal)
        : null;

    /// <summary>The Exposure column of an item: "Public" (reachable from the internet), "LAN / VPN" (local only), else null.
    /// English; translated where it is shown.</summary>
    public static string? ExposureText(Node n) => (n as ItemNode)?.Exposure switch
    {
        "public" => N("Public"),
        "local" => N("LAN / VPN"),
        _ => null,
    };

    /// <summary>The Model column of a storage pool: its summary and how full it is, "7 HDD + 2 SSD · 48 % used · 85.6 TiB usable".</summary>
    public static string PoolText(PoolInfo pool, Func<string, string>? localize = null)
    {
        string Say(string english, string value) => string.Format(CultureInfo.InvariantCulture, localize?.Invoke(english) ?? english, value);
        return string.Join(" · ", new[]
        {
            pool.Summary,
            pool.UsedPercent is { } pct ? Say(N("{0} % used"), Math.Round(Math.Clamp(pct, 0, 100), 1).ToString(CultureInfo.InvariantCulture)) : null,
            string.IsNullOrWhiteSpace(pool.Usable) ? null : Say(N("{0} usable"), pool.Usable.Trim()),
        }.Where(s => !string.IsNullOrEmpty(s)));
    }

    /// <summary>The text of one cell, as the table and the exports show it (type names and exposure translated with
    /// <paramref name="localize"/>).</summary>
    public static string Text(InventoryRow r, string column, Func<string, string>? localize = null)
    {
        var n = r.Node;
        if (column.StartsWith(InventoryColumn.FieldPrefix, StringComparison.Ordinal))
        {
            var name = column[InventoryColumn.FieldPrefix.Length..];
            return n.Fields?.FirstOrDefault(f => f.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        }
        return column switch
        {
            "name" => r.Name,
            "type" => r.TypeIsOwn ? r.Type : localize?.Invoke(r.Type) ?? r.Type,
            "ref" => r.Ref ?? "",
            "ip" => r.Ip ?? (r.Dhcp ? Commands.Dhcp.Text : ""),
            "dhcp" => r.Dhcp ? Commands.Dhcp.Text : "",
            "interfaces" => r.Interfaces,
            "hostname" => r.Hostname ?? "",
            "network" => string.Join(" + ", new[] { r.NetworkName }.Concat(r.Overlays.Select(o => o.Name)).Where(s => !string.IsNullOrEmpty(s))),
            "runsOn" => r.RunsOnName ?? "",
            "cluster" => string.Join(", ", r.Clusters),
            "connected" => string.Join(", ", r.ConnectedTo),
            "power" => string.Join(", ", r.PoweredBy),
            "location" => r.Location ?? "",
            "tags" => string.Join(", ", n.Tags ?? []),
            "model" => n switch { DeviceNode d => d.Model, ItemNode { HasPool: true } i => PoolText(i.Pool!, localize), _ => null } ?? "",
            "os" => (n as DeviceNode)?.Os ?? "",
            "host" => PublicHost.Text(n switch { DeviceNode d => d.Host, ItemNode i => i.Host, _ => null }) ?? "",
            "exposure" => ExposureText(n) is { } e ? localize?.Invoke(e) ?? e : "",
            "internal" => n switch { DeviceNode d => d.Internal, ItemNode i => i.Internal, _ => null } ?? "",
            "url" => n.Url ?? "",
            "notes" => n.Notes ?? "",
            _ => "",
        };
    }

    /// <summary>Orders two rows by a column: IP addresses by number, other texts in natural order ("ct-2" before "ct-10"),
    /// case-insensitive. Empty cells go last.</summary>
    public static int Compare(InventoryRow a, InventoryRow b, string column)
    {
        var x = Text(a, column);
        var y = Text(b, column);
        if (x.Length == 0 || y.Length == 0) return (x.Length == 0).CompareTo(y.Length == 0);
        if (column == "ip")
        {
            var (ia, ib) = (Redactor.ParseIp(x), Redactor.ParseIp(y));
            if (ia is not null && ib is not null) return CompareIp(ia, ib);
            if (ia is not null || ib is not null) return ia is null ? 1 : -1;
        }
        return Natural(x, y);
    }

    private static int CompareIp(IPAddress a, IPAddress b)
    {
        var (x, y) = (a.GetAddressBytes(), b.GetAddressBytes());
        if (x.Length != y.Length) return x.Length.CompareTo(y.Length);   // IPv4 before IPv6
        for (var i = 0; i < x.Length; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    /// <summary>Case-insensitive comparison where runs of digits compare by value.</summary>
    public static int Natural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var si = i;
                var sj = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var da = a[si..i].TrimStart('0');
                var db = b[sj..j].TrimStart('0');
                if (da.Length != db.Length) return da.Length.CompareTo(db.Length);
                var c = string.CompareOrdinal(da, db);
                if (c != 0) return c;
                continue;
            }
            var d = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
            if (d != 0) return d;
            i++;
            j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    /// <summary>The columns an export keeps: a redacted one leaves out notes and links, and the fields while the project hides them.</summary>
    public static IReadOnlyList<InventoryColumn> ExportColumns(Project p, IEnumerable<InventoryColumn> columns, bool redacted) =>
        [.. columns.Where(c => !redacted || !(c.Key is "notes" or "url" || (c.IsField && p.Redaction.Fields)))];

    /// <summary>The header and cell texts of an export, with redaction applied.</summary>
    private static (List<string> Head, List<List<string>> Body) Cells(Project p, IEnumerable<InventoryRow> rows, IEnumerable<InventoryColumn> columns, InventoryExport o)
    {
        var cols = ExportColumns(p, columns, o.Redacted);
        var red = new Redactor(p, o.Redacted);
        var head = cols.Select(c => c.Translated ? o.Localize?.Invoke(c.Header) ?? c.Header : red.Sub(c.Header)).ToList();
        var body = rows.Select(r => cols.Select(c => red.Sub(Text(r, c.Key, o.Localize))).ToList()).ToList();
        return (head, body);
    }

    /// <summary>The rows as CSV (RFC 4180: comma-separated, CRLF line ends, quotes where needed), headers first.</summary>
    public static string ToCsv(Project p, IEnumerable<InventoryRow> rows, IEnumerable<InventoryColumn> columns, InventoryExport? options = null)
    {
        var (head, body) = Cells(p, rows, columns, options ?? new InventoryExport());
        var sb = new StringBuilder();
        foreach (var line in body.Prepend(head))
        {
            sb.AppendJoin(',', line.Select(Csv));
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    private static string Csv(string s)
    {
        // a spreadsheet runs a cell that starts with one of these as a formula, and the text can come from someone else's
        // file or device list: an apostrophe in front makes it text again (an IP address or a number stays as it is)
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            s = "'" + s;
        return s.Length > 0 && (s.IndexOfAny([',', '"', '\r', '\n']) >= 0 || char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1]))
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }

    /// <summary>The rows as a Markdown table (GitHub / CommonMark pipe table) to paste into a wiki.</summary>
    public static string ToMarkdown(Project p, IEnumerable<InventoryRow> rows, IEnumerable<InventoryColumn> columns, InventoryExport? options = null)
    {
        var (head, body) = Cells(p, rows, columns, options ?? new InventoryExport());
        var sb = new StringBuilder();
        void Line(IEnumerable<string> cells) => sb.Append("| ").AppendJoin(" | ", cells).Append(" |\n");
        Line(head.Select(Md));
        Line(head.Select(_ => "---"));
        foreach (var r in body) Line(r.Select(Md));
        return sb.ToString();
    }

    /// <summary>A cell for a Markdown table: pipes, emphasis and HTML characters escaped, line breaks as &lt;br&gt;.</summary>
    private static string Md(string s)
    {
        if (s.Length == 0) return "";
        var sb = new StringBuilder(s.Length + 8);
        foreach (var line in s.Replace("\r\n", "\n").Split('\n').Select((l, i) => (l.Trim(), i)))
        {
            if (line.i > 0) sb.Append("<br>");
            foreach (var ch in line.Item1)
            {
                if (ch is '\\' or '|' or '*' or '_' or '`' or '[' or ']' or '<' or '>' or '#') sb.Append('\\');
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// The IP to store when the inventory's IP cell of an item is set to <paramref name="typed"/>: an item that shows a short
    /// address (".49", completed with its network's subnet) keeps the short form while the new address is in the same subnet;
    /// anything else is stored as typed. Null clears the IP.
    /// </summary>
    public static string? IpToStore(Project p, ItemNode item, string? typed)
    {
        var t = typed?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (t.StartsWith('.')) return t;
        var shown = Search.ShownIp(p, item);
        var full = Search.FullIp(p, item);
        if (shown is null || !shown.StartsWith('.') || full is null) return t;
        // the part the short form leaves out ("10.20.30") must stay the same
        var tail = shown.TrimStart('.').Split('.').Length;
        var keep = full.Split('.')[..(4 - tail)];
        var parts = t.Split('.');
        if (parts.Length != 4 || Redactor.ParseIp(t) is null || !parts[..(4 - tail)].SequenceEqual(keep)) return t;
        return "." + string.Join('.', parts[(4 - tail)..].Select(x => int.Parse(x, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)));
    }
}
