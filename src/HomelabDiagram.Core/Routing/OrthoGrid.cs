using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Routing;

/// <summary>
/// The last resort for a route whose quick candidates (a few lanes and detours) all run through a card or along other links:
/// the cheapest orthogonal path on a sparse grid of the lines just outside the cards and through the middle of the gaps
/// between them, searched over position and heading (A*). It prices length, corners, running on top of the links already
/// drawn and crossing them, as the routers' own scores do. The search first stays near the ends and only looks further
/// when it finds no way there; the routers only ask for it when their candidates fail, so routing stays fast.
/// </summary>
internal static class OrthoGrid
{
    public enum Heading { Right, Left, Down, Up }

    /// <param name="Bend">A corner.</param>
    /// <param name="Beside">Per px of running within <paramref name="Near"/> of a stretch already taken, along it.</param>
    /// <param name="Crossing">Crossing a stretch already taken.</param>
    /// <param name="Clear">Running closer than this beside a card (outside it) costs <paramref name="Hug"/> × (Clear − distance)²
    /// per px, so in a narrow gap the middle is cheapest (0: no such cost).</param>
    public readonly record struct Costs(double Bend, double Beside, double Near, double Crossing, double Clear = 0, double Hug = 0);

    /// <summary>
    /// A place the path may start or end: just outside a card, where the stub out of it ends. A start leaves in
    /// <paramref name="Dir"/>; an end is then entered in <paramref name="Dir"/>. <paramref name="Cost"/>: what that way out
    /// costs besides the path.
    /// </summary>
    public readonly record struct Spot(Pt At, Heading Dir, double Cost);

    /// <summary>How far round the ends the first search looks (px).</summary>
    private const double Reach = 480;

    /// <summary>The path from one start to one end, corners only, with the spots it took; null when the cards close every way.</summary>
    /// <param name="cards">The cards a line keeps <see cref="Costs.Clear"/> from (null: none).</param>
    public static (List<Pt> Pts, int Start, int End)? Find(IReadOnlyList<Spot> starts, IReadOnlyList<Spot> ends,
        IReadOnlyList<Rect> blockers, double clear, IReadOnlyList<(Pt A, Pt B)> occupied, Costs costs, IReadOnlyList<Rect>? cards = null)
    {
        if (starts.Count == 0 || ends.Count == 0) return null;
        var all = starts.Concat(ends).Select(s => s.At).ToList();
        var box = new Rect(all.Min(p => p.X), all.Min(p => p.Y), 0, 0);
        box = box with { W = all.Max(p => p.X) - box.X, H = all.Max(p => p.Y) - box.Y };
        cards ??= [];
        return Search(starts, ends, blockers, clear, occupied, costs, cards, box.Inflate(Reach))
            ?? Search(starts, ends, blockers, clear, occupied, costs, cards, null);
    }

    /// <summary>The same for one start and one end.</summary>
    public static List<Pt>? Find(Pt from, Heading start, Pt to, Heading end, IReadOnlyList<Rect> blockers, double clear,
        IReadOnlyList<(Pt A, Pt B)> occupied, Costs costs) =>
        Find([new Spot(from, start, 0)], [new Spot(to, end, 0)], blockers, clear, occupied, costs)?.Pts;

