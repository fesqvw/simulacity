using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>
/// A uniform grid over the plan, used to find road segments near a polyline without checking every
/// segment (decision 0016). It only narrows down candidates: the exact tests stay in
/// <see cref="RoadNetwork"/>, so using the index never changes what a road meets.
/// </summary>
/// <remarks>
/// Each straight piece of a segment's polyline is registered in every cell its bounding box touches,
/// grown by a small margin. Long diagonal pieces are cut in halves until each part covers only a few
/// cells, so they don't fill whole rectangles. Anything too big or too far out for the grid goes in an
/// "everywhere" list that every query returns.
/// </remarks>
internal sealed class SegmentGrid
{
    /// <summary>Metres per cell. Roads are usually tens of metres long, so cells hold a handful of pieces.</summary>
    public const double DefaultCellSize = 32;

    // The margin has to be more than the snap distance, because pieces closer than that count as touching.
    private const double Margin = 4 * RoadNetwork.SnapDistance;
    private const int MaxCellsPerPart = 4;
    private const int MaxDepth = 24;
    private const double MaxCoordinate = 1e9;

    // A piece longer than this many cells isn't listed cell by cell, as that costs time and memory in
    // proportion to its length. It goes in the "everywhere" list instead.
    private const int MaxCellsAcross = 4096;

    private readonly double _cellSize;
    private readonly Dictionary<long, List<SegmentId>> _cells = [];
    private readonly Dictionary<SegmentId, long[]> _cellsOf = [];
    private readonly HashSet<SegmentId> _everywhere = [];

    public SegmentGrid(double cellSize = DefaultCellSize)
    {
        _cellSize = cellSize;
    }

    /// <summary>Registers a segment's polyline.</summary>
    public void Add(SegmentId id, IReadOnlyList<Point3> polyline)
    {
        var cells = new HashSet<long>();
        bool fits = true;
        for (int i = 1; i < polyline.Count && fits; i++)
        {
            fits = CellsAlong(polyline[i - 1], polyline[i], cells, 0);
        }

        if (!fits)
        {
            _everywhere.Add(id);
            return;
        }

        long[] keys = [.. cells];
        _cellsOf.Add(id, keys);
        foreach (long key in keys)
        {
            if (!_cells.TryGetValue(key, out List<SegmentId>? ids))
            {
                _cells.Add(key, ids = []);
            }

            ids.Add(id);
        }
    }

    /// <summary>Forgets a segment.</summary>
    public void Remove(SegmentId id)
    {
        if (_everywhere.Remove(id) || !_cellsOf.Remove(id, out long[]? keys))
        {
            return;
        }

        foreach (long key in keys)
        {
            List<SegmentId> ids = _cells[key];
            ids.Remove(id);
            if (ids.Count == 0)
            {
                _cells.Remove(key);
            }
        }
    }

    /// <summary>
    /// The segments that might touch a polyline: every one that touches it, and possibly more.
    /// </summary>
    /// <returns>The candidates' IDs, or <see langword="null"/> if every segment is a candidate.</returns>
    public HashSet<SegmentId>? Candidates(IReadOnlyList<Point3> polyline)
    {
        var cells = new HashSet<long>();
        for (int i = 1; i < polyline.Count; i++)
        {
            if (!CellsAlong(polyline[i - 1], polyline[i], cells, 0))
            {
                return null;
            }
        }

        var result = new HashSet<SegmentId>(_everywhere);
        foreach (long key in cells)
        {
            if (_cells.TryGetValue(key, out List<SegmentId>? ids))
            {
                result.UnionWith(ids);
            }
        }

        return result;
    }

