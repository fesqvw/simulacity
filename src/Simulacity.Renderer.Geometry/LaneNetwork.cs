using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A road segment travelled in one direction.</summary>
public readonly record struct Leg(int Segment, bool Forward);

/// <summary>
/// The roads of a snapshot as things travel them: finding the way between two places, and where a lane
/// to the right of the centre line runs. Distances are along the centre line in 3D, as the simulation
/// measures them (<see cref="RoadLocationSnapshot.Distance"/>).
/// </summary>
public sealed class LaneNetwork
{
    /// <summary>The height agents stand at above the ground or deck, which is where road surfaces are drawn.</summary>
    public const double SurfaceLift = 0.1;

    /// <summary>How far onto a bridge or into a tunnel the height changes from the ground's to the road's.</summary>
    private const double RampMetres = 5;

    private sealed record Road(RoadSegmentSnapshot Snapshot, PolylinePath Centre, double[] Distances, List<(double From, double To)> OffGround);

    private readonly Dictionary<int, Road> _roads = [];
    private readonly Dictionary<int, List<Leg>> _leaving = [];
    private readonly Dictionary<int, Position> _nodes = [];
    private readonly Dictionary<(Leg Leg, double Offset), IReadOnlyList<Position>> _lanes = [];
    private readonly TerrainSurface _terrain;

    public LaneNetwork(RoadsSnapshot roads, TerrainSurface terrain)
    {
        ArgumentNullException.ThrowIfNull(roads);
        _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
        foreach (RoadNodeSnapshot node in roads.Nodes)
        {
            _nodes[node.Id] = node.Position;
        }

        foreach (RoadSegmentSnapshot segment in roads.Segments)
        {
            var centre = new PolylinePath(segment.Points);
            var distances = new double[segment.Points.Count];
            for (int i = 1; i < distances.Length; i++)
            {
                distances[i] = distances[i - 1] + new PolylinePath([segment.Points[i - 1], segment.Points[i]]).Length;
            }

            _roads[segment.Id] = new Road(segment, centre, distances, OffGround(segment));
            if (segment.Kind is not (RoadKindSnapshot.Footpath or RoadKindSnapshot.Rail)) // Nothing drives there.
            {
                Add(segment.Start, new Leg(segment.Id, true));
                Add(segment.End, new Leg(segment.Id, false));
            }
        }

        void Add(int node, Leg leg)
        {
            if (!_leaving.TryGetValue(node, out List<Leg>? legs))
            {
                _leaving[node] = legs = [];
            }

            legs.Add(leg);
        }
    }

    public bool Contains(Leg leg) => _roads.ContainsKey(leg.Segment);

    public double Length(Leg leg) => _roads[leg.Segment].Centre.Length;

    /// <summary>How many lanes the road has the way a leg travels it.</summary>
    public int Lanes(Leg leg)
    {
        RoadSegmentSnapshot road = _roads[leg.Segment].Snapshot;
        return Math.Max(1, leg.Forward ? road.LanesForward : road.LanesBackward);
    }

    public int From(Leg leg) => leg.Forward ? _roads[leg.Segment].Snapshot.Start : _roads[leg.Segment].Snapshot.End;

    public int To(Leg leg) => leg.Forward ? _roads[leg.Segment].Snapshot.End : _roads[leg.Segment].Snapshot.Start;

    /// <summary>The legs that leave a node.</summary>
    public IReadOnlyList<Leg> Leaving(int node) => _leaving.TryGetValue(node, out List<Leg>? legs) ? legs : [];

    public Position NodePosition(int node) => _nodes.TryGetValue(node, out Position position) ? position : default;

    /// <summary>
    /// The height something stands at beside the road near a node: on the ground there, or level with the
    /// node if the road is up on a bridge or down in a tunnel.
    /// </summary>
    public double VergeHeight(Position node, double x, double y) =>
        (Math.Abs(node.Z - _terrain.HeightAt(node.X, node.Y)) < 0.5 ? _terrain.HeightAt(x, y) : node.Z) + SurfaceLift;