    /// <param name="window">Only lines inside it (null: everywhere).</param>
    private static (List<Pt> Pts, int Start, int End)? Search(IReadOnlyList<Spot> starts, IReadOnlyList<Spot> ends,
        IReadOnlyList<Rect> blockers, double clear, IReadOnlyList<(Pt A, Pt B)> occupied, Costs costs, IReadOnlyList<Rect> cards, Rect? window)
    {
        static bool Meets(Rect r, Rect w) => r.X < w.Right && r.Right > w.X && r.Y < w.Bottom && r.Bottom > w.Y;
        var walls = window is { } win ? blockers.Where(r => Meets(r, win)).ToList() : [.. blockers];

        // the lines: through the ends, just outside every card, and in the middle of each gap too narrow for two such lines
        var xs = new HashSet<double>();
        var ys = new HashSet<double>();
        foreach (var s in starts.Concat(ends))
        {
            xs.Add(Math.Round(s.At.X, 1));
            ys.Add(Math.Round(s.At.Y, 1));
        }
        foreach (var r in walls)
        {
            xs.Add(Math.Round(r.X - clear, 1));
            xs.Add(Math.Round(r.Right + clear, 1));
            ys.Add(Math.Round(r.Y - clear, 1));
            ys.Add(Math.Round(r.Bottom + clear, 1));
        }
        // (the gaps between the cards themselves when there are any: the walls may keep a margin round some)
        var sides = cards.Count > 0 ? [.. cards.Where(r => window is not { } wc || Meets(r, wc))] : walls;
        foreach (var a in sides)
            foreach (var b in sides)
            {
                var gx = b.X - a.Right;
                if (gx > 0 && gx < 2 * clear && b.Y < a.Bottom && b.Bottom > a.Y) xs.Add(Math.Round((a.Right + b.X) / 2, 1));
                var gy = b.Y - a.Bottom;
                if (gy > 0 && gy < 2 * clear && b.X < a.Right && b.Right > a.X) ys.Add(Math.Round((a.Bottom + b.Y) / 2, 1));
            }
        if (window is { } w)
        {
            xs.RemoveWhere(x => x < w.X || x > w.Right);
            ys.RemoveWhere(y => y < w.Y || y > w.Bottom);
        }
        var gxs = xs.Order().ToArray();
        var gys = ys.Order().ToArray();
        int nx = gxs.Length, ny = gys.Length;
        int Cell(Pt p) => Array.IndexOf(gys, Math.Round(p.Y, 1)) * nx + Array.IndexOf(gxs, Math.Round(p.X, 1));

        // what is closed: points inside a card, and the stretches between neighbouring points that run through one
        var shut = new bool[nx * ny];
        var hShut = new bool[nx * ny];   // (i, j) → (i + 1, j)
        var vShut = new bool[nx * ny];   // (i, j) → (i, j + 1)
        const double E = 0.5;
        static int Lo(double[] a, double v) => Math.Max(0, ~Array.BinarySearch(a, v + 1e-6) - 1);
        foreach (var r in walls)
            for (var j = Lo(gys, r.Y); j < ny && gys[j] < r.Bottom; j++)
                for (var i = Lo(gxs, r.X); i < nx && gxs[i] < r.Right; i++)
                {
                    var (x, y) = (gxs[i], gys[j]);
                    var inY = y > r.Y + E && y < r.Bottom - E;
                    var inX = x > r.X + E && x < r.Right - E;
                    if (inX && inY) shut[j * nx + i] = true;
                    if (inY && i + 1 < nx && gxs[i + 1] > r.X + E && x < r.Right - E) hShut[j * nx + i] = true;
                    if (inX && j + 1 < ny && gys[j + 1] > r.Y + E && y < r.Bottom - E) vShut[j * nx + i] = true;
                }

        // the stretches already taken, per line: those along it (close enough to count as on top) and those across it
        var hAlong = new List<(double A, double B)>?[ny];
        var hAcross = new List<double>?[ny];
        var vAlong = new List<(double A, double B)>?[nx];
        var vAcross = new List<double>?[nx];
        foreach (var (p, q) in occupied)
        {
            var level = Math.Abs(p.Y - q.Y) < 0.01;
            if (!level && Math.Abs(p.X - q.X) >= 0.01) continue;
            var (a, b) = level ? (Math.Min(p.X, q.X), Math.Max(p.X, q.X)) : (Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y));
            var (along, across, alongLines, acrossLines, at) = level ? (hAlong, vAcross, gys, gxs, p.Y) : (vAlong, hAcross, gxs, gys, p.X);
            for (var k = Lo(alongLines, at - costs.Near); k < alongLines.Length && alongLines[k] < at + costs.Near; k++)
                if (Math.Abs(alongLines[k] - at) < costs.Near) (along[k] ??= []).Add((a, b));
            for (var k = Lo(acrossLines, a); k < acrossLines.Length && acrossLines[k] < b; k++)
                if (acrossLines[k] > a) (across[k] ??= []).Add(at);
        }
        // and the cards each line runs close beside: where, and what that costs per px
        var hHug = new List<(double A, double B, double Cost)>?[ny];
        var vHug = new List<(double A, double B, double Cost)>?[nx];
        if (costs.Clear > 0)
            foreach (var r in cards)
            {
                for (var k = Lo(gys, r.Y - costs.Clear); k < ny && gys[k] < r.Bottom + costs.Clear; k++)
                    if (gys[k] < r.Y || gys[k] > r.Bottom)
                        (hHug[k] ??= []).Add((r.X, r.Right, Hug(gys[k] < r.Y ? r.Y - gys[k] : gys[k] - r.Bottom)));
                for (var k = Lo(gxs, r.X - costs.Clear); k < nx && gxs[k] < r.Right + costs.Clear; k++)
                    if (gxs[k] < r.X || gxs[k] > r.Right)
                        (vHug[k] ??= []).Add((r.Y, r.Bottom, Hug(gxs[k] < r.X ? r.X - gxs[k] : gxs[k] - r.Right)));
            }
        double Hug(double d) => d < costs.Clear ? (costs.Clear - d) * (costs.Clear - d) * costs.Hug : 0;

        // a crossing is counted on the stretch that starts at it or passes it (half-open), so it counts once on a path
        double Step(double lo, double hi, List<(double A, double B)>? along, List<double>? across, List<(double A, double B, double Cost)>? hug)
        {
            var c = hi - lo;
            if (along is not null)
                foreach (var (a, b) in along)
                    c += Math.Max(0, Math.Min(hi, b) - Math.Max(lo, a)) * costs.Beside;
            if (hug is not null)
                foreach (var (a, b, cost) in hug)
                    c += Math.Max(0, Math.Min(hi, b) - Math.Max(lo, a)) * cost;
            if (across is not null)
                foreach (var v in across)
                    if (v >= lo && v < hi) c += costs.Crossing;
            return c;
        }

