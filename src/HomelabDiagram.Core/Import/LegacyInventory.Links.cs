using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

/// <summary>
/// What the old files describe in words and the editor can draw as links: port forwards (flows from the internet), the media
/// pipeline and backup steps (flows between the items), mounts (flows to the share), <c>link: wifi</c> and wireless or mesh
/// uplinks (Wi-Fi links), and hosts marked wired or connected to a named device (cables). Whatever names nothing in the file
/// stays a note or a field, as before, and the report says which and why.
/// </summary>
public static partial class LegacyInventory
{
    /// <summary>Keys on a host that say how it is connected or what it uses: read once every device and item exists.</summary>
    private static readonly HashSet<string> LaterKeys = ["mounts", "link", "connection", "connected_to", "uplink"];

    private sealed partial class Importer
    {
        /// <summary>Pipelines and backup steps (title, section), turned into flows once every item exists.</summary>
        private readonly List<(string Title, YamlNode Node)> _chains = [];
        /// <summary>Keys from <see cref="LaterKeys"/> on a node: links when they name something, else fields again.</summary>
        private readonly List<(string NodeId, string Key, YamlNode Value)> _later = [];
        /// <summary>Links made from the file's words, per report line.</summary>
        private readonly Dictionary<string, int> _made = [];
        private readonly List<string> _wired = [];

        // ---------------------------------------------------------------- finding what a text names

        /// <summary>An item or device a text can name, with the words it goes by.</summary>
        private sealed record Target(string Id, string? Device, bool IsItem, HashSet<string> Names, HashSet<string> Others, string? Ip, string? ShortIp, string? Ref, string? Type);

        /// <summary>The nodes a text named (most specific first) and the pieces that fit several.</summary>
        private sealed record Found(List<string> Ids, List<(string Piece, List<string> Ids)> Ambiguous);

        private List<Target> Targets()
        {
            var list = new List<Target>();
            foreach (var n in _nodes)
            {
                switch (n)
                {
                    case ItemNode i:
                        list.Add(new Target(i.Id, DeviceOf(i.Id), true,
                            [.. new[] { i.Name }.Select(Norm).Where(x => x.Length > 0)],
                            [.. i.Rows.Select(r => r.Name).Append(i.Host).Append(i.Internal).Select(Norm).Where(x => x.Length > 0)],
                            IpKey(i.Ip), i.Ip is { } s && s.StartsWith('.') ? s : null, i.Ref, i.Type));
                        break;
                    case DeviceNode d when d.Type != "remote":
                        list.Add(new Target(d.Id, d.Id, false,
                            [.. new[] { d.Name, d.Id, _keys.GetValueOrDefault(d.Id), d.Internal }.Select(Norm).Where(x => x.Length > 0)],
                            [.. d.Services.Select(s => s.Name).Append(d.Model).Select(Norm).Where(x => x.Length > 0)],
                            IpKey(d.Ip), null, null, null));
                        break;
                }
            }
            return list;
        }

        /// <summary>Exact matches of one piece: "CT 154" by ID, then the name, then an app row, a host name or a service, then an IP.</summary>
        private static List<Target> Exact(string piece, List<Target> all)
        {
            var n = Norm(piece);
            if (n.Length == 0) return [];
            if (GuestRef(piece) is { } r)
            {
                var id = r.Vmid.ToString(CultureInfo.InvariantCulture);
                var refs = all.Where(t => t.Ref == id).OrderBy(t => t.Type == r.Kind || (r.Kind == "LXC" && t.Type == "CT") ? 0 : 1).ToList();
                if (refs.Count > 0) return refs.Take(1).ToList();
            }
            if (all.Where(t => t.Names.Contains(n)).ToList() is { Count: > 0 } names) return names;
            if (all.Where(t => t.Others.Contains(n)).ToList() is { Count: > 0 } others) return others;
            var trimmed = piece.Trim();
            if (IpKey(trimmed) is { } ip)
                return [.. all.Where(t => t.Ip == ip || (t.ShortIp is { } s && ip.EndsWith(s, StringComparison.Ordinal)))];
            if (ShortIpText().IsMatch(trimmed))
                return [.. all.Where(t => t.ShortIp == trimmed || (t.Ip is { } full && full.EndsWith(trimmed, StringComparison.Ordinal)))];
            return [];
        }

        [GeneratedRegex(@"^(\.\d{1,3}){1,3}$")]
        private static partial Regex ShortIpText();

        [GeneratedRegex(@"[·/,;()|→+&]")]
        private static partial Regex TargetSplit();

        private static List<string> Pieces(string text) =>
            [.. TargetSplit().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0 && s != "…").Distinct()];