    /// <summary>The node at a place in plan, if any.</summary>
    public int? NodeAt(Position position)
    {
        foreach ((int id, Position node) in _nodes)
        {
            if (Math.Abs(node.X - position.X) < 0.05 && Math.Abs(node.Y - position.Y) < 0.05 && Math.Abs(node.Z - position.Z) < 0.5)
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>
    /// A point <paramref name="offset"/> metres right of the centre line, a distance along a leg. Distances
    /// off either end carry straight on. The height is the drawn surface's.
    /// </summary>
    public Position LanePoint(Leg leg, double distance, double offset)
    {
        Road road = _roads[leg.Segment];
        double length = road.Centre.Length;
        double clamped = Math.Clamp(distance, 0, length);
        IReadOnlyList<Position> lane = Lane(leg, offset);

        // The piece of the polyline, counted the way of travel.
        double fromStart = leg.Forward ? clamped : length - clamped;
        int i = Array.BinarySearch(road.Distances, fromStart);
        i = Math.Clamp(i < 0 ? ~i - 1 : i, 0, Math.Max(road.Distances.Length - 2, 0));
        double piece = road.Distances[i + 1] - road.Distances[i];
        double t = piece > 0 ? Math.Clamp((fromStart - road.Distances[i]) / piece, 0, 1) : 0;
        Position point = PolylinePath.Lerp(lane[i], lane[i + 1], t); // The lane is in the road's own order.
        if (distance != clamped && piece > 0)
        {
            PathSample end = road.Centre.At(clamped, !leg.Forward);
            double over = distance - clamped;
            point = point with { X = point.X + (Math.Cos(end.Heading) * over), Y = point.Y + (Math.Sin(end.Heading) * over) };
        }

        return point with { Z = Surface(road, fromStart, point) };
    }

    /// <summary>
    /// The shortest way from a place on one leg to a place on another, as the legs travelled, both ends
    /// included. It only turns back where a road ends. Null if there is none within
    /// <paramref name="maxMetres"/>.
    /// </summary>
    public IReadOnlyList<Leg>? Route(Leg from, double fromDistance, Leg to, double toDistance, double maxMetres)
    {
        if (!Contains(from) || !Contains(to))
        {
            return null;
        }

        if (from == to && toDistance >= fromDistance - 0.01)
        {
            return toDistance - fromDistance <= maxMetres ? [from] : null;
        }

        return Search(from, fromDistance, maxMetres, leg => leg == to ? toDistance : null);
    }

    /// <summary>The shortest way from a place on a leg to a node, within <paramref name="maxMetres"/>.</summary>
    public IReadOnlyList<Leg>? RouteToNode(Leg from, double fromDistance, int node, double maxMetres)
    {
        if (!Contains(from))
        {
            return null;
        }

        if (To(from) == node && Length(from) - fromDistance <= maxMetres)
        {
            return [from];
        }

        return Search(from, fromDistance, maxMetres, leg => To(leg) == node ? Length(leg) : null);
    }

    /// <summary>How far along the legs of a route a place on its last leg is, from the start of its first.</summary>
    public double DistanceAlong(IReadOnlyList<Leg> route, double onLast)
    {
        ArgumentNullException.ThrowIfNull(route);
        double total = onLast;
        for (int i = 0; i < route.Count - 1; i++)
        {
            total += Length(route[i]);
        }

        return total;
    }

    // Dijkstra over legs. A target gives how far into a leg the goal is, or null if it isn't on that leg.
    private List<Leg>? Search(Leg from, double fromDistance, double maxMetres, Func<Leg, double?> target)
    {
        var before = new Dictionary<Leg, Leg>();
        var best = new Dictionary<Leg, double>();
        var queue = new PriorityQueue<(Leg Leg, bool Goal), double>();
        Leg last = from;
        Expand(from, Length(from) - fromDistance);
        while (queue.TryDequeue(out (Leg Leg, bool Goal) item, out double cost))
        {
            if (cost > maxMetres)
            {
                break;
            }

            if (item.Goal)
            {
                last = item.Leg;
                var route = new List<Leg> { last };
                while (before.TryGetValue(last, out Leg previous))
                {
                    route.Add(previous);
                    last = previous;
                    if (last == from)
                    {
                        break;
                    }
                }

                route.Reverse();
                return route;
            }

            if (cost <= best[item.Leg])
            {
                Expand(item.Leg, cost + Length(item.Leg));
            }
        }

        return null;

        // Queues the legs after one, whose end is this far from the start of the search.
        void Expand(Leg leg, double atEnd)
        {
            IReadOnlyList<Leg> next = Leaving(To(leg));
            foreach (Leg candidate in next)
            {
                bool back = candidate.Segment == leg.Segment && candidate.Forward != leg.Forward;
                if ((back && next.Count > 1) || (best.TryGetValue(candidate, out double known) && known <= atEnd))
                {
                    continue;
                }

                // The first leg is only come back to, never passed through twice.
                best[candidate] = atEnd;
                if (candidate != from)
                {
                    before[candidate] = leg;
                }

                if (target(candidate) is { } into)
                {
                    queue.Enqueue((candidate, true), atEnd + into);
                }

                if (candidate != from)
                {
                    queue.Enqueue((candidate, false), atEnd);
                }
            }
        }
    }

    private IReadOnlyList<Position> Lane(Leg leg, double offset)
    {
        if (!_lanes.TryGetValue((leg, offset), out IReadOnlyList<Position>? lane))
        {
            // Offset is to the left of the polyline's direction, which is the travel direction only going forward.
            _lanes[(leg, offset)] = lane = Ribbons.Offset(_roads[leg.Segment].Snapshot.Points, leg.Forward ? -offset : offset);
        }

        return lane;
    }

    private double Surface(Road road, double fromStart, Position point)
    {
        double ground = _terrain.HeightAt(point.X, point.Y);
        double weight = 0;
        foreach ((double from, double to) in road.OffGround)
        {
            if (fromStart >= from && fromStart <= to)
            {
                // Full weight at a segment's end, so a bridge that carries over a node stays up.
                double into = Math.Min(
                    from <= 0.01 ? RampMetres : fromStart - from,
                    to >= road.Centre.Length - 0.01 ? RampMetres : to - fromStart);
                weight = Math.Clamp(into / RampMetres, 0, 1);
                break;
            }
        }

        return ground + ((road.Centre.At(fromStart).Position.Z - ground) * weight) + SurfaceLift;
    }

    // The distances from the start over which the road is on a bridge or in a tunnel.
    private static List<(double From, double To)> OffGround(RoadSegmentSnapshot segment)
    {
        var result = new List<(double, double)>();
        double at = 0;
        foreach (RoadStretchSnapshot stretch in segment.Stretches)
        {
            double length = new PolylinePath(stretch.Points).Length;
            if (stretch.Level != RoadLevelKind.Ground)
            {
                result.Add((at, at + length));
            }

            at += length;
        }

        return result;
    }
}
