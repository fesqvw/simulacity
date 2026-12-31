namespace Simulacity.Import.Osm;

/// <summary>
/// The edges of an area, in metres, made from the ways round it and its holes. A point is inside by the even-odd rule,
/// so which way is a hole doesn't matter.
/// </summary>
internal sealed class Polygon
{
    /// <summary>An outline with more ends to join up than this isn't closed: each is compared with every other.</summary>
    public const int MostLooseEnds = 2000;

    private readonly List<(double Ax, double Ay, double Bx, double By)> _edges = [];

    private Polygon()
    {
    }

    public double South { get; private set; } = double.PositiveInfinity;

    public double North { get; private set; } = double.NegativeInfinity;

    public double West { get; private set; } = double.PositiveInfinity;

    public double East { get; private set; } = double.NegativeInfinity;

    public int Edges => _edges.Count;

    /// <summary>The area in square metres, holes taken off.</summary>
    public double Area { get; private set; }

    /// <summary>The middle of the area.</summary>
    public (double X, double Y) Centre { get; private set; }

    /// <summary>How many rings had to be closed, as the file lacks part of them.</summary>
    public int Closed { get; private set; }

    /// <summary>
    /// Makes an area from pieces of its outline, each a list of points and whether it is part of a hole. Pieces that
    /// share an end are joined. Ends left over, where the file lacks a part, as at the edge of an extract, are joined
    /// to the nearest other one, which closes a lake cut off there and two banks of a river. Returns
    /// <see langword="null"/> if there is no area, or if there are too many loose ends, which
    /// <paramref name="tooBroken"/> then says. <paramref name="spend"/> is told of the work done.
    /// </summary>
    public static Polygon? From(
        IEnumerable<(List<(long Id, double X, double Y)> Points, bool Hole)> pieces, Action<long> spend, out bool tooBroken)
    {
        tooBroken = false;
        var chains = new List<(List<(long Id, double X, double Y)> Points, bool Hole)>();
        var open = new Dictionary<long, List<int>>(); // Which open chains end at a node.
        var gone = new HashSet<int>();
        foreach ((List<(long Id, double X, double Y)> piece, bool hole) in pieces)
        {
            if (piece.Count < 2)
            {
                continue;
            }

            List<(long Id, double X, double Y)> chain = [.. piece];
            while (chain[0].Id != chain[^1].Id && TakeAt(chain[^1].Id) is { } next)
            {
                chain.AddRange((next[0].Id == chain[^1].Id ? next : Enumerable.Reverse(next)).Skip(1).ToList());
            }

            // What goes before is gathered last first, and put together once.
            var befores = new List<List<(long Id, double X, double Y)>>();
            long head = chain[0].Id;
            while (head != chain[^1].Id && TakeAt(head) is { } before)
            {
                befores.Add((before[^1].Id == head ? before : Enumerable.Reverse(before)).SkipLast(1).ToList());
                head = befores[^1][0].Id;
            }

            if (befores.Count > 0)
            {
                befores.Reverse();
                chain = [.. befores.SelectMany(before => before), .. chain];
            }

            int at = chains.Count;
            chains.Add((chain, hole));
            if (chain[0].Id != chain[^1].Id)
            {
                Ends(chain[0].Id).Add(at);
                Ends(chain[^1].Id).Add(at);
            }
        }

        List<int> Ends(long node) => open.TryGetValue(node, out List<int>? list) ? list : open[node] = [];

        List<(long Id, double X, double Y)>? TakeAt(long node)
        {
            if (!open.TryGetValue(node, out List<int>? list) || list.Count == 0)
            {
                return null;
            }

            spend(list.Count);
            int index = list[0];
            List<(long Id, double X, double Y)> taken = chains[index].Points;
            Ends(taken[0].Id).Remove(index);
            Ends(taken[^1].Id).Remove(index);
            gone.Add(index);
            return taken;
        }

        var polygon = new Polygon();
        var ends = new List<(int Chain, double X, double Y)>();
        double sumX = 0, sumY = 0, sum = 0, meanX = 0, meanY = 0;
        int points = 0;
        for (int c = 0; c < chains.Count; c++)
        {
            if (gone.Contains(c))
            {
                continue;
            }

            (List<(long Id, double X, double Y)> chain, bool hole) = chains[c];
            for (int i = 1; i < chain.Count; i++)
            {
                polygon.Edge(chain[i - 1].X, chain[i - 1].Y, chain[i].X, chain[i].Y);
                meanX += chain[i].X;
                meanY += chain[i].Y;
                points++;
            }

            if (chain[0].Id != chain[^1].Id)
            {
                ends.Add((c, chain[0].X, chain[0].Y));
                ends.Add((c, chain[^1].X, chain[^1].Y));
                continue;
            }

            Ring([.. chain.Select(point => (point.X, point.Y))], hole);
        }

        // Adds a closed ring to the area and the middle, by the shoelace formula about its first point to keep the
        // numbers small.
        void Ring(IReadOnlyList<(double X, double Y)> ring, bool hole)
        {
            double twice = 0, cx = 0, cy = 0, x0 = ring[0].X, y0 = ring[0].Y;
            for (int i = 1; i <= ring.Count; i++)
            {
                double ax = ring[i - 1].X - x0, ay = ring[i - 1].Y - y0;
                double bx = ring[i % ring.Count].X - x0, by = ring[i % ring.Count].Y - y0;
                double cross = (ax * by) - (bx * ay);
                twice += cross;
                cx += (ax + bx) * cross;
                cy += (ay + by) * cross;
            }

            if (Math.Abs(twice) > 1e-6)
            {
                double area = (hole ? -1 : 1) * Math.Abs(twice) / 2;
                sum += area;
                sumX += area * (x0 + (cx / (3 * twice)));
                sumY += area * (y0 + (cy / (3 * twice)));
            }
        }

        // Greedily, the nearest pair of ends first.
        var pairs = new List<(double Square, int A, int B)>();
        if (ends.Count > MostLooseEnds)
        {
            tooBroken = true;
            return null;
        }

        spend((long)ends.Count * ends.Count / 2 * 20); // Each pair is kept and sorted, which is slow work.
        for (int a = 0; a < ends.Count; a++)
        {
            for (int b = a + 1; b < ends.Count; b++)
            {
                double dx = ends[a].X - ends[b].X, dy = ends[a].Y - ends[b].Y;
                pairs.Add(((dx * dx) + (dy * dy), a, b));
            }
        }

        // End 2k is the start of an open chain and 2k + 1 its end.
        var partner = new int[ends.Count];
        var joined = new HashSet<int>();
        foreach ((_, int a, int b) in pairs.OrderBy(pair => pair.Square).ThenBy(pair => pair.A).ThenBy(pair => pair.B))
        {
            if (!joined.Contains(a) && !joined.Contains(b))
            {
                joined.Add(a);
                joined.Add(b);
                polygon.Edge(ends[a].X, ends[a].Y, ends[b].X, ends[b].Y);
                (partner[a], partner[b]) = (b, a);
            }
        }

        // The rings so closed count towards the area and the middle like any other.
        var walked = new HashSet<int>();
        for (int seed = 0; seed < ends.Count; seed += 2)
        {
            var ring = new List<(double X, double Y)>();
            bool hole = true;
            for (int end = seed; walked.Add(end / 2); end = partner[end ^ 1])
            {
                (List<(long Id, double X, double Y)> chain, bool inner) = chains[ends[end].Chain];
                hole &= inner;
                IEnumerable<(long Id, double X, double Y)> along = end % 2 == 0 ? chain : Enumerable.Reverse(chain);
                ring.AddRange(along.Select(point => (point.X, point.Y)));
            }

            if (ring.Count > 0)
            {
                Ring(ring, hole);
            }
        }

        polygon.Closed = ends.Count / 2;

        if (polygon._edges.Count < 3)
        {
            return null;
        }

        polygon.Area = Math.Max(0, sum);
        polygon.Centre = sum > 1e-6 ? (sumX / sum, sumY / sum) : (meanX / points, meanY / points);
        return polygon;
    }