        /// <summary>
        /// The items and devices a text from the old file names (a port forward's target, a pipeline step, a share): the whole
        /// text, else its pieces (split at · / , ; ( ) | → + &amp;), each by <see cref="Exact"/>; only when nothing fits that way,
        /// by the start of a name. A device named next to an item on it gives way to the item; <paramref name="where"/> (the host
        /// a step runs on) picks between items of the same name, and is the answer itself when <paramref name="whereFallback"/>
        /// and nothing else fits.
        /// </summary>
        private Found Named(string text, string? where = null, bool whereFallback = false)
        {
            var all = Targets();
            var context = (where is null ? [] : Pieces(where).Prepend(where))
                .SelectMany(p => Exact(p, all)).Where(t => !t.IsItem).Select(t => t.Id).Distinct().ToList();
            var ambiguous = new List<(string, List<string>)>();

            List<Target> Narrow(List<Target> hits, IEnumerable<string> devices)
            {
                if (hits.Count <= 1) return hits;
                // "Home Assistant" on the host "homeassistant": the item is meant, not its host
                hits = [.. hits.Where(t => t.IsItem || !hits.Any(o => o.IsItem && o.Device == t.Id))];
                if (hits.Count <= 1) return hits;
                var set = devices.ToHashSet();
                var inside = hits.Where(t => t.IsItem && t.Device is { } d && set.Contains(d)).ToList();
                return inside.Count > 0 ? inside : hits;
            }

            // the whole text first: an item may be called "Sonarr + Radarr"
            var whole = Narrow(Exact(text, all), context);
            if (whole.Count == 1) return new Found([whole[0].Id], []);

            var parts = Pieces(text);
            var perPiece = parts.Select(p => (Piece: p, Hits: Exact(p, all))).Where(x => x.Hits.Count > 0).ToList();
            var devices = context.Concat(perPiece.Where(x => x.Hits.Count == 1 && !x.Hits[0].IsItem).Select(x => x.Hits[0].Id)).ToList();
            var ids = new List<string>();
            foreach (var (piece, hits) in perPiece)
            {
                var narrowed = Narrow(hits, devices);
                if (narrowed.Count == 1) ids.Add(narrowed[0].Id);
                else ambiguous.Add((piece, [.. narrowed.Select(t => t.Id)]));
            }
            if (ids.Count == 0 && ambiguous.Count == 0)
            {
                // the start of a name ("TrueNAS" for "TrueNAS SCALE"), only when one thing fits
                foreach (var piece in parts.Prepend(text).Distinct())
                {
                    var n = Norm(piece);
                    if (n.Length < 4) continue;
                    var hits = all.Where(t => t.Names.Any(x => x.StartsWith(n, StringComparison.Ordinal))).ToList();
                    hits = Narrow(hits, context);
                    if (hits.Count == 1)
                    {
                        ids.Add(hits[0].Id);
                        break;
                    }
                }
            }
            // a device named beside an item on it ("nginx · red"): the item is meant
            var result = ids.Distinct().ToList();
            result = [.. result.Where(id => !result.Any(o => o != id && DeviceOf(o) == id && o != DeviceOf(o)))];
            if (result.Count == 0 && ambiguous.Count == 0 && whereFallback && context.Count == 1) result.Add(context[0]);
            return new Found(result, result.Count > 0 ? [] : ambiguous);
        }

        private string NameOf(string id) => _nodes.FirstOrDefault(n => n.Id == id)?.DisplayName ?? id;

        /// <summary>"Promtail (red, green)": a name that fits several items, with the devices they are on.</summary>
        private string Several(string piece, List<string> ids) =>
            $"{piece} ({string.Join(", ", ids.Select(id => DeviceOf(id) is { } d && d != id ? NameOf(d) : NameOf(id)).Distinct())})";

        // ---------------------------------------------------------------- links

        private bool FlowBetween(string a, string b) =>
            _cables.Any(l => l.Kind == LinkKind.Flow && ((l.A.Node == a && l.B.Node == b) || (l.A.Node == b && l.B.Node == a)));

        /// <summary>Adds a link without ports (flow, Wi-Fi, tunnel) and counts it for the report line <paramref name="what"/>.</summary>
        private void AddLink(LinkKind kind, string a, string b, string? label, string what, string? vlan = null)
        {
            var prefix = kind switch { LinkKind.Flow => "flow", LinkKind.Wireless => "wifi", _ => "link" };
            _cables.Add(new Link
            {
                Id = Unique($"{prefix}-{a}-{b}"),
                Kind = kind,
                A = new PortRef(a),
                B = new PortRef(b),
                Label = string.IsNullOrWhiteSpace(label) ? null : label,
                Vlan = vlan,
            });
            _made[what] = _made.GetValueOrDefault(what) + 1;
        }

        private void AppendNotes(string id, string line)
        {
            var i = _nodes.FindIndex(n => n.Id == id);
            if (i < 0) return;
            var n = _nodes[i];
            _nodes[i] = n with { Notes = string.IsNullOrEmpty(n.Notes) ? line : $"{n.Notes}\n{line}" };
        }

        // ---------------------------------------------------------------- port forwards

