using Simulacity.Core.Demand;
using Simulacity.Core.Agents;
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
    /// <para>
    /// A direction with more than one lane also takes up its whole width beside the centre line, forward lanes to
    /// its right and backward lanes to its left, and that mustn't reach into the cell either (decision 0037).
    /// </para>
    /// </summary>
    public static bool RunsThroughCellAtGround(
        LandGrid land, IReadOnlyList<Point3> polyline, int x, int y, int lanesForward = 1, int lanesBackward = 1)
    {
        (double west, double south, double east, double north) = Inset(land, x, y);
        double right = ReachOf(lanesForward), left = ReachOf(lanesBackward);
        double reach = Math.Max(right, left);
        if (!OverlapsBox(polyline, west - reach, south - reach, east + reach, north + reach))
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

            var box = (west, south, east, north);
            if (SideTouchesBox(stretch.Points, -1, right, box) || SideTouchesBox(stretch.Points, 1, left, box))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>How far to one side of the centre line a direction's lanes must be kept clear: nothing for one lane.</summary>
    public static double ReachOf(int lanes) => lanes > 1 ? lanes * RoadSegment.LaneWidth : 0;

    /// <summary>Finds a road that runs through a cell at ground level.</summary>
    public static bool TryFindRoadThroughCell(LandGrid land, RoadNetwork roads, int x, int y, out SegmentId segment)
    {
        (double west, double south, double east, double north) = Inset(land, x, y);
        IEnumerable<SegmentId> candidates = roads.SegmentsIn(west, south, east, north);
        if (roads.WideSegments.Count > 0)
        {
            // A wide road can reach into the cell without its centre line coming near.
            candidates = candidates.Union(roads.WideSegments).OrderBy(id => id.Value);
        }

        foreach (SegmentId id in candidates)
        {
            RoadSegment road = roads.GetSegment(id);
            if (RunsThroughCellAtGround(land, roads.PolylineOf(id), x, y, road.LanesForward, road.LanesBackward))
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
    public static IEnumerable<Building> BuildingsAlong(
        LandGrid land, BuildingRegistry buildings, IReadOnlyList<Point3> polyline, int lanesForward = 1, int lanesBackward = 1)
    {
        double reach = Math.Max(ReachOf(lanesForward), ReachOf(lanesBackward));
        if (reach > 0)
        {
            double cell = land.CellSize;
            double minX = polyline.Min(point => point.X) - reach, maxX = polyline.Max(point => point.X) + reach;
            double minY = polyline.Min(point => point.Y) - reach, maxY = polyline.Max(point => point.Y) + reach;
            return buildings.All
                .Where(building => (building.X + 1) * cell >= minX && building.X * cell <= maxX
                    && (building.Y + 1) * cell >= minY && building.Y * cell <= maxY)
                .OrderBy(building => building.Id.Value);
        }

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
    /// leads nowhere, nor does one that one-way roads keep from being both reached and left (decision 0067). Ties go
    /// to the node with the lowest ID.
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
                && roads.SegmentsAt(node.Id, TravelModes.Car).Any(roads.LeadsBack)
                && RoadProfile.LevelAt(land, node.Position) == RoadLevel.Ground)
            {
                best = node.Id;
                bestDistance = distance;
            }

            return Math.Min(maxDistance, bestDistance);
        });

        return best;
    }

    // Room kept between an access point and where a junction begins, or a road's end: a vehicle and its gap, so
    // that one pulling out or in stands clear of the node.
    private const double AccessClearance = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    // Room kept between a place people walk to and the road's end.
    private const double WalkClearance = 2;

    /// <summary>
    /// The nearest place on a road to a building, measured in plan from the middle of its cell, if one is within
    /// <paramref name="maxDistance"/>: on the ground, and clear of the junctions and ends of its road. For a vehicle
    /// it is a road that can be both got to and left again, whatever is one-way (decision 0067). Ties go to
    /// the segment with the lowest ID, then the lowest offset. For people on foot
    /// (<paramref name="modes"/> is <see cref="TravelModes.Foot"/>) it may be on a footpath too, not on a road
    /// without pavements, and need only be a couple of metres from the road's ends.
    /// </summary>
    public static RoadPoint? NearestAccessPoint(
        LandGrid land, RoadNetwork roads, Building building, double maxDistance, TravelModes modes = TravelModes.Car)
    {
        return NearestPoint(
            land, roads, (building.X + 0.5) * land.CellSize, (building.Y + 0.5) * land.CellSize, maxDistance, modes);
    }

    /// <summary>As <see cref="NearestAccessPoint"/>, from any place in plan.</summary>
    internal static RoadPoint? NearestPoint(
        LandGrid land, RoadNetwork roads, double x, double y, double maxDistance, TravelModes modes)
    {
        bool onFoot = modes == TravelModes.Foot;
        RoadPoint? best = null;
        double nearest = maxDistance;
        foreach (SegmentId id in roads.SegmentsIn(x - maxDistance, y - maxDistance, x + maxDistance, y + maxDistance)
            .OrderBy(id => id.Value))
        {
            RoadSegment segment = roads.GetSegment(id);
            if (onFoot ? !RoadDistances.IsWalkable(segment) : segment.Kind != RoadKind.Road || !roads.LeadsBack(id))
            {
                continue;
            }

            IReadOnlyList<Point3> points = roads.PolylineOf(id);
            double length = roads.LengthOf(id);
            double low = ClearanceAt(segment.Start, true), high = length - ClearanceAt(segment.End, false);
            double before = 0;
            for (int i = 1; i < points.Count && low <= high; i++)
            {
                Point3 a = points[i - 1], b = points[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, piece = a.DistanceTo(b);
                double squared = (dx * dx) + (dy * dy);
                double t = squared > 0 ? Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / squared, 0, 1) : 0;
                double along = Math.Clamp(before + (t * piece), Math.Max(low, before), Math.Max(Math.Max(low, before), Math.Min(high, before + piece)));
                before += piece;
                if (along < low || along > high || along > before || piece <= 0)
                {
                    continue;
                }

                Point3 at = Polyline.SampleAt(points, along).Position;
                double distance = Math.Sqrt(Square(at.X - x) + Square(at.Y - y));
                if ((distance < nearest || (best is null && distance <= nearest)) && RoadProfile.LevelAt(land, at) == RoadLevel.Ground)
                {
                    best = new RoadPoint(id, along, (dx * (y - at.Y)) - (dy * (x - at.X)) > 0);
                    nearest = distance;
                }
            }

            double ClearanceAt(NodeId node, bool atStart) => onFoot ? WalkClearance :
                AccessClearance + (Junction.At(roads, node)?.StopDistance(new JunctionArm(id, atStart), AgentOptions.DefaultJunctionRadius) ?? 0);
        }

        // Nothing stands on a railway (decision 0065).
        return best is { } found ? roads.ClearOfTracks(found) : null;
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

    /// <summary>
    /// Whether the strip from the centre line out to <paramref name="width"/> on one side (1 left, -1 right) reaches
    /// inside a box, the wedges on the outside of bends included.
    /// </summary>
    private static bool SideTouchesBox(
        IReadOnlyList<Point3> points, int side, double width, (double West, double South, double East, double North) box)
    {
        if (width <= 0)
        {
            return false;
        }

        double? previous = null; // The direction of the last piece with a length.
        for (int i = 1; i < points.Count; i++)
        {
            Point3 a = points[i - 1], b = points[i];
            if (a.X == b.X && a.Y == b.Y)
            {
                continue;
            }

            double direction = Math.Atan2(b.Y - a.Y, b.X - a.X);
            (double nx, double ny) = Offset(direction);
            if (PolygonTouchesBox([(a.X, a.Y), (b.X, b.Y), (b.X + nx, b.Y + ny), (a.X + nx, a.Y + ny)], box))
            {
                return true;
            }

            // Turning away from this side leaves a gap at the bend, filled with triangles of up to 30 degrees.
            if (previous is { } from && Math.IEEERemainder(direction - from, 2 * Math.PI) is var turn && turn * side < 0)
            {
                int parts = (int)Math.Ceiling(Math.Abs(turn) / (Math.PI / 6));
                for (int part = 0; part < parts; part++)
                {
                    (double px, double py) = Offset(from + (turn * part / parts));
                    (double qx, double qy) = Offset(from + (turn * (part + 1) / parts));
                    if (PolygonTouchesBox([(a.X, a.Y), (a.X + px, a.Y + py), (a.X + qx, a.Y + qy)], box))
                    {
                        return true;
                    }
                }
            }

            previous = direction;
        }

        return false;

        (double X, double Y) Offset(double direction) => (-Math.Sin(direction) * side * width, Math.Cos(direction) * side * width);
    }

    /// <summary>Whether a convex polygon overlaps the inside of a box: no axis separates them.</summary>
    private static bool PolygonTouchesBox(
        ReadOnlySpan<(double X, double Y)> polygon, (double West, double South, double East, double North) box)
    {
        ReadOnlySpan<(double X, double Y)> corners =
            [(box.West, box.South), (box.East, box.South), (box.East, box.North), (box.West, box.North)];
        if (Separates(1, 0, polygon, corners) || Separates(0, 1, polygon, corners))
        {
            return false;
        }

        for (int i = 0; i < polygon.Length; i++)
        {
            (double X, double Y) a = polygon[i], b = polygon[(i + 1) % polygon.Length];
            if ((a.X != b.X || a.Y != b.Y) && Separates(a.Y - b.Y, b.X - a.X, polygon, corners))
            {
                return false;
            }
        }

        return true;

        static bool Separates(double x, double y, ReadOnlySpan<(double X, double Y)> first, ReadOnlySpan<(double X, double Y)> second)
        {
            (double firstMin, double firstMax) = Project(x, y, first);
            (double secondMin, double secondMax) = Project(x, y, second);
            return firstMax <= secondMin || secondMax <= firstMin;
        }

        static (double Min, double Max) Project(double x, double y, ReadOnlySpan<(double X, double Y)> points)
        {
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            foreach ((double px, double py) in points)
            {
                double along = (px * x) + (py * y);
                min = Math.Min(min, along);
                max = Math.Max(max, along);
            }

            return (min, max);
        }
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
