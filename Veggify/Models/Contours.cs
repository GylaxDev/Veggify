namespace Veggify.Models;

/// <summary>2-D point in grid units (x = column, y = row).</summary>
public readonly record struct P2(float X, float Y);

/// <summary>One iso-line (constant elevation) as a polyline in chunk-local grid units.</summary>
public sealed record ContourLine(double Level, bool IsIndex, bool Closed, P2[] Points);

/// <summary>All contour lines of one chunk for one interval.</summary>
public sealed class ContourSet
{
    public ContourSet(double interval, int indexEvery, IReadOnlyList<ContourLine> lines)
    {
        Interval = interval; IndexEvery = indexEvery; Lines = lines;
    }
    public double Interval { get; }
    public int IndexEvery { get; }
    public IReadOnlyList<ContourLine> Lines { get; }
}

/// <summary>
/// Marching-squares contour extraction. Levels are global multiples of <c>interval</c>, and edge crossings are
/// computed only from the two samples on that edge, so two neighbouring chunks that share a border row/column
/// produce identical end points there: lines are continuous across chunk borders.
/// </summary>
public static class ContourGenerator
{
    private static readonly double[] NiceSteps = { 1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000 };
    private const double Nudge = 1e-4; // avoids degenerate crossings when a sample equals the level exactly

    /// <summary>Picks a "nice" interval so a relief of <paramref name="reliefM"/> yields about <paramref name="targetLines"/> lines.</summary>
    public static double AutoInterval(double reliefM, int targetLines = 26)
    {
        if (reliefM <= 1) return 1;
        double raw = reliefM / targetLines;
        foreach (var s in NiceSteps) if (s >= raw) return s;
        return NiceSteps[^1];
    }

    public static ContourSet Generate(double[,] h, double interval, int indexEvery = 5, int smoothIterations = 1)
    {
        int rows = h.GetLength(0), cols = h.GetLength(1);
        var lines = new List<ContourLine>();
        if (interval <= 0 || rows < 2 || cols < 2) return new ContourSet(interval, indexEvery, lines);

        double min = double.MaxValue, max = double.MinValue;
        foreach (double v in h) { if (v < min) min = v; if (v > max) max = v; }

        long first = Math.Max((long)Math.Ceiling(min / interval), 1); // level 0 (sea) is skipped
        long last = (long)Math.Floor(max / interval);
        for (long k = first; k <= last; k++)
            Trace(h, rows, cols, k * interval, k % indexEvery == 0, smoothIterations, lines);
        return new ContourSet(interval, indexEvery, lines);
    }

    // Edge id: ((row * cols + col) * 2) + type;  type 0 = horizontal edge (r,c)-(r,c+1), 1 = vertical edge (r,c)-(r+1,c)
    private static long HEdge(int r, int c, int cols) => ((long)r * cols + c) * 2;
    private static long VEdge(int r, int c, int cols) => ((long)r * cols + c) * 2 + 1;

    private static void Trace(double[,] h, int rows, int cols, double level, bool isIndex, int smooth, List<ContourLine> output)
    {
        double lv = level + Nudge;
        var segs = new List<(long A, long B)>();

        for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < cols - 1; c++)
            {
                double tl = h[r, c], tr = h[r, c + 1], br = h[r + 1, c + 1], bl = h[r + 1, c];
                int idx = (tl >= lv ? 8 : 0) | (tr >= lv ? 4 : 0) | (br >= lv ? 2 : 0) | (bl >= lv ? 1 : 0);
                if (idx == 0 || idx == 15) continue;

                long T = HEdge(r, c, cols), B = HEdge(r + 1, c, cols), L = VEdge(r, c, cols), R = VEdge(r, c + 1, cols);
                switch (idx)
                {
                    case 1: segs.Add((L, B)); break;
                    case 2: segs.Add((B, R)); break;
                    case 3: segs.Add((L, R)); break;
                    case 4: segs.Add((T, R)); break;
                    case 5: // tr + bl high (saddle)
                        if ((tl + tr + br + bl) / 4 >= lv) { segs.Add((T, L)); segs.Add((B, R)); }
                        else { segs.Add((T, R)); segs.Add((L, B)); }
                        break;
                    case 6: segs.Add((T, B)); break;
                    case 7: segs.Add((T, L)); break;
                    case 8: segs.Add((T, L)); break;
                    case 9: segs.Add((T, B)); break;
                    case 10: // tl + br high (saddle)
                        if ((tl + tr + br + bl) / 4 >= lv) { segs.Add((T, R)); segs.Add((L, B)); }
                        else { segs.Add((T, L)); segs.Add((B, R)); }
                        break;
                    case 11: segs.Add((T, R)); break;
                    case 12: segs.Add((L, R)); break;
                    case 13: segs.Add((B, R)); break;
                    case 14: segs.Add((L, B)); break;
                }
            }
        if (segs.Count == 0) return;