        // A* over (point, heading) from every start at once; a heading never reverses on the spot
        var goals = new Dictionary<int, List<int>>();
        for (var k = 0; k < ends.Count; k++)
        {
            var c = Cell(ends[k].At);
            if (c < 0 || shut[c]) continue;
            if (!goals.TryGetValue(c, out var list)) goals[c] = list = [];
            list.Add(k);
        }
        if (goals.Count == 0) return null;
        var states = nx * ny * 4;
        var g = new double[states];
        Array.Fill(g, double.PositiveInfinity);
        var prev = new int[states];
        var open = new PriorityQueue<int, double>();
        double H(int i, int j)
        {
            var h = double.MaxValue;
            foreach (var e in ends) h = Math.Min(h, Math.Abs(gxs[i] - e.At.X) + Math.Abs(gys[j] - e.At.Y));
            return h;
        }
        var origin = new Dictionary<int, int>();
        for (var k = 0; k < starts.Count; k++)
        {
            var c = Cell(starts[k].At);
            if (c < 0 || shut[c]) continue;
            var s0 = c * 4 + (int)starts[k].Dir;
            if (starts[k].Cost >= g[s0]) continue;
            g[s0] = starts[k].Cost;
            prev[s0] = -1;
            origin[s0] = k;
            open.Enqueue(s0, starts[k].Cost + H(c % nx, c / nx));
        }
        var (goal, goalEnd, goalCost) = (-1, -1, double.PositiveInfinity);
        while (open.TryDequeue(out var s, out var f))
        {
            if (f >= goalCost) break;
            var cell = s / 4;
            var dir = (Heading)(s % 4);
            var (i, j) = (cell % nx, cell / nx);
            var gs = g[s];
            if (f > gs + H(i, j) + 1e-6) continue;   // a stale entry
            if (goals.TryGetValue(cell, out var here))
                foreach (var k in here)
                {
                    var last = dir == ends[k].Dir ? 0 : Opposite(dir) == ends[k].Dir ? double.PositiveInfinity : costs.Bend;
                    if (gs + last + ends[k].Cost < goalCost) (goal, goalEnd, goalCost) = (s, k, gs + last + ends[k].Cost);
                }
            foreach (var d in (ReadOnlySpan<Heading>)[Heading.Right, Heading.Left, Heading.Down, Heading.Up])
            {
                if (d == Opposite(dir)) continue;
                var (ni, nj) = d switch { Heading.Right => (i + 1, j), Heading.Left => (i - 1, j), Heading.Down => (i, j + 1), _ => (i, j - 1) };
                if (ni < 0 || nj < 0 || ni >= nx || nj >= ny || shut[nj * nx + ni]) continue;
                double step;
                if (d is Heading.Right or Heading.Left)
                {
                    var k = Math.Min(i, ni);
                    if (hShut[j * nx + k]) continue;
                    step = Step(gxs[k], gxs[k + 1], hAlong[j], hAcross[j], hHug[j]);
                }
                else
                {
                    var k = Math.Min(j, nj);
                    if (vShut[k * nx + i]) continue;
                    step = Step(gys[k], gys[k + 1], vAlong[i], vAcross[i], vHug[i]);
                }
                var ns = (nj * nx + ni) * 4 + (int)d;
                var ng = gs + step + (d == dir ? 0 : costs.Bend);
                if (ng >= g[ns]) continue;
                g[ns] = ng;
                prev[ns] = s;
                open.Enqueue(ns, ng + H(ni, nj));
            }
        }
        if (goal < 0) return null;

        var pts = new List<Pt>();
        var first = goal;
        for (var s = goal; s >= 0; s = prev[s])
        {
            pts.Add(new Pt(gxs[s / 4 % nx], gys[s / 4 / nx]));
            first = s;
        }
        pts.Reverse();
        // the lines are rounded to 0.1 px: the ends' own lines get their exact place back, so the stubs out of them stay straight
        var exact = starts.Concat(ends).Select(s => s.At).ToList();
        for (var k = 0; k < pts.Count; k++)
            foreach (var e in exact)
            {
                if (Math.Abs(pts[k].X - e.X) < 0.06) pts[k] = pts[k] with { X = e.X };
                if (Math.Abs(pts[k].Y - e.Y) < 0.06) pts[k] = pts[k] with { Y = e.Y };
            }
        return (CableRouter.Clean(pts), origin[first], goalEnd);
    }

    public static Heading Opposite(Heading h) => h switch
    {
        Heading.Right => Heading.Left,
        Heading.Left => Heading.Right,
        Heading.Down => Heading.Up,
        _ => Heading.Down,
    };
}
