using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Buildings;

/// <summary>
/// How buildings relate to land and roads (decision 0018). It only reads the road network through
/// its public members, and stores nothing.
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
        foreach (RoadSegment candidate in roads.Segments.OrderBy(candidate => candidate.Id.Value))
        {
            if (RunsThroughCellAtGround(land, roads.PolylineOf(candidate.Id), x, y))
            {
                segment = candidate.Id;
                return true;
            }
        }

        segment = default;
        return false;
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
        foreach (RoadNode node in roads.Nodes.OrderBy(node => node.Id.Value))
        {
            double distance = Math.Sqrt(Square(node.Position.X - centreX) + Square(node.Position.Y - centreY));
            if (distance > maxDistance
                || distance >= bestDistance
                || roads.SegmentsAt(node.Id).Count == 0
                || RoadProfile.LevelAt(land, node.Position) != RoadLevel.Ground)
            {
                continue;
            }

            best = node.Id;
            bestDistance = distance;
        }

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