        // adjacency: edge id -> segments touching it (at most two inside one chunk)
        var adj = new Dictionary<long, List<int>>(segs.Count * 2);
        for (int i = 0; i < segs.Count; i++)
        {
            if (!adj.TryGetValue(segs[i].A, out var la)) adj[segs[i].A] = la = new List<int>(2);
            la.Add(i);
            if (!adj.TryGetValue(segs[i].B, out var lb)) adj[segs[i].B] = lb = new List<int>(2);
            lb.Add(i);
        }

        var used = new bool[segs.Count];
        for (int i = 0; i < segs.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var path = new LinkedList<long>();
            path.AddLast(segs[i].A); path.AddLast(segs[i].B);

            bool closed = Extend(path, true, segs, adj, used);
            if (!closed) Extend(path, false, segs, adj, used);

            var pts = new List<P2>(path.Count);
            foreach (long e in path) pts.Add(PointOf(h, cols, e, lv));
            if (closed && pts.Count > 1) pts[^1] = pts[0];
            var arr = smooth > 0 ? Chaikin(pts, closed, smooth) : pts.ToArray();
            if (arr.Length >= 2) output.Add(new ContourLine(level, isIndex, closed, arr));
        }
    }

    /// <summary>Grows the path at one end. Returns true when it closes into a loop.</summary>
    private static bool Extend(LinkedList<long> path, bool atEnd, List<(long A, long B)> segs,
                               Dictionary<long, List<int>> adj, bool[] used)
    {
        while (true)
        {
            long cur = atEnd ? path.Last!.Value : path.First!.Value;
            int next = -1;
            if (adj.TryGetValue(cur, out var list))
                foreach (int s in list) if (!used[s]) { next = s; break; }
            if (next < 0) return false;
            used[next] = true;
            long other = segs[next].A == cur ? segs[next].B : segs[next].A;
            if (atEnd) path.AddLast(other); else path.AddFirst(other);
            if (path.First!.Value == path.Last!.Value && path.Count > 2) return true;
        }
    }

    private static P2 PointOf(double[,] h, int cols, long edge, double lv)
    {
        int type = (int)(edge & 1);
        long idx = edge >> 1;
        int r = (int)(idx / cols), c = (int)(idx % cols);
        if (type == 0)
        {
            double a = h[r, c], b = h[r, c + 1];
            return new P2((float)(c + (lv - a) / (b - a)), r);
        }
        else
        {
            double a = h[r, c], b = h[r + 1, c];
            return new P2(c, (float)(r + (lv - a) / (b - a)));
        }
    }

    /// <summary>Corner-cutting smoothing. Open lines keep their end points so chunk borders stay seamless.</summary>
    private static P2[] Chaikin(List<P2> pts, bool closed, int iterations)
    {
        var cur = pts;
        for (int it = 0; it < iterations && cur.Count >= 3; it++)
        {
            var next = new List<P2>(cur.Count * 2 + 2);
            int segCount = cur.Count - 1;
            if (!closed) next.Add(cur[0]);
            for (int i = 0; i < segCount; i++)
            {
                var p = cur[i]; var q = cur[i + 1];
                next.Add(new P2(0.75f * p.X + 0.25f * q.X, 0.75f * p.Y + 0.25f * q.Y));
                next.Add(new P2(0.25f * p.X + 0.75f * q.X, 0.25f * p.Y + 0.75f * q.Y));
            }
            if (closed) next.Add(next[0]); else next.Add(cur[^1]);
            cur = next;
        }
        return cur.ToArray();
    }
}