        /// <summary>
        /// Port forwards (<c>port_forwards</c>, and <c>public_routes</c> of forks behind a tunnel): a flow from the internet to the
        /// item or device each one names, labelled with its ports ("80, 443/tcp"); forwards to the same target share one link. Its
        /// description goes into the target's notes. All of them are listed in the card "Open to the internet", as the old tool
        /// drew them; those that name nothing, or a name several items have, are only there.
        /// </summary>
        private void PortForwards(IEnumerable<YamlNode> list, InternetNode? internet)
        {
            var forwards = list.OfType<YamlMappingNode>().ToList();
            if (forwards.Count == 0) return;
            static string? Port(YamlMappingNode f) => Str(f, "port") ?? Str(f, "ports") ?? Str(f, "external");
            static string Proto(YamlMappingNode f) => (Str(f, "proto") ?? Str(f, "protocol"))?.ToLowerInvariant().Replace('/', '+') ?? "";
            // "443/tcp"; a route without a port (a tunnel) by how it is reached
            static string Ports(YamlMappingNode f) =>
                Port(f) is { } port ? (Proto(f) is { Length: > 0 } proto ? $"{port}/{proto}" : port) : Str(f, "pill") ?? Str(f, "via") ?? "";
            static string TargetText(YamlMappingNode f) => Str(f, "to") ?? Str(f, "target") ?? Str(f, "service") ?? Str(f, "name") ?? Str(f, "host") ?? "";
            string? What(YamlMappingNode f) => Sub(Str(f, "what") ?? Str(f, "note"));
            string Line(YamlMappingNode f)
            {
                var line = $"{Ports(f)} → {TargetText(f)}".Trim();
                return What(f) is { } w ? $"{line} · {w}" : line;
            }

            var kept = new List<string>();
            ForwardsCard(forwards);
            if (internet is null)
            {
                Warn("Listed the port forwards in the card \"Open to the internet\" only: the file has no internet section to draw them from.");
                return;
            }
            var nothing = new List<string>();
            var several = new List<string>();
            var byTarget = new List<(string Id, List<YamlMappingNode> Forwards)>();
            foreach (var f in forwards)
            {
                var to = TargetText(f);
                var found = to.Length == 0 ? new Found([], []) : Named(to);
                if (found.Ids.Count == 0)
                {
                    kept.Add(Line(f));
                    if (found.Ambiguous.Count > 0) several.Add($"{Ports(f)} → {string.Join(", ", found.Ambiguous.Select(a => Several(a.Piece, a.Ids)))}");
                    else nothing.Add($"{Ports(f)} → {(to.Length > 0 ? to : "?")}");
                    continue;
                }
                foreach (var id in found.Ids)
                {
                    var entry = byTarget.FirstOrDefault(t => t.Id == id);
                    if (entry.Id is null) byTarget.Add((id, [f]));
                    else entry.Forwards.Add(f);
                }
            }
            foreach (var (id, fs) in byTarget)
            {
                // one link per target: "80, 443/tcp · 51820/udp", the ports per protocol
                var withPort = fs.Where(f => Port(f) is not null).GroupBy(Proto)
                    .Select(g => string.Join(", ", g.Select(f => Port(f)).Distinct()) + (g.Key.Length > 0 ? $"/{g.Key}" : ""));
                var label = string.Join(" · ", withPort.Concat(fs.Where(f => Port(f) is null).Select(Ports)).Where(s => s.Length > 0).Distinct());
                AddLink(LinkKind.Flow, internet.Id, id, label, "forwards");
                foreach (var f in fs)
                    if (What(f) is { } what)
                        AppendNotes(id, Port(f) is not null ? $"Port forward {Ports(f)}: {what}"
                            : Ports(f).Length > 0 ? $"Open to the internet ({Ports(f)}): {what}" : $"Open to the internet: {what}");
            }
            if (nothing.Count > 0)
                Warn("Port forwards only in the card \"Open to the internet\", because nothing in the file goes by the name they point to: {0}.", string.Join("; ", nothing));
            if (several.Count > 0)
                Warn("Port forwards only in the card \"Open to the internet\", because the name they point to fits several items: {0}.", string.Join("; ", several));
        }

        // ---------------------------------------------------------------- media pipeline and backup steps

        /// <summary>One entry of a pipeline: its text for the note, what it names, and its part in a media pipeline.</summary>
        private sealed record Step(string Line, string Name, List<string> Ids, List<(string Piece, List<string> Ids)> Ambiguous, string? Role, string? Arrow, YamlMappingNode? M);

        private void Chains()
        {
            foreach (var (title, node) in _chains)
            {
                if (title == "Backups") Backups(node);
                else if (node is YamlSequenceNode s) Chain(title, s.Children, "pipeline");
                else if (node is YamlMappingNode m && Seq(m, "steps").Any()) Chain(title, Seq(m, "steps"), "pipeline");
                else if (node is YamlMappingNode mm && !MediaCard(title, mm)) MediaMap(title, mm);
            }
        }