    /// <summary>
    /// The segments that might have a point in a box in plan: every one that has, and possibly more.
    /// </summary>
    /// <returns>The candidates' IDs, or <see langword="null"/> if every segment is a candidate.</returns>
    public HashSet<SegmentId>? Candidates(double minX, double minY, double maxX, double maxY)
    {
        if (!(minX >= -MaxCoordinate && maxX <= MaxCoordinate && minY >= -MaxCoordinate && maxY <= MaxCoordinate))
        {
            return null;
        }

        int x0 = Cell(minX), x1 = Cell(maxX), y0 = Cell(minY), y1 = Cell(maxY);
        if ((double)(x1 - x0 + 1) * (y1 - y0 + 1) > _cells.Count)
        {
            return null; // Looking in every cell of the box would cost more than checking every segment.
        }

        var result = new HashSet<SegmentId>(_everywhere);
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (_cells.TryGetValue(Key(x, y), out List<SegmentId>? ids))
                {
                    result.UnionWith(ids);
                }
            }
        }

        return result;
    }

    /// <summary>Adds the cells a straight piece touches. <see langword="false"/> if there are too many to list.</summary>
    private bool CellsAlong(Point3 a, Point3 b, HashSet<long> cells, int depth)
    {
        double minX = Math.Min(a.X, b.X) - Margin, maxX = Math.Max(a.X, b.X) + Margin;
        double minY = Math.Min(a.Y, b.Y) - Margin, maxY = Math.Max(a.Y, b.Y) + Margin;
        if (Math.Abs(minX) > MaxCoordinate || Math.Abs(maxX) > MaxCoordinate
            || Math.Abs(minY) > MaxCoordinate || Math.Abs(maxY) > MaxCoordinate
            || (depth == 0 && (maxX - minX) + (maxY - minY) > MaxCellsAcross * _cellSize))
        {
            return false;
        }

        int x0 = Cell(minX), x1 = Cell(maxX), y0 = Cell(minY), y1 = Cell(maxY);
        long count = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
        if (count > MaxCellsPerPart && depth < MaxDepth)
        {
            var middle = new Point3((a.X + b.X) / 2, (a.Y + b.Y) / 2, 0);
            return CellsAlong(a, middle, cells, depth + 1) && CellsAlong(middle, b, cells, depth + 1);
        }

        if (count > 4096)
        {
            return false;
        }

        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                cells.Add(Key(x, y));
            }
        }

        return true;
    }

    private int Cell(double coordinate) => (int)Math.Floor(coordinate / _cellSize);

    internal static long Key(int x, int y) => ((long)x << 32) | (uint)y;
}

/// <summary>A grid of nodes, so nodes near a position are found without checking every node.</summary>
internal sealed class NodeGrid
{
    private const double CellSize = 32;
    private const double MaxCoordinate = 1e9;

    private readonly Dictionary<long, List<RoadNode>> _cells = [];

    /// <summary>Registers a node.</summary>
    public void Add(RoadNode node)
    {
        long key = KeyAt(node.Position.X, node.Position.Y);
        if (!_cells.TryGetValue(key, out List<RoadNode>? nodes))
        {
            _cells.Add(key, nodes = []);
        }

        nodes.Add(node);
    }

    /// <summary>Forgets a node.</summary>
    public void Remove(RoadNode node)
    {
        long key = KeyAt(node.Position.X, node.Position.Y);
        if (_cells.TryGetValue(key, out List<RoadNode>? nodes) && nodes.Remove(node) && nodes.Count == 0)
        {
            _cells.Remove(key);
        }
    }

    /// <summary>The nodes in cells within <paramref name="distance"/> of a position, and possibly more.</summary>
    public IEnumerable<RoadNode> Near(double x, double y, double distance)
    {
        int x0 = Cell(x - distance), x1 = Cell(x + distance), y0 = Cell(y - distance), y1 = Cell(y + distance);
        for (int cx = x0; cx <= x1; cx++)
        {
            for (int cy = y0; cy <= y1; cy++)
            {
                if (_cells.TryGetValue(SegmentGrid.Key(cx, cy), out List<RoadNode>? nodes))
                {
                    foreach (RoadNode node in nodes)
                    {
                        yield return node;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Visits nodes outwards from a position, a ring of cells at a time, so roughly nearest first.
    /// <paramref name="visit"/> returns how far from the position nodes still matter, in metres: every
    /// node at least that close is visited, and possibly more.
    /// </summary>
    public void VisitOutwards(double x, double y, double reach, Func<RoadNode, double> visit)
    {
        int centreX = Cell(x), centreY = Cell(y);

        // A node in ring r is at least r - 1 cells away. The extra millimetre keeps ties despite rounding.
        for (int r = 0; (r - 1) * CellSize <= reach + 0.001; r++)
        {
            if (8L * r > _cells.Count)
            {
                // The ring has more cells than are in use, so go through the ones that are left instead.
                foreach ((long key, List<RoadNode> nodes) in _cells)
                {
                    if (Math.Max(Math.Abs((long)(int)(key >> 32) - centreX), Math.Abs((long)(int)key - centreY)) >= r)
                    {
                        foreach (RoadNode node in nodes)
                        {
                            reach = visit(node);
                        }
                    }
                }

                return;
            }

            for (int dx = -r; dx <= r; dx++)
            {
                // The whole column at the ring's sides, and only its two ends in between.
                for (int dy = -r; dy <= r; dy += Math.Abs(dx) == r ? 1 : 2 * r)
                {
                    if (_cells.TryGetValue(SegmentGrid.Key(centreX + dx, centreY + dy), out List<RoadNode>? nodes))
                    {
                        foreach (RoadNode node in nodes)
                        {
                            reach = visit(node);
                        }
                    }
                }
            }
        }
    }

    private static long KeyAt(double x, double y) => SegmentGrid.Key(Cell(x), Cell(y));

    // Far out coordinates share cells at the edge. That's slower but still right, as callers check exactly.
    private static int Cell(double coordinate) => (int)Math.Floor(Math.Clamp(coordinate, -MaxCoordinate, MaxCoordinate) / CellSize);
}
