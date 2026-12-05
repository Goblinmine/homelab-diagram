using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// The links' labels, once every link is routed (cables and the rest), so the canvas and the export draw the same:
/// <list type="bullet">
/// <item>Links whose labels say the same and that run together for a while (on top of each other, or a few px apart: Wi-Fi
/// to clients routed by hand, flows into one proxy, power with the same outlet text; and always the links of one bundle, see
/// <see cref="LinkRouter"/>) get it once: on the part most of them share that has room for it.</item>
/// <item>No label covers another, a bond's or a speed tag: one that would moves along its own line to the nearest free
/// place clear of the cards, or is left out when its line has none.</item>
/// <item>A label moved by hand (<see cref="Link.LabelAt"/>) stays where it is (unless it covers another moved by hand, a bond's
/// or a speed tag) and stands for the links it runs together with; a bond's label stays with its ring.</item>
/// </list>
/// Labels in no such conflict stay where the routers put them. Cheap: the links are compared only with those of the same
/// text, and a label is only searched a new place for when it has to move.
/// </summary>
public static class LinkLabels
{
    /// <summary>Lines closer than this side by side read as one.</summary>
    private const double Together = 10;
    /// <summary>Lines that read as one for this long run together (a fan-out shares at least the stub it leaves its card with).</summary>
    private const double Joined = 16;
    /// <summary>A label across a level stretch keeps this far from its ends (corners, arrows, plugs).</summary>
    private const double EndRoom = 12;
    /// <summary>A label beside an upright stretch keeps this far from its ends, so an upright stretch needs twice this.</summary>
    private const double UprightRoom = 20;
    /// <summary>How far apart the places tried along a line are.</summary>
    private const double Step = 4;
    /// <summary>A label given a new place keeps this far from the other labels (a little line between two reads as two).</summary>
    private const double Apart = 3;

    private sealed class Entry
    {
        public required int Index;
        public required RoutedLink Rc;
        public required string Text;
        public required double Width;
        /// <summary>The width of the line (a label beside an upright stretch keeps clear of it).</summary>
        public required double Line;
        /// <summary>Where it is drawn; null: not drawn (another link carries it, or there was no room).</summary>
        public LabelSpot? Spot;
        public bool ByHand;
    }

    /// <summary>A straight part of a line: level (<see cref="At"/> = y, from x <see cref="Lo"/> to <see cref="Hi"/>) or
    /// upright (<see cref="At"/> = x, from y Lo to Hi).</summary>
    private readonly record struct Stretch(bool Level, double At, double Lo, double Hi)
    {
        public double Length => Hi - Lo;
    }