        private Step StepOf(YamlNode n, string? sectionKey, string? entryKey)
        {
            var m = n as YamlMappingNode;
            var name = m is null ? Scalar(n) : Name(m) ?? Str(m, "service") ?? entryKey ?? "";
            var line = m is null ? name : Summary(m);
            if (line.Length == 0) line = name;
            var share = m is not null && (Bool(m, "share") == true || (sectionKey ?? "").Contains("share", StringComparison.OrdinalIgnoreCase));
            Found found;
            if (m is not null && Number(Str(m, "ct") ?? Str(m, "vm") ?? Str(m, "vmid")) is { } vmid)
            {
                var kind = Str(m, "vm") is not null ? "VM" : "CT";
                found = Named($"{kind} {vmid}");
                if (found.Ids.Count == 0) found = Named(name, Str(m, "where"));
            }
            else found = name.Length == 0 ? new Found([], []) : Named(name, Str(m, "where"), whereFallback: !share);
            // a share: on the pool its "pool" text names ("Vault · 35 TB used")
            if (found.Ids.Count == 0 && share && Str(m, "pool") is { } pool && Pieces(pool).FirstOrDefault() is { } poolName)
                found = Named(poolName);
            if (found.Ids.Count == 0 && m is not null && Str(m, "ip") is { } ip && !share)
                found = Named(ip) is { Ids.Count: 1 } byIp ? byIp : found;
            var words = Tokens(string.Join(" ", new[] { entryKey, name, m is null ? null : Str(m, "icon"), sectionKey }.OfType<string>()));
            var role = share ? (words.Overlaps(DownloadWords) ? "downloads" : "media") : RoleWords.FirstOrDefault(r => words.Overlaps(r.Words)).Role;
            return new Step(line, name, found.Ids, found.Ambiguous, role, m is null ? null : Str(m, "arrow") ?? Str(m, "label"), m);
        }

        private static readonly HashSet<string> DownloadWords = ["torrent", "torrents", "download", "downloads", "descargas", "incoming", "complete", "usenet"];

        private static readonly (string Role, HashSet<string> Words)[] RoleWords =
        [
            ("request", ["seerr", "overseerr", "jellyseerr", "ombi", "request", "requests", "petio"]),
            ("indexer", ["prowlarr", "jackett", "indexer", "indexers", "nzbhydra", "nzbhydra2"]),
            ("arr", ["sonarr", "radarr", "lidarr", "readarr", "bazarr", "whisparr", "arr", "arrs", "mylar"]),
            ("download", ["qbit", "qbittorrent", "sabnzbd", "sab", "nzbget", "transmission", "deluge", "rtorrent", "rutorrent", "aria2", "download", "downloads", "downloader", "torrent", "flood"]),
            ("player", ["jellyfin", "plex", "emby", "kodi", "navidrome", "player"]),
        ];

        /// <summary>
        /// A list of steps (a fork's media pipeline, backup steps): each step that names an item or device gets a flow to the
        /// next one that does, labelled with its <c>arrow</c> text, or with the steps in between that name nothing. Those, and
        /// the steps before the first and after the last, stay in a note.
        /// </summary>
        private void Chain(string title, IEnumerable<YamlNode> entries, string what)
        {
            var steps = entries.Select(e => StepOf(e, null, null)).Where(s => s.Name.Length > 0).ToList();
            if (steps.Count == 0) return;
            var made = 0;
            for (var i = 0; i < steps.Count; i++)
            {
                if (steps[i].Ids.Count == 0) continue;
                var j = i + 1;
                while (j < steps.Count && steps[j].Ids.Count == 0) j++;
                if (j >= steps.Count) break;
                var between = steps.Skip(i + 1).Take(j - i - 1).Select(s => s.Name).ToList();
                var label = steps[i].Arrow ?? (between.Count > 0 ? string.Join(" → ", between) : null);
                foreach (var a in steps[i].Ids)
                    foreach (var b in steps[j].Ids)
                        if (a != b && !FlowBetween(a, b))
                        {
                            AddLink(LinkKind.Flow, a, b, label, what);
                            made++;
                        }
            }
            var kept = made == 0 ? steps : [.. steps.Where(s => s.Ids.Count == 0)];
            if (kept.Count > 0) AddNote(Ident(title), title, kept.Select(s => s.Line));
            ReportSteps(title, steps, kept, made);
        }

