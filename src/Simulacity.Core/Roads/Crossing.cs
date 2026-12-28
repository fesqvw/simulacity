using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>What kind of marked crossing a node has (decision 0049).</summary>
public enum CrossingKind
{
    /// <summary>Stripes: people have priority over vehicles that can still stop.</summary>
    Zebra,

    /// <summary>A push-button light, away from a junction. Junctions are lit by their own signals.</summary>
    Signalled,
}

/// <summary>A marked crossing on a node, set with <see cref="RoadNetwork.SetCrossing"/> (decision 0049).</summary>
/// <param name="Kind">Whether it has lights.</param>
public sealed record Crossing(CrossingKind Kind);

/// <summary>Where people cross the roads at a node, and where vehicles stop for them (decision 0049).</summary>
public static class Crossings
{
    /// <summary>Half the width of a crossing along the road, in metres.</summary>
    public const double HalfWidth = 1.5;

    /// <summary>How far before the middle of a crossing a vehicle that waits for it stops, in metres.</summary>
    public const double StopBefore = 1.75;

    // The least a crossing over a road at a junction is from its node.
    private const double LeastDistance = 2;

    // How far the middle of a pavement is beyond the outer edge of the lanes, in metres.
    private const double PavementBeyondLanes = 1.95;

    private const double BearingDistance = 5;

    /// <summary>How far the middle of the pavement beside some lanes is from the middle of the road, in metres.</summary>
    public static double PavementOffset(int lanes) => (lanes * RoadSegment.LaneWidth) + PavementBeyondLanes;

    /// <summary>
    /// How far from the node the middle of the crossing over each road arm of a junction is, in metres: square with
    /// the farther of the pavements of the roads either side, and at most halfway along the road. Empty unless the
    /// node is a junction.
    /// </summary>
    public static IReadOnlyDictionary<JunctionArm, double> AtJunction(RoadNetwork roads, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(roads);
        var result = new Dictionary<JunctionArm, double>();
        if (!roads.ContainsNode(node) || roads.RoadsAt(node).Count < Junction.MinArms)
        {
            return result;
        }

        Point3 from = roads.GetNode(node).Position;
        var arms = new List<(JunctionArm Arm, double Bearing, double Left, double Right, double Length)>();
        foreach (SegmentId id in roads.RoadsAt(node).Distinct().OrderBy(id => id.Value))
        {
            RoadSegment segment = roads.GetSegment(id);
            bool atStart = segment.Start == node;
            double length = roads.LengthOf(id);
            Point3 to = Polyline.SampleAt(roads.PolylineOf(id), Math.Min(BearingDistance, length), reverse: !atStart).Position;

            // Traffic keeps to the right, so the lanes into the node are left of the way out.
            arms.Add((new JunctionArm(id, atStart), Math.Atan2(to.Y - from.Y, to.X - from.X),
                PavementOffset(atStart ? segment.LanesBackward : segment.LanesForward),
                PavementOffset(atStart ? segment.LanesForward : segment.LanesBackward), length));
        }

        arms.Sort(static (a, b) =>
        {
            int byBearing = a.Bearing.CompareTo(b.Bearing);
            return byBearing != 0 ? byBearing : a.Arm.Segment.Value.CompareTo(b.Arm.Segment.Value);
        });

        int m = arms.Count;
        for (int i = 0; i < m; i++)
        {
            double at = Math.Max(LeastDistance, Math.Max(arms[(i + m - 1) % m].Left, arms[(i + 1) % m].Right));
            result[arms[i].Arm] = Math.Min(at, arms[i].Length / 2);
        }

        return result;
    }

    /// <summary>Whether people can get to a node on foot: a road there has a pavement, or a footpath meets it.</summary>
    public static bool HasFootway(RoadNetwork roads, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(roads);
        foreach (SegmentId id in roads.SegmentsAt(node))
        {
            RoadSegment segment = roads.GetSegment(id);
            if (segment.Kind == RoadKind.Footpath || segment.Pavements != Pavements.None)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a node where one or two roads meet has a crossing: it is marked, or a footpath meets two roads there.
    /// </summary>
    public static bool BetweenJunctions(RoadNetwork roads, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(roads);
        if (!roads.ContainsNode(node))
        {
            return false;
        }

        int arms = roads.RoadsAt(node).Count;
        return arms == 2 && (roads.CrossingAt(node) is not null || roads.SegmentsAt(node).Count > arms);
    }
}