    /// <summary>The links with their labels resolved (see the class); <paramref name="links"/> itself when nothing has a label.</summary>
    public static List<RoutedLink> Resolve(RenderContext ctx, IReadOnlyDictionary<string, NodeLayout> nodes, List<RoutedLink> links)
    {
        var entries = new List<Entry>();
        // what a label must not cover: bonds' labels, speed tags, and the labels accepted so far
        var taken = new List<Rect>();
        for (var i = 0; i < links.Count; i++)
        {
            var rc = links[i];
            if (rc.Bond is { } bond)
            {
                taken.Add(bond.LabelBox(bond.LabelWidth));
                continue;
            }
            if (rc.InBond) continue;
            foreach (var at in LinkRenderer.TagSpots(ctx, rc)) taken.Add(LinkRenderer.TagBox(ctx, rc.Link, at));
            if (ctx.LinkLabel(rc.Link) is not { } text || string.IsNullOrWhiteSpace(text) || rc.Points.Count < 2) continue;
            var spot = rc.LabelPlaced ? rc.Label : LinkRenderer.DefaultSpot(ctx, rc, text);
            entries.Add(new Entry
            {
                Index = i,
                Rc = rc,
                Text = text,
                Width = Draw.LabelWidth(ctx, text, RouteLabel.Size),
                Line = LinkRenderer.LookOf(ctx, rc.Link).Width,
                Spot = spot,
                ByHand = rc.Link.LabelAt is not null && spot is not null,
            });
        }
        if (entries.Count == 0) return links;

        // links with the same text that run together, or form one bundle
        var root = Enumerable.Range(0, entries.Count).ToArray();
        int Find(int k)
        {
            while (root[k] != k) k = root[k] = root[root[k]];
            return k;
        }
        foreach (var same in Enumerable.Range(0, entries.Count).GroupBy(k => entries[k].Text, StringComparer.Ordinal))
        {
            var ks = same.ToList();
            if (ks.Count < 2) continue;
            var stretches = ks.ToDictionary(k => k, k => Stretches(entries[k].Rc.Points));
            for (var a = 0; a < ks.Count; a++)
                for (var b = a + 1; b < ks.Count; b++)
                {
                    var (ka, kb) = (ks[a], ks[b]);
                    if (Find(ka) == Find(kb)) continue;
                    if (OneBundle(entries[ka].Rc.Link, entries[kb].Rc.Link) || RunTogether(stretches[ka], stretches[kb]))
                        root[Find(ka)] = Find(kb);
                }
        }
        var groups = Enumerable.Range(0, entries.Count).GroupBy(Find).Select(g => g.Select(k => entries[k]).ToList()).Where(g => g.Count > 1).ToList();

        // one label per group: one moved by hand stands for the rest; two or more drawn get one, placed again below
        var shared = new List<(List<Entry> Links, List<(Entry E, LabelSpot Was)> Drawn)>();
        foreach (var g in groups)
        {
            if (g.Any(e => e.ByHand))
            {
                foreach (var e in g.Where(e => !e.ByHand)) e.Spot = null;
                continue;
            }
            if (g.Count(e => e.Spot is not null) < 2) continue;
            shared.Add((g, [.. g.Where(e => e.Spot is not null).Select(e => (e, e.Spot!.Value))]));
            foreach (var e in g) e.Spot = null;
        }

        // labels moved by hand stay (one dropped on another, a bond's or a speed tag goes to the nearest free place on its
        // line, as one dropped on a card does); the others stay where they are when that covers no label placed before them
        // (cables' first), else they move
        var cards = nodes.Values.Where(n => n.Node is not AreaNode).Select(n => (n.Node.Id, n.Bounds)).ToList();
        foreach (var e in entries.Where(e => e.ByHand))
        {
            if (taken.Any(r => r.Intersects(Box(e.Spot!.Value, e.Width))) && Nearest(e, e.Spot!.Value, Blockers([e], cards, nodes), taken) is { } free)
                e.Spot = free;
            taken.Add(Box(e.Spot!.Value, e.Width));
        }
        var moving = new List<(Entry E, LabelSpot Was)>();
        foreach (var e in entries.Where(e => !e.ByHand && e.Spot is not null).OrderBy(e => e.Rc.Link.PortToPort ? 0 : 1))
        {
            var box = Box(e.Spot!.Value, e.Width);
            if (taken.Any(r => r.Intersects(box)))
            {
                moving.Add((e, e.Spot.Value));
                e.Spot = null;
            }
            else taken.Add(box);
        }
        foreach (var (g, drawn) in shared)
        {
            if (PlaceShared(g, Blockers(g, cards, nodes), taken)) continue;
            // no room on their lines: the first of their labels where they were that covers no other
            foreach (var (e, was) in drawn)
                if (!taken.Any(r => r.Intersects(Box(was, e.Width))))
                {
                    e.Spot = was;
                    taken.Add(Box(was, e.Width));
                    break;
                }
        }
        foreach (var (e, was) in moving)
        {
            var spot = Nearest(e, was, Blockers([e], cards, nodes), taken);
            if (spot is not { } s) continue;
            e.Spot = s;
            taken.Add(Box(s, e.Width));
        }

        var result = links;
        foreach (var e in entries)
        {
            if (e.Rc.LabelPlaced && e.Rc.Label == e.Spot) continue;
            if (ReferenceEquals(result, links)) result = [.. links];
            result[e.Index] = e.Rc with { LabelPlaced = true, Label = e.Spot };
        }
        return result;
    }

    /// <summary>The box a label at <paramref name="s"/>, <paramref name="width"/> wide, covers (with its knock-out, as <see cref="Draw.Label"/> draws it).</summary>
    public static Rect Box(LabelSpot s, double width)
    {
        var left = s.Anchor == "middle" ? s.X - width / 2 : s.Anchor == "start" ? s.X : s.X - width;
        return new Rect(left, s.Y - RouteLabel.Size - 2, width, RouteLabel.Size + 9);
    }

    /// <summary>One bundle of <see cref="LinkRouter"/>: of one kind from one node (and port), with the same label and network.</summary>
    private static bool OneBundle(Link a, Link b) =>
        !a.PortToPort && !b.PortToPort && !a.Manual && !b.Manual && a.Kind == b.Kind && a.A.Node == b.A.Node && a.A.Port == b.A.Port
        && a.Label == b.Label && a.Vlan == b.Vlan;

