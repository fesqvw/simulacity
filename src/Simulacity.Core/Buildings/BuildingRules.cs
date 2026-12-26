using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Buildings;

/// <summary>
/// How buildings relate to land and roads (decision 0018). It only reads them, using the road
/// network's spatial index (decision 0016), and stores nothing.
/// </summary>
internal static class BuildingRules
{
    /// <summary>
    /// Whether a road runs through a cell at ground level. A road "runs through" a cell if it enters
    /// the cell's inside: running along its edge or touching a corner doesn't count, so buildings
    /// can stand right beside a road. A bridge above the cell or a tunnel below it doesn't count either
    /// (decision 0012).
    /// </summary>
    public static bool RunsThroughCellAtGround(LandGrid land, IReadOnlyList<Point3> polyline, int x, int y)
    {
        (double west, double south, double east, double north) = Inset(land, x, y);
        if (!OverlapsBox(polyline, west, south, east, north))
        {
            return false;
        }

        foreach (RoadStretch stretch in RoadProfile.Stretches(land, polyline))
        {
            if (stretch.Level != RoadLevel.Ground)
            {
                continue;
            }

            for (int i = 1; i < stretch.Points.Count; i++)
            {
                Point3 a = stretch.Points[i - 1], b = stretch.Points[i];
                if (SegmentTouchesBox(a.X, a.Y, b.X, b.Y, west, south, east, north))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Finds a road that runs through a cell at ground level.</summary>
    public static bool TryFindRoadThroughCell(LandGrid land, RoadNetwork roads, int x, int y, out SegmentId segment)
    {
        (double west, double south, double east, double north) = Inset(land, x, y);
        foreach (SegmentId id in roads.SegmentsIn(west, south, east, north))
        {
            if (RunsThroughCellAtGround(land, roads.PolylineOf(id), x, y))
            {
                segment = id;
                return true;
            }
        }

        segment = default;
        return false;
    }

    /// <summary>
    /// The buildings on the cells a road passes over, in ID order. Only these can be run through, as
    /// running through a cell means going inside it.
    /// </summary>
    public static IEnumerable<Building> BuildingsAlong(LandGrid land, BuildingRegistry buildings, IReadOnlyList<Point3> polyline)
    {
        var found = new SortedDictionary<int, Building>();
        double size = land.CellSize;
        for (int i = 1; i < polyline.Count; i++)
        {
            Point3 a = polyline[i - 1], b = polyline[i];
            if (a.X > b.X)
            {
                (a, b) = (b, a);
            }

            // Column by column, the rows between where the piece enters the column and where it leaves.
            int last = (int)Math.Clamp(Math.Floor(b.X / size), -1, land.Width - 1);
            for (int x = (int)Math.Clamp(Math.Floor(a.X / size), 0, land.Width); x <= last; x++)
            {
                double enter = a.X == b.X ? a.Y : YAt(a, b, Math.Max(a.X, x * size));
                double leave = a.X == b.X ? b.Y : YAt(a, b, Math.Min(b.X, (x + 1) * size));
                int top = (int)Math.Clamp(Math.Floor(Math.Max(enter, leave) / size), -1, land.Height - 1);
                for (int y = (int)Math.Clamp(Math.Floor(Math.Min(enter, leave) / size), 0, land.Height); y <= top; y++)
                {
                    if (buildings.TryGetAt(x, y, out Building? building))
                    {
                        found[building.Id.Value] = building;
                    }
                }
            }
        }

        return found.Values;

        static double YAt(Point3 a, Point3 b, double x) => a.Y + ((b.Y - a.Y) * ((x - a.X) / (b.X - a.X)));
    }

    /// <summary>
    /// The nearest road node to a building, measured in plan from the middle of its cell, if one is
    /// within <paramref name="maxDistance"/>. Only nodes on the ground that have a road count:
    /// a node on a bridge or in a tunnel can't be reached from the street, and one with no road
    /// leads nowhere. Ties go to the node with the lowest ID.
    /// </summary>
    public static NodeId? NearestAccessNode(LandGrid land, RoadNetwork roads, Building building, double maxDistance)
    {
        double centreX = (building.X + 0.5) * land.CellSize;
        double centreY = (building.Y + 0.5) * land.CellSize;
        NodeId? best = null;
        double bestDistance = double.PositiveInfinity;
        roads.VisitNodesOutwards(centreX, centreY, maxDistance, node =>
        {
            double distance = Math.Sqrt(Square(node.Position.X - centreX) + Square(node.Position.Y - centreY));
            if (distance <= maxDistance
                && (distance < bestDistance || (distance == bestDistance && node.Id.Value < best?.Value))
                && roads.SegmentsAt(node.Id).Count > 0
                && RoadProfile.LevelAt(land, node.Position) == RoadLevel.Ground)
            {
                best = node.Id;
                bestDistance = distance;
            }

            return Math.Min(maxDistance, bestDistance);
        });

        return best;
    }

    /// <summary>The cell's box, pulled in a little so that roads along its edges don't count as inside it.</summary>
    private static (double West, double South, double East, double North) Inset(LandGrid land, int x, int y)
    {
        const double margin = RoadNetwork.SnapDistance;
        return (
            (x * land.CellSize) + margin,
            (y * land.CellSize) + margin,
            ((x + 1) * land.CellSize) - margin,
            ((y + 1) * land.CellSize) - margin);
    }

    private static bool OverlapsBox(IReadOnlyList<Point3> polyline, double west, double south, double east, double north)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        foreach (Point3 point in polyline)
        {
            minX = Math.Min(minX, point.X);
            maxX = Math.Max(maxX, point.X);
            minY = Math.Min(minY, point.Y);
            maxY = Math.Max(maxY, point.Y);
        }

        return maxX >= west && minX <= east && maxY >= south && minY <= north;
    }

    /// <summary>Whether a straight line from (ax, ay) to (bx, by) touches a box (Liang–Barsky clipping).</summary>
    private static bool SegmentTouchesBox(double ax, double ay, double bx, double by, double west, double south, double east, double north)
    {
        double dx = bx - ax, dy = by - ay;
        double enter = 0, leave = 1;
        foreach ((double p, double q) in (ReadOnlySpan<(double, double)>)[(-dx, ax - west), (dx, east - ax), (-dy, ay - south), (dy, north - ay)])
        {
            if (p == 0)
            {
                if (q < 0)
                {
                    return false; // Parallel to this side and outside it.
                }

                continue;
            }

            double t = q / p;
            if (p < 0)
            {
                enter = Math.Max(enter, t);
            }
            else
            {
                leave = Math.Min(leave, t);
            }

            if (enter > leave)
            {
                return false;
            }
        }

        return true;
    }

    private static double Square(double value) => value * value;
}
