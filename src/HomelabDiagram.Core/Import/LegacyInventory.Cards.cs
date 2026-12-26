using System.Collections.Immutable;
using HomelabDiagram.Core.Model;
using YamlDotNet.RepresentationModel;

namespace HomelabDiagram.Core.Import;

/// <summary>
/// The old tool's info panels as cards: "Open to the internet" (the port forwards, a row each) and the media pipeline when the
/// file says which box connects to which (<c>links</c>): a box per entry and an arrow per link, as build.py drew them.
/// </summary>
public static partial class LegacyInventory
{
    private sealed partial class Importer
    {
        /// <summary>The card "Open to the internet": a row per forward, its port, where it goes, what for and its protocols.</summary>
        private void ForwardsCard(List<YamlMappingNode> forwards)
        {
            var rows = forwards.Select(f =>
            {
                var port = Str(f, "port") ?? Str(f, "ports") ?? Str(f, "external");
                var proto = Str(f, "proto") ?? Str(f, "protocol");
                // a route without a port (behind a tunnel) says how it comes in instead
                var badges = proto is not null
                    ? proto.Split(['/', '+', ',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToUpperInvariant())
                    : new[] { Str(f, "pill") ?? Str(f, "via") }.OfType<string>();
                return new CardRow
                {
                    Key = Sub(port),
                    Name = Str(f, "to") ?? Str(f, "target") ?? Str(f, "service") ?? Str(f, "name") ?? Str(f, "host") ?? "",
                    Note = Sub(Str(f, "what") ?? Str(f, "note")),
                    Badges = [.. badges.Distinct()],
                };
            });
            _nodes.Add(new CardNode { Id = Unique("open-to-the-internet"), Name = "Open to the internet", Note = "port forwards", Rows = [.. rows] });
        }

        /// <summary>Section names of a media pipeline that hold a list of apps drawn as one box ("the download clients").</summary>
        private static readonly Dictionary<string, string> GroupNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["arrs"] = "*arr apps",
            ["downloaders"] = "download clients",
            ["downloads"] = "download clients",
            ["clients"] = "download clients",
            ["players"] = "players",
            ["indexers"] = "indexers",
        };

        /// <summary>Words a link key uses for the internet side (the indexer sites, the web).</summary>
        private static readonly HashSet<string> OutsideWords = ["net", "internet", "web", "www", "wan", "online"];

        /// <summary>
        /// The media pipeline as a card, when it says which entry connects to which (<c>links: {a_b: [why]}</c>, a and b the
        /// entries' keys): a box per entry of <c>nodes</c> (dotted when it is nothing of the lab: users, indexer sites), one box
        /// with a row per app for a list (<c>arrs</c>, <c>downloaders</c>), a dashed box per share, an arrow per link and the
        /// footnote. A box that names an item of the file stands for it. False when there are no links (the arrows are then
        /// worked out from what each entry is, <see cref="MediaMap"/>).
        /// </summary>
        private bool MediaCard(string title, YamlMappingNode mp)
        {
            if (Map(mp, "links") is not { } links || !Entries(links).Any()) return false;
            var cardId = Unique(Ident(title));
            var boxes = new List<(string Key, ItemNode Box, string Words)>();
            string BoxId(string key) => Unique($"{cardId}-{Ident(key)}");
            void Add(string key, ItemNode box, string words)
            {
                box = box with { Id = BoxId(key), Parent = cardId };
                boxes.Add((key, box, words.ToLowerInvariant()));
                _nodes.Add(box);
            }
            // the item an entry is (the Jellyfin box: the Jellyfin container), not the one it runs in (Recyclarr in the *arr container)
            string? Of(YamlMappingNode m, string section, string key) =>
                StepOf(m, section, key).Ids is [var one] && _nodes.FirstOrDefault(n => n.Id == one) is { } target
                && Norm(target.DisplayName) == Norm(Name(m) ?? key) ? one : null;

            _nodes.Add(new CardNode { Id = cardId, Name = title, Footer = Sub(Str(mp, "footnote") ?? Str(mp, "footer")), Note = Sub(Str(mp, "note")) });
            foreach (var (section, value) in Entries(mp))
            {
                if (section is "links" or "footnote" or "footer" or "note" or "title") continue;
                var share = section.Contains("share", StringComparison.OrdinalIgnoreCase);
                switch (value)
                {
                    case YamlMappingNode m:
                        foreach (var (key, v) in Entries(m))
                        {
                            if (v is not YamlMappingNode e) continue;
                            var name = Name(e) ?? key;
                            var (type, guest) = Guest(e);
                            var of = Of(e, section, key);
                            // what names nothing in the file and runs nowhere is outside the lab: the users, the indexer sites
                            var outside = !share && StepOf(e, section, key).Ids.Count == 0 && guest is null && Str(e, "ip") is null;
                            var mounts = Str(e, "mounts");
                            Add(key, new ItemNode
                            {
                                Id = "",
                                Name = name,
                                Type = share ? "SHARE" : type,
                                Ref = guest,
                                Note = Sub(share ? Str(e, "pool") ?? Str(e, "sub") : Str(e, "sub") ?? Str(e, "note")),
                                Icons = Icons(e),
                                Border = share ? BoxBorder.Dashed : outside ? BoxBorder.Dotted : null,
                                Of = of,
                                Rows = mounts is null ? [] : [new ItemRow { Name = "mounted by", Note = mounts }],
                            }, $"{key} {name} {Str(e, "sub")}");
                        }
                        break;
                    case YamlSequenceNode s:
                        // a list of apps: one box, a row each ("qBittorrent · CT 140 · ↔ peers")
                        var apps = s.Children.OfType<YamlMappingNode>().Where(a => Name(a) is not null).ToList();
                        if (apps.Count == 0) break;
                        var guests = apps.Select(Guest).Distinct().ToList();
                        var (gType, gRef) = guests.Count == 1 ? guests[0] : ("", null);
                        Add(section, new ItemNode
                        {
                            Id = "",
                            Name = GroupNames.GetValueOrDefault(section) ?? section,
                            Type = gType,
                            Ref = gRef,
                            Rows = [.. apps.Select(a => new ItemRow
                            {
                                Icon = Icons(a).FirstOrDefault(),
                                Name = Name(a)!,
                                Note = Line(guests.Count == 1 ? null : Guest(a) is { Ref: { } r } g ? $"{g.Type} {r}" : null, Sub(Str(a, "sub") ?? Str(a, "note"))) is { Length: > 0 } note ? note : null,
                            })],
                        }, $"{section} {string.Join(' ', apps.Select(a => Name(a)))}");
                        break;
                }
            }

            // which box a word of a link key means: its key, the start of its key, a word of its name or rows, or the internet side
            (string Key, ItemNode Box, string Words)? Find(string word)
            {
                var w = word.ToLowerInvariant();
                foreach (var test in new Func<(string Key, ItemNode Box, string Words), bool>[]
                         {
                             b => b.Key.Equals(w, StringComparison.OrdinalIgnoreCase),
                             b => b.Key.StartsWith(w, StringComparison.OrdinalIgnoreCase) || w.StartsWith(b.Key, StringComparison.OrdinalIgnoreCase),
                             b => Tokens(b.Words).Any(t => t.StartsWith(w, StringComparison.Ordinal)),
                             b => OutsideWords.Contains(w) && b.Box.Border == BoxBorder.Dotted && !b.Key.Contains("user", StringComparison.OrdinalIgnoreCase),
                         })
                {
                    var hits = boxes.Where(test).ToList();
                    if (hits.Count == 1) return hits[0];
                    if (hits.Count > 1) return null;
                }
                return null;
            }

            var made = 0;
            var unknown = new List<string>();
            foreach (var (key, why) in Entries(links))
            {
                // "users_seerr", "maintainerr_jellyfin": split where both sides name a box
                var parts = key.Split('_');
                var pair = Enumerable.Range(1, Math.Max(0, parts.Length - 1))
                    .Select(i => (A: Find(string.Join('_', parts[..i])), B: Find(string.Join('_', parts[i..]))))
                    .FirstOrDefault(x => x.A is not null && x.B is not null && x.A.Value.Box.Id != x.B.Value.Box.Id);
                if (pair.A is not { } a || pair.B is not { } b)
                {
                    unknown.Add(key);
                    continue;
                }
                var label = why switch
                {
                    YamlSequenceNode lines => string.Join(" ", lines.Children.Select(Scalar).Where(x => x.Length > 0)),
                    _ => Scalar(why),
                };
                _cables.Add(new Link { Id = Unique($"flow-{a.Box.Id}-{b.Box.Id}"), Kind = LinkKind.Flow, A = new PortRef(a.Box.Id), B = new PortRef(b.Box.Id), Label = label.Length == 0 ? null : Sub(label) });
                made++;
            }
            Warn("Made the media pipeline a card with {0} boxes and {1} arrows between them, as the old tool drew it.", boxes.Count.ToString(), made.ToString());
            if (unknown.Count > 0)
                Warn("Left out these links of the media pipeline, because their key doesn't name two of its entries: {0}.", string.Join(", ", unknown));
            return true;
        }

        /// <summary>"CT" and "154" from <c>ct: 154</c> (or <c>vm</c>, <c>vmid</c>); empty when it runs in no guest.</summary>
        private static (string Type, string? Ref) Guest(YamlMappingNode m) =>
            Str(m, "ct") is { } ct ? ("CT", ct) : Str(m, "vm") is { } vm ? ("VM", vm) : Str(m, "vmid") is { } id ? ("CT", id) : ("", null);
    }
}