        /// <summary>
        /// The old tool's media pipeline (<c>nodes</c>, <c>arrs</c>, <c>shares</c>): build.py drew the arrows itself, so they are
        /// worked out from what each entry is: request app → *arr apps ← indexer; *arr apps → download client → download share →
        /// media share → player. Shares are the pool they are on; whoever mounts a share gets a flow to it. Entries that name
        /// nothing, or have no part in that order, stay in the note.
        /// </summary>
        private void MediaMap(string title, YamlMappingNode mp)
        {
            var steps = new List<Step>();
            var other = new List<string>();
            void Collect(YamlNode n, string section)
            {
                switch (n)
                {
                    case YamlMappingNode m when Name(m) is not null:
                        steps.Add(StepOf(m, section, null));
                        break;
                    case YamlMappingNode m:
                        foreach (var (k, v) in Entries(m))
                            if (v is YamlMappingNode vm && Name(vm) is not null) steps.Add(StepOf(vm, section, k));
                            else Collect(v, section);
                        break;
                    case YamlSequenceNode s:
                        foreach (var x in s.Children) Collect(x, section);
                        break;
                    case YamlScalarNode { Value.Length: > 0 } sc:
                        other.Add(sc.Value!);
                        break;
                }
            }
            foreach (var (k, v) in Entries(mp)) Collect(v, k);
            if (steps.Count == 0) return;

            var start = _cables.Count;
            var used = new HashSet<Step>();
            var made = 0;
            List<Step> Of(string role) => [.. steps.Where(s => s.Role == role && s.Ids.Count > 0)];
            void Edge(string from, string to, string label)
            {
                foreach (var a in Of(from))
                    foreach (var b in Of(to))
                        foreach (var ai in a.Ids)
                            foreach (var bi in b.Ids)
                            {
                                if (ai == bi) continue;
                                used.Add(a);
                                used.Add(b);
                                if (FlowBetween(ai, bi)) continue;
                                AddLink(LinkKind.Flow, ai, bi, label, "pipeline");
                                made++;
                            }
            }
            Edge("request", "arr", "request");
            Edge("indexer", "arr", "indexers");
            Edge("arr", "download", "grab");
            Edge("download", "downloads", "download");
            Edge("downloads", "media", "import");
            Edge("media", "player", "library");
            if (made > 0)
            {
                // whoever mounts a share reads from it: "mounts: CT 152 · 154"
                foreach (var s in steps.Where(s => s.Role is "media" or "downloads" && s.Ids.Count > 0 && s.M is not null))
                {
                    var any = false;
                    foreach (var by in MountedBy(Str(s.M, "mounts")))
                        foreach (var share in s.Ids)
                            if (by != share && !FlowBetween(by, share))
                            {
                                AddLink(LinkKind.Flow, by, share, s.Name, "mounts");
                                any = true;
                            }
                    if (any || used.Contains(s)) used.Add(s);
                }
            }
            // steps that are on the same item as a linked one (Prowlarr in the *arr container) are shown by that link
            var linked = _cables.Skip(start).SelectMany(l => new[] { l.A.Node, l.B.Node }).ToHashSet();
            foreach (var s in steps.Where(s => s.Ids.Count > 0 && s.Ids.All(linked.Contains))) used.Add(s);
            var kept = made == 0 ? steps : [.. steps.Where(s => !used.Contains(s))];
            if (kept.Count > 0 || (made == 0 && other.Count > 0)) AddNote(Ident(title), title, kept.Select(s => s.Line).Concat(made == 0 ? other : []));
            ReportSteps(title, steps, kept, made);
        }

        /// <summary>The items a <c>mounts</c> text names: "CT 152 · 154" (the kind carries over), "VM 957, 958", names.</summary>
        private List<string> MountedBy(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return [];
            var ids = new List<string>();
            string? kind = null;
            foreach (var piece in Pieces(text))
            {
                var p = piece;
                if (GuestRef(p) is { } r) kind = r.Kind;
                else if (kind is not null && Regex.IsMatch(p, @"^#?\d+$")) p = $"{kind} {p.TrimStart('#')}";
                if (Named(p).Ids is [var one]) ids.Add(one);
            }
            return [.. ids.Distinct()];
        }

        private void ReportSteps(string title, List<Step> steps, List<Step> kept, int made)
        {
            var media = title != "Backups";
            if (made == 0)
            {
                if (media && steps.Any(s => s.Ids.Count > 0))
                    Warn("Kept the media pipeline as a note: its steps are not apps the import can put in order (request app, indexer, *arr app, download client, share, player).");
                else if (media)
                    Warn("Kept the media pipeline as a note: nothing in the file goes by the names of its steps.");
                else
                    Warn("Kept the backup steps as a note: fewer than two of them name an item or device.");
                return;
            }
            var nothing = kept.Where(s => s.Ids.Count == 0 && s.Ambiguous.Count == 0).Select(s => s.Name).ToList();
            var several = kept.Where(s => s.Ids.Count == 0 && s.Ambiguous.Count > 0).Select(s => string.Join(", ", s.Ambiguous.Select(a => Several(a.Piece, a.Ids)))).ToList();
            var unplaced = kept.Where(s => s.Ids.Count > 0).Select(s => s.Name).ToList();
            if (nothing.Count > 0)
                Warn(media ? "Kept these steps of the media pipeline in a note, because nothing in the file goes by their name: {0}."
                           : "Kept these backup steps in a note, because nothing in the file goes by their name: {0}.", string.Join(", ", nothing));
            if (several.Count > 0)
                Warn(media ? "Kept these steps of the media pipeline in a note, because their name fits several items: {0}."
                           : "Kept these backup steps in a note, because their name fits several items: {0}.", string.Join("; ", several));
            if (unplaced.Count > 0)
                Warn("Kept these steps of the media pipeline in a note, because the import can't tell where they fit: {0}.", string.Join(", ", unplaced));
        }

