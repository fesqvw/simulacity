using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Routing;

/// <summary>
/// Finds the best routes over the road graph and the nodes nearest to a position (decisions 0017 and 0022).
/// Roads are two-way unless one has no lanes one way, which only people on foot then take (decision 0067), and cost
/// their length along their shape, or the time it takes to drive it. It uses only the public API of
/// <see cref="RoadNetwork"/> and keeps nothing between calls.
/// </summary>
public static class Router
{
    /// <summary>
    /// Lengths closer than this, in metres, count as equal when breaking ties between routes. It
    /// absorbs floating-point rounding when the same total is summed in a different order.
    /// </summary>
    private const double TieTolerance = 1e-9;

    /// <summary>
    /// The shortest route between two nodes by length (Dijkstra), or <see langword="null"/> if there
    /// is none: the nodes aren't connected, or one doesn't exist. Going from a node to itself gives a
    /// route with no steps.
    /// </summary>
    /// <remarks>
    /// The result is deterministic. Nodes are settled in order of (distance, node ID). Among equally
    /// long ways into a node, the one arriving from the lowest node ID wins, then the lowest
    /// segment ID (this also picks between parallel segments).
    /// </remarks>
    public static Route? FindRoute(RoadNetwork roads, NodeId from, NodeId to) =>
        FindRoute(roads, from, to, RouteCost.Length);

    /// <summary>
    /// The cheapest route between two nodes (Dijkstra) by the given cost: the shortest, or the quickest
    /// for a free-flow speed with segments' speed limits applied (decision 0022). The result is
    /// <see langword="null"/> if there is none: the nodes aren't connected, or one doesn't exist.
    /// </summary>
    /// <remarks>
    /// The tie-breaking is the same as for <see cref="FindRoute(RoadNetwork, NodeId, NodeId)"/>, on the
    /// cost: costs within 1e-9 are equal, and then the lowest previous node ID wins, then the lowest
    /// segment ID. With <see cref="RouteCost.Length"/> this is exactly that method. With
    /// <see cref="RouteCost.TravelTime"/> each step records its time in <see cref="RouteStep.Seconds"/>.
    /// </remarks>
    public static Route? FindRoute(RoadNetwork roads, NodeId from, NodeId to, RouteCost cost) =>
        FindRoute(roads, from, to, cost, avoid: null);

    /// <summary>As the public method, but never using the segment <paramref name="avoid"/> (decision 0028).</summary>
    internal static Route? FindRoute(RoadNetwork roads, NodeId from, NodeId to, RouteCost cost, SegmentId? avoid)
    {
        ArgumentNullException.ThrowIfNull(roads);

        if (!roads.ContainsNode(from) || !roads.ContainsNode(to))
        {
            return null;
        }

        var distance = new Dictionary<NodeId, double> { [from] = 0 };
        var arrival = new Dictionary<NodeId, (NodeId Previous, SegmentId Segment, double Length, double Cost)>();
        var settled = new HashSet<NodeId>();
        var queue = new PriorityQueue<NodeId, (double Distance, int Node)>();
        queue.Enqueue(from, (0, from.Value));

        while (queue.TryDequeue(out NodeId current, out _))
        {
            if (!settled.Add(current))
            {
                continue;
            }

            if (current == to)
            {
                break;
            }

            foreach (SegmentId segmentId in roads.RoadsAt(current))
            {
                RoadSegment segment = roads.GetSegment(segmentId);
                NodeId next = segment.Start == current ? segment.End : segment.Start;
                if (settled.Contains(next) || segmentId == avoid || (segment.Access & cost.Mode) == 0
                    || !cost.MayGo(segment, forward: segment.Start == current))
                {
                    continue;
                }

                double length = roads.LengthOf(segmentId);
                double edge = cost.Of(length, segment.SpeedLimit) + cost.DelayOn(segment, forward: segment.Start == current);
                double candidate = distance[current] + edge;
                bool improves;
                if (!distance.TryGetValue(next, out double known) || candidate < known - TieTolerance)
                {
                    improves = true;
                }
                else
                {
                    var existing = arrival[next];
                    improves = Math.Abs(candidate - known) <= TieTolerance
                        && (current.Value < existing.Previous.Value
                            || (current == existing.Previous && segmentId.Value < existing.Segment.Value));
                }

                if (improves)
                {
                    double best = distance.TryGetValue(next, out known) ? Math.Min(known, candidate) : candidate;
                    distance[next] = best;
                    arrival[next] = (current, segmentId, length, edge);
                    queue.Enqueue(next, (best, next.Value));
                }
            }
        }

        if (!settled.Contains(to))
        {
            return null;
        }

        var steps = new List<RouteStep>();
        for (NodeId at = to; at != from;)
        {
            var (previous, segment, length, edge) = arrival[at];
            steps.Add(new RouteStep(
                segment, previous, at, length, roads.GetSegment(segment).Start == previous, cost.IsTravelTime ? edge : null));
            at = previous;
        }

        steps.Reverse();
        return new Route(from, steps);
    }

    /// <summary>
    /// The node nearest to a position in plan (x and y, ignoring height) and no further than
    /// <paramref name="maxDistance"/> metres away, or <see langword="null"/> if there is none. The
    /// node with the lowest ID wins a tie. The search goes outwards through the node grid (decision 0016).
    /// </summary>
    public static NodeId? FindNearestNode(RoadNetwork roads, Point3 position, double maxDistance = double.PositiveInfinity) =>
        FindNearest(roads, position, maxDistance, TravelModes.None);

    // A stranded vehicle mustn't be put at a node that only footpaths reach.
    internal static NodeId? FindNearestRoadNode(RoadNetwork roads, Point3 position, TravelModes mode = TravelModes.Car) =>
        FindNearest(roads, position, double.PositiveInfinity, mode);

    private static NodeId? FindNearest(RoadNetwork roads, Point3 position, double maxDistance, TravelModes vehicles)
    {
        ArgumentNullException.ThrowIfNull(roads);
        if (double.IsNaN(maxDistance) || maxDistance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDistance), "The maximum distance must be zero or more.");
        }

        NodeId? best = null;
        double bestSquared = double.PositiveInfinity;
        double limitSquared = maxDistance * maxDistance;
        roads.VisitNodesOutwards(position.X, position.Y, maxDistance, node =>
        {
            double dx = node.Position.X - position.X, dy = node.Position.Y - position.Y;
            double squared = (dx * dx) + (dy * dy);
            if (squared <= limitSquared && (squared < bestSquared || (squared == bestSquared && node.Id.Value < best?.Value))
                && (vehicles == TravelModes.None || roads.IsForVehicles(node.Id, vehicles)))
            {
                best = node.Id;
                bestSquared = squared;
            }

            return Math.Min(maxDistance, Math.Sqrt(bestSquared));
        });

        return best;
    }
}