    private static List<Stretch> Stretches(IReadOnlyList<Pt> pts)
    {
        var list = new List<Stretch>(pts.Count);
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            if (Math.Abs(p.Y - q.Y) < 0.01 && Math.Abs(p.X - q.X) >= 0.5) list.Add(new Stretch(true, p.Y, Math.Min(p.X, q.X), Math.Max(p.X, q.X)));
            else if (Math.Abs(p.X - q.X) < 0.01 && Math.Abs(p.Y - q.Y) >= 0.5) list.Add(new Stretch(false, p.X, Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y)));
        }
        return list;
    }

    /// <summary>How much room a label <paramref name="width"/> px wide needs along a stretch.</summary>
    private static double Room(bool level, double width) => level ? width + 2 * EndRoom : 2 * UprightRoom;

    /// <summary>Do two lines run together: side by side within <see cref="Together"/> for <see cref="Joined"/> px or more?</summary>
    private static bool RunTogether(List<Stretch> a, List<Stretch> b)
    {
        foreach (var s in a)
            foreach (var t in b)
                if (s.Level == t.Level && Math.Abs(s.At - t.At) <= Together && Math.Min(s.Hi, t.Hi) - Math.Max(s.Lo, t.Lo) >= Joined)
                    return true;
        return false;
    }

    /// <summary>
    /// What a label must keep off besides other labels: the cards (but the ones the links end inside, whose chips and text
    /// it keeps off instead), as the link router's labels do.
    /// </summary>
    private static List<Rect> Blockers(List<Entry> links, List<(string Id, Rect Bounds)> cards, IReadOnlyDictionary<string, NodeLayout> nodes)
    {
        var inside = links.SelectMany(e => new[] { e.Rc.A, e.Rc.B }).Where(end => end.CardId != end.NodeId).Select(end => end.CardId).ToHashSet();
        var list = cards.Where(c => !inside.Contains(c.Id)).Select(c => c.Bounds).ToList();
        foreach (var id in inside)
            if (nodes.TryGetValue(id, out var n))
                list.AddRange(n.Regions.Where(r => r.Kind is "item" or "block").Select(r => n.Abs(r.Rect)));
        return list;
    }

    /// <summary>
    /// One label for links that run together: on the part of their lines most of them share (the longest of those first),
    /// carried by a link that runs there; else on the part fewer share, down to one link's own. False when none has room.
    /// </summary>
    private static bool PlaceShared(List<Entry> group, List<Rect> blockers, List<Rect> taken)
    {
        var lines = group.Select(e => Stretches(e.Rc.Points)).ToList();
        var pieces = new List<(Entry Carrier, int Order, Stretch Piece, int Count)>();
        for (var m = 0; m < group.Count; m++)
            foreach (var s in lines[m])
            {
                // where the others run along this stretch, and how many of them
                var cover = new List<(double Lo, double Hi, int Who)>();
                for (var o = 0; o < group.Count; o++)
                    if (o != m)
                        foreach (var t in lines[o])
                            if (t.Level == s.Level && Math.Abs(t.At - s.At) <= Together && Math.Min(s.Hi, t.Hi) - Math.Max(s.Lo, t.Lo) > 0.5)
                                cover.Add((Math.Max(s.Lo, t.Lo), Math.Min(s.Hi, t.Hi), o));
                var cuts = cover.SelectMany(c => new[] { c.Lo, c.Hi }).Append(s.Lo).Append(s.Hi).Distinct().Order().ToList();
                (double Lo, double Hi, int Count)? run = null;
                for (var i = 0; i < cuts.Count - 1; i++)
                {
                    var mid = (cuts[i] + cuts[i + 1]) / 2;
                    var count = 1 + cover.Where(c => c.Lo <= mid && c.Hi >= mid).Select(c => c.Who).Distinct().Count();
                    if (run is { } r && r.Count == count) run = (r.Lo, cuts[i + 1], count);
                    else
                    {
                        if (run is { } done) pieces.Add((group[m], m, s with { Lo = done.Lo, Hi = done.Hi }, done.Count));
                        run = (cuts[i], cuts[i + 1], count);
                    }
                }
                if (run is { } last) pieces.Add((group[m], m, s with { Lo = last.Lo, Hi = last.Hi }, last.Count));
            }
        foreach (var (carrier, _, piece, _) in pieces.OrderByDescending(p => p.Count).ThenByDescending(p => p.Piece.Length).ThenBy(p => p.Order))
        {
            if (piece.Length < Room(piece.Level, carrier.Width)) continue;
            var near = Near(blockers, taken, piece, carrier.Width);
            var mid = (piece.Lo + piece.Hi) / 2;
            var reach = piece.Length / 2 - (piece.Level ? carrier.Width / 2 + EndRoom : UprightRoom);
            for (var d = 0.0; d <= reach; d += Step)
                foreach (var along in d == 0 ? [mid] : new[] { mid - d, mid + d })
                    foreach (var spot in Spots(piece, along, carrier))
                        if (Free(near, Box(spot, carrier.Width)))
                        {
                            carrier.Spot = spot;
                            taken.Add(Box(spot, carrier.Width));
                            return true;
                        }
        }
        return false;
    }

    /// <summary>Does a label's box keep <see cref="Apart"/> from everything near it?</summary>
    private static bool Free(List<Rect> near, Rect box)
    {
        var room = box.Inflate(Apart);
        foreach (var r in near)
            if (r.Intersects(room)) return false;
        return true;
    }

    /// <summary>The places for a label at <paramref name="along"/> on a stretch: across a level one, right then left of an upright one.</summary>
    private static IEnumerable<LabelSpot> Spots(Stretch s, double along, Entry e)
    {
        if (s.Level)
        {
            yield return new LabelSpot(along, s.At + 4, "middle");
            yield break;
        }
        yield return new LabelSpot(s.At + e.Line / 2 + 6, along + 4, "start");
        yield return new LabelSpot(s.At - e.Line / 2 - 6, along + 4, "end");
    }

    /// <summary>The blockers and labels near a stretch (the only ones a label on it can cover).</summary>
    private static List<Rect> Near(List<Rect> blockers, List<Rect> taken, Stretch s, double width)
    {
        var reach = width + 2 * EndRoom;
        var area = s.Level ? new Rect(s.Lo - reach, s.At - reach, s.Length + 2 * reach, 2 * reach)
                           : new Rect(s.At - reach, s.Lo - reach, 2 * reach, s.Length + 2 * reach);
        return [.. blockers.Where(r => r.Intersects(area)), .. taken.Where(r => r.Intersects(area))];
    }

    /// <summary>
    /// A label that covers another: the nearest place along its own line to where it was (<paramref name="was"/>) that covers
    /// no label and no card. Above a level stretch too short to hold it as a last resort; null when there is none.
    /// </summary>
    private static LabelSpot? Nearest(Entry e, LabelSpot was, List<Rect> blockers, List<Rect> taken)
    {
        var pts = e.Rc.Points;
        var total = RouteLabel.Length(pts);
        var onLine = was.Anchor switch
        {
            "start" => new Pt(was.X - e.Line / 2 - 6, was.Y - 4),
            "end" => new Pt(was.X + e.Line / 2 + 6, was.Y - 4),
            _ => new Pt(was.X, was.Y - 4),
        };
        var from = RouteLabel.Fraction(pts, onLine) * total;
        // the stretches with where each starts along the line, and what is near each
        var parts = new List<(Stretch S, double Start, bool Forward, List<Rect> Near)>();
        var at = 0.0;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var (p, q) = (pts[i], pts[i + 1]);
            var len = Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y);
            if (Stretches([p, q]) is [var s]) parts.Add((s, at, s.Level ? q.X >= p.X : q.Y >= p.Y, Near(blockers, taken, s, e.Width)));
            at += len;
        }
        for (var d = 0.0; d <= total; d += Step)
            foreach (var s in d == 0 ? [from] : new[] { from - d, from + d })
            {
                if (s < 0 || s > total) continue;
                foreach (var (part, start, forward, near) in parts)
                {
                    if (s < start || s > start + part.Length) continue;
                    var along = forward ? part.Lo + (s - start) : part.Hi - (s - start);
                    var keep = part.Level ? e.Width / 2 + EndRoom : UprightRoom;
                    if (along - part.Lo < keep || part.Hi - along < keep) continue;
                    foreach (var spot in Spots(part, along, e))
                        if (Free(near, Box(spot, e.Width))) return spot;
                }
            }
        foreach (var (part, _, _, near) in parts.Where(x => x.S.Level && x.S.Length < Room(true, e.Width)))
        {
            var spot = new LabelSpot((part.Lo + part.Hi) / 2, part.At - 9, "middle");
            if (Free(near, Box(spot, e.Width))) return spot;
        }
        return null;
    }
}