        /// <summary>
        /// Backups: a list of steps (or <c>steps:</c>) chained like a pipeline, or jobs with a source and a target
        /// (<c>from</c>/<c>source</c> → <c>to</c>/<c>target</c>), each a flow labelled with its name or schedule.
        /// </summary>
        private void Backups(YamlNode node)
        {
            var entries = node switch
            {
                YamlSequenceNode s => s.Children.ToList(),
                YamlMappingNode m when Get(m, "steps") is YamlSequenceNode st => st.Children.ToList(),
                YamlMappingNode m when Get(m, "jobs") is YamlSequenceNode jb => jb.Children.ToList(),
                _ => [],
            };
            var jobs = entries.OfType<YamlMappingNode>().Where(j => (Str(j, "from") ?? Str(j, "source")) is not null && (Str(j, "to") ?? Str(j, "target")) is not null).ToList();
            if (jobs.Count == 0)
            {
                Chain("Backups", entries, "backups");
                return;
            }
            var kept = new List<string>();
            foreach (var j in jobs)
            {
                var from = Named(Str(j, "from") ?? Str(j, "source")!).Ids;
                var to = Named(Str(j, "to") ?? Str(j, "target")!).Ids;
                var label = Name(j) ?? Str(j, "schedule") ?? Str(j, "tool") ?? "backup";
                var any = false;
                foreach (var a in from)
                    foreach (var b in to)
                        if (a != b && !FlowBetween(a, b))
                        {
                            AddLink(LinkKind.Flow, a, b, label, "backups");
                            any = true;
                        }
                if (!any) kept.Add(Line(Name(j), $"{Str(j, "from") ?? Str(j, "source")} → {Str(j, "to") ?? Str(j, "target")}", Str(j, "schedule"), Str(j, "note")));
            }
            if (kept.Count > 0)
            {
                AddNote("backups", "Backups", kept);
                Warn("Kept these backup jobs in a note, because their source or target names nothing in the file: {0}.", string.Join("; ", kept));
            }
        }

        // ---------------------------------------------------------------- mounts, uplinks, connections

        /// <summary>
        /// The keys read later (<see cref="LaterKeys"/>): mounts become flows to the shares, <c>link: wifi</c> a Wi-Fi link,
        /// <c>link: wired</c> and <c>connection: "router lan2"</c> a cable; then devices that say they reach the network over
        /// Wi-Fi or a mesh get a Wi-Fi link. What can't be drawn goes back into the fields.
        /// </summary>
        private void Later()
        {
            foreach (var (id, key, value) in _later)
            {
                var keep = key switch
                {
                    "mounts" => Mounts(id, value),
                    "link" => LinkKey(id, value),
                    _ => Connection(id, value, null),
                };
                if (keep is not null) KeepField(id, key, keep);
            }
            WirelessUplinks();
            if (_wired.Count > 0)
                Warn("Cabled the hosts the old file marks as wired or connected to a device; check the ports, the file doesn't always name one: {0}.", string.Join(", ", _wired));
        }

        /// <summary>A detail that couldn't be drawn goes back into the node's fields (as before), or is reported when too deep.</summary>
        private void KeepField(string id, string key, YamlNode value)
        {
            var i = _nodes.FindIndex(n => n.Id == id);
            if (i < 0) return;
            var n = _nodes[i];
            var text = FieldValue(value, ", ");
            if (text is null || (n.Fields?.Count ?? 0) >= Command.MaxFields)
            {
                _dropped[key] = _dropped.GetValueOrDefault(key) + 1;
                return;
            }
            if (text.Length == 0) return;
            _nodes[i] = n with { Fields = (n.Fields ?? []).Add(new NodeField { Name = key, Value = text }) };
            _kept[key] = _kept.GetValueOrDefault(key) + 1;
        }

        /// <summary>
        /// <c>mounts: [media, backup]</c> on a host: a flow from the host to each pool (or share item) whose share it names, one
        /// per pool, labelled with the shares. Returns what names nothing (kept as the field), or null.
        /// </summary>
        private YamlNode? Mounts(string id, YamlNode value)
        {
            var names = value switch
            {
                YamlSequenceNode s => s.Children.Select(Scalar).Where(x => x.Length > 0).ToList(),
                YamlScalarNode sc => Pieces(sc.Value ?? ""),
                _ => null,
            };
            if (names is null) return value;
            var pools = _nodes.OfType<ItemNode>().Where(i => i.Type is "POOL" or "SHARE").ToList();
            var byPool = new List<(string Pool, List<string> Shares)>();
            var missing = new List<string>();
            foreach (var name in names)
            {
                var n = Norm(name);
                var hits = pools.Where(p => Norm(p.Name) == n || p.Rows.Any(r => Norm(r.Name) == n)).Select(p => p.Id).Distinct().ToList();
                if (hits.Count != 1 || hits[0] == id)
                {
                    missing.Add(name);
                    continue;
                }
                var entry = byPool.FirstOrDefault(b => b.Pool == hits[0]);
                if (entry.Pool is null) byPool.Add((hits[0], [name]));
                else entry.Shares.Add(name);
            }
            foreach (var (pool, shares) in byPool)
                if (!FlowBetween(id, pool)) AddLink(LinkKind.Flow, id, pool, string.Join(", ", shares), "mounts");
            return missing.Count == 0 ? null : new YamlSequenceNode(missing.Select(m => new YamlScalarNode(m)));
        }