    private void Edge(double ax, double ay, double bx, double by)
    {
        _edges.Add((ax, ay, bx, by));
        West = Math.Min(West, Math.Min(ax, bx));
        East = Math.Max(East, Math.Max(ax, bx));
        South = Math.Min(South, Math.Min(ay, by));
        North = Math.Max(North, Math.Max(ay, by));
    }

    /// <summary>The cells of a grid whose middles are inside, row by row from the south.</summary>
    public IEnumerable<(int X, int Y)> Cells(int width, int height, double size, Action<long> spend)
    {
        int first = (int)Math.Clamp(Math.Ceiling((South / size) - 0.5), 0, height);
        int last = (int)Math.Clamp(Math.Floor((North / size) - 0.5), -1, height - 1);
        var crossings = new List<double>();
        for (int y = first; y <= last; y++)
        {
            spend(_edges.Count);
            double middle = (y + 0.5) * size;
            crossings.Clear();
            foreach ((double ax, double ay, double bx, double by) in _edges)
            {
                if ((ay > middle) != (by > middle))
                {
                    crossings.Add(ax + ((bx - ax) * ((middle - ay) / (by - ay))));
                }
            }

            crossings.Sort();
            for (int i = 1; i < crossings.Count; i += 2)
            {
                int from = (int)Math.Clamp(Math.Ceiling((crossings[i - 1] / size) - 0.5), 0, width);
                int to = (int)Math.Clamp(Math.Floor((crossings[i] / size) - 0.5), -1, width - 1);
                spend(10L * Math.Max(0, to - from + 1)); // What is done with a cell costs far more than an edge.
                for (int x = from; x <= to; x++)
                {
                    yield return (x, y);
                }
            }
        }
    }

    /// <summary>Whether a point is inside.</summary>
    public bool Contains(double x, double y)
    {
        if (y < South || y > North)
        {
            return false;
        }

        bool inside = false;
        foreach ((double ax, double ay, double bx, double by) in _edges)
        {
            if ((ay > y) != (by > y) && x < ax + ((bx - ax) * ((y - ay) / (by - ay))))
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