        /// <summary>
        /// <c>link: {kind: wifi, ssid: Home}</c> (or <c>link: wifi</c>): a Wi-Fi link from the device that sends the SSID;
        /// <c>link: {kind: wired, speed: 1G}</c>: a cable to the device it names, or the only switch or router. Keys it doesn't
        /// read stay as the field; null when everything was drawn.
        /// </summary>
        private YamlNode? LinkKey(string id, YamlNode value)
        {
            var m = value as YamlMappingNode;
            var kind = (m is null ? Scalar(value) : Str(m, "kind") ?? Str(m, "type") ?? Str(m, "medium"))?.Trim().ToLowerInvariant();
            var read = new HashSet<string> { "kind", "type", "medium" };
            bool done;
            switch (kind)
            {
                case "wifi" or "wi-fi" or "wireless" or "wlan":
                    read.UnionWith(["ssid", "ap", "to", "via"]);
                    done = Wifi(id, Str(m, "ssid"), Str(m, "ap") ?? Str(m, "to") ?? Str(m, "via"));
                    break;
                case "wired" or "ethernet" or "cable" or "lan" or "copper":
                    read.UnionWith(["speed", "to", "via", "port"]);
                    done = Wired(id, Str(m, "to") ?? Str(m, "via"), Str(m, "port"), Speed(Str(m, "speed")));
                    break;
                default:
                    return value;
            }
            if (!done) return value;
            if (m is null) return null;
            var rest = Entries(m).Where(e => !read.Contains(e.Key)).ToList();
            if (rest.Count == 0) return null;
            var left = new YamlMappingNode();
            foreach (var (k, v) in rest) left.Add(k, v);
            return left;
        }

        /// <summary>The devices that send Wi-Fi: access points, devices with SSIDs, routers that mention Wi-Fi.</summary>
        private List<DeviceNode> Senders(string except) =>
        [
            .. RealDevices.Where(d => d.Id != except && (d.Role == "ap" || d.Ssids.Count > 0
                || (d.Role is "firewall" or "isp" && (WifiWords().IsMatch($"{d.Type} {d.Model} {d.Name} {d.Os}") || d.Services.Any(s => WifiWords().IsMatch($"{s.Name} {s.Note}")))))),
        ];

        /// <summary>A Wi-Fi link to <paramref name="id"/> from the device that sends <paramref name="ssid"/>, the one named, or the only sender.</summary>
        private bool Wifi(string id, string? ssid, string? from)
        {
            if (_cables.Any(l => l.Kind == LinkKind.Wireless && l.Touches(id))) return true;
            var senders = Senders(id);
            DeviceNode? sender = null;
            Ssid? sent = null;
            if (ssid is not null)
            {
                var n = Norm(ssid);
                var hits = senders.Where(d => d.Ssids.Any(s => Norm(s.Name) == n || Norm(s.RedactedName) == n)).ToList();
                if (hits.Count == 1)
                {
                    sender = hits[0];
                    sent = sender.Ssids.First(s => Norm(s.Name) == n || Norm(s.RedactedName) == n);
                }
            }
            if (sender is null && from is not null && FindDevice(from, id) is { } named) sender = RealDevices.First(d => d.Id == named);
            sender ??= senders.Where(d => d.Role == "ap").ToList() is [var onlyAp] ? onlyAp : senders is [var only] ? only : null;
            if (sender is null) return false;
            sent ??= sender.Ssids is [var one] && ssid is null ? one : null;
            var vlan = sent?.Vlan ?? (sender.Ssids.Select(s => s.Vlan).OfType<string>().Distinct().ToList() is [var v] ? v : null)
                       ?? (_nodes.FirstOrDefault(n => n.Id == id) as DeviceNode)?.Vlan;
            AddLink(LinkKind.Wireless, sender.Id, id, sent?.Name ?? ssid, "wifi", vlan);
            return true;
        }

        /// <summary>
        /// A cable from <paramref name="id"/> to the device named (or the only switch, else the only router or ISP box), on the
        /// port the text names when it is free, else a new one. Not when the host has a cable already.
        /// </summary>
        private bool Wired(string id, string? to, string? port, string? speed)
        {
            if (_nodes.FirstOrDefault(n => n.Id == id) is not DeviceNode self) return false;
            if (_cables.Any(l => l.Kind == LinkKind.Cable && l.Touches(id))) return true;
            string? peer;
            if (to is not null) peer = Peer(to, id);
            else
            {
                var others = RealDevices.Where(d => d.Id != id).ToList();
                peer = (others.Where(d => d.Role == "switch").ToList() is [var sw] ? sw
                        : others.Where(d => d.Role == "firewall").ToList() is [var fw] ? fw
                        : others.Where(d => d.Role == "isp").ToList() is [var isp] ? isp : null)?.Id;
            }
            if (peer is null) return false;
            var mine = FreePort(id, "eth0");
            var theirs = PeerPort(peer, $"{to} {port}") ?? AddPort(peer, "eth", new Port { Id = "", Untagged = self.Vlan }, false);
            Connect(peer, theirs, id, mine, speed);
            _wired.Add($"{self.Name} → {NameOf(peer)}");
            return true;
        }

        /// <summary>The device a connection text names: loosely like a port's "to", or the only one whose name contains a word of it.</summary>
        private string? Peer(string text, string except)
        {
            if (FindDevice(text, except) is { } id) return id;
            foreach (var word in Tokens(text).Where(w => w.Length >= 4 && !w.All(char.IsDigit)))
            {
                var hits = RealDevices.Where(d => d.Id != except && new[] { d.Name, d.Model, d.Id }.Any(s => Norm(s).Contains(word, StringComparison.Ordinal))).ToList();
                if (hits.Count == 1) return hits[0].Id;
            }
            return null;
        }

        /// <summary>A free port on <paramref name="peer"/> that the text names ("lan0", "port 4", "eth2").</summary>
        private string? PeerPort(string peer, string text)
        {
            if (_nodes.FirstOrDefault(n => n.Id == peer) is not DeviceNode d) return null;
            var words = Tokens(text);
            return d.Ports.FirstOrDefault(p => !CableAt(peer, p.Id) && (words.Contains(p.Id.ToLowerInvariant()) || (p.Label is { } l && words.Contains(l.ToLowerInvariant()))))?.Id;
        }

        /// <summary><c>connection: "MochaBin lan0"</c>, <c>uplink: "switch port 8"</c>: a cable to the device (and port) it names.</summary>
        private YamlNode? Connection(string id, YamlNode value, string? speed) =>
            value is YamlScalarNode { Value: { Length: > 0 } text } && Wired(id, text, text, speed) ? null : value;

        /// <summary>
        /// A device without a cable or Wi-Fi link whose own texts say it reaches the network over Wi-Fi or a mesh ("wireless
        /// uplink", a NETWORK tile "Wi-Fi 5 · the uplink", an access point called "mesh"): a Wi-Fi link from the router or access
        /// point that has a cable and sends Wi-Fi.
        /// </summary>
        private void WirelessUplinks()
        {
            foreach (var d in RealDevices.ToList())
            {
                if (_cables.Any(l => l.Touches(d.Id) && l.Kind is LinkKind.Cable or LinkKind.Wireless)) continue;
                // each text on its own: "Wi-Fi 6" in the model and "PoE uplink" in the config are no wireless uplink
                var texts = new[] { d.Type, d.Model, d.Os, d.Config }.OfType<string>()
                    .Concat(d.Hardware.Select(h => $"{h.Label} {h.Value} {h.Sub}"))
                    .Concat((d.Fields ?? []).Where(f => f.Name is "link" or "uplink" or "connection").Select(f => f.Value)).ToList();
                var mesh = (d.Role == "ap" && MeshWord().IsMatch($"{d.Name} {d.Type} {d.Model} {d.Os}")) || texts.Any(t => MeshWord().IsMatch(t) && WirelessWord().IsMatch(t));
                var uplink = mesh || texts.Any(t => WirelessWord().IsMatch(t) && UplinkWord().IsMatch(t));
                if (!uplink) continue;
                var senders = Senders(d.Id).Where(s => _cables.Any(l => l.Kind == LinkKind.Cable && l.Touches(s.Id))).ToList();
                var sender = senders.Count == 1 ? senders[0]
                    : senders.Where(s => s.Role is "firewall" or "isp").ToList() is [var router] ? router
                    : senders.Where(s => s.Role == "ap").ToList() is [var ap] ? ap : null;
                if (sender is null) continue;
                var vlan = sender.Ssids.Select(s => s.Vlan).OfType<string>().Distinct().ToList() is [var v] ? v : d.Vlan;
                AddLink(LinkKind.Wireless, sender.Id, d.Id, mesh ? "mesh" : null, "uplinks", vlan);
            }
        }

        [GeneratedRegex(@"\bmesh\b", RegexOptions.IgnoreCase)]
        private static partial Regex MeshWord();

        [GeneratedRegex(@"wi-?fi|wireless|wlan|\b\d(\.\d)? ?ghz\b", RegexOptions.IgnoreCase)]
        private static partial Regex WirelessWord();

        [GeneratedRegex(@"uplink|backhaul|no ethernet", RegexOptions.IgnoreCase)]
        private static partial Regex UplinkWord();

        // ---------------------------------------------------------------- report

        /// <summary>How many links the import made from the file's words, first the total, then a line per kind.</summary>
        private void LinkReport()
        {
            var total = _made.Values.Sum();
            if (total == 0) return;
            if (total == 1) Warn("Made 1 link besides the cables from what the old file describes:");
            else Warn("Made {0} links besides the cables from what the old file describes (Layers in the toolbar hides a kind if the diagram gets busy):", total.ToString());
            void Line(string key, string text)
            {
                if (_made.GetValueOrDefault(key) is var n and > 0) Warn(text, n.ToString());
            }
            Line("forwards", "Port forwards as Flow links from the internet, labelled with the ports: {0}");
            Line("pipeline", "Media pipeline steps as Flow links: {0}");
            Line("backups", "Backups as Flow links: {0}");
            Line("mounts", "Mounts as Flow links from the host to the share: {0}");
            Line("wifi", "Wi-Fi links from the access point or router that sends the SSID: {0}");
            Line("uplinks", "Wireless uplinks and mesh as Wi-Fi links: {0}");
        }
    }
}
