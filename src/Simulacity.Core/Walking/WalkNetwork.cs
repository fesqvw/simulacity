using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Walking;

/// <summary>
/// Where people can walk, worked out from the roads (decision 0049): the pavement along each side, the corners where
/// those of neighbouring roads meet, crossings over the roads of junctions and where footpaths meet a road, ways round
/// dead ends, and footpaths. It doesn't change: build another when the roads do.
/// </summary>
public sealed class WalkNetwork
{
    /// <summary>The farthest a corner is put from its road node.</summary>
    private const double MaxCorner = 40;

    // Roads this near to carrying straight on, or to lying on each other, have no corner to work out.
    private const double Parallel = 0.15;

    private const double BearingDistance = 5;
    private const double BucketSize = 50;

    private readonly List<WalkNode> _nodes = [];
    private readonly List<WalkEdge> _edges = [];
    private readonly List<List<WalkEdge>> _edgesAt = [];
    private readonly Dictionary<NodeId, List<WalkNode>> _atRoadNode = [];
    private readonly Dictionary<SegmentId, List<WalkEdge>> _ofSegment = [];
    private readonly Dictionary<(int, int), List<WalkEdge>> _buckets = [];

    private WalkNetwork()
    {
    }

    /// <summary>The walk nodes; a node's ID is its index.</summary>
    public IReadOnlyList<WalkNode> Nodes => _nodes;

    /// <summary>The walk edges; an edge's ID is its index.</summary>
    public IReadOnlyList<WalkEdge> Edges => _edges;

    /// <summary>The edges that start or end at a walk node.</summary>
    public IReadOnlyList<WalkEdge> EdgesAt(int node) => _edgesAt[node];

    /// <summary>The walk nodes at a road node that lead somewhere, in ID order.</summary>
    public IEnumerable<WalkNode> NodesAt(NodeId road) =>
        _atRoadNode.TryGetValue(road, out List<WalkNode>? nodes) ? nodes.Where(node => _edgesAt[node.Id].Count > 0) : [];

    /// <summary>
    /// The place on the pavement or footpath nearest to a position, no farther than <paramref name="maxDistance"/>
    /// metres, or null if there is none. Crossings are left out: nobody waits in the road.
    /// </summary>
    public WalkPosition? Nearest(Point3 position, double maxDistance = double.PositiveInfinity)
    {
        IEnumerable<WalkEdge> candidates = _edges;
        if (maxDistance < BucketSize * 4)
        {
            var near = new SortedDictionary<int, WalkEdge>();
            for (int i = Bucket(position.X - maxDistance); i <= Bucket(position.X + maxDistance); i++)
            {
                for (int j = Bucket(position.Y - maxDistance); j <= Bucket(position.Y + maxDistance); j++)
                {
                    foreach (WalkEdge edge in _buckets.GetValueOrDefault((i, j)) ?? [])
                    {
                        near[edge.Id] = edge;
                    }
                }
            }

            candidates = near.Values;
        }

        return Best(candidates.Where(edge => edge.Kind != WalkEdgeKind.Crossing), position, maxDistance);
    }

    /// <summary>
    /// The place beside a point along a road: on the pavement of the side it is on, else on the other side, or on the
    /// footpath itself. Null if the segment has neither.
    /// </summary>
    public WalkPosition? Beside(RoadNetwork roads, RoadPoint point)
    {
        ArgumentNullException.ThrowIfNull(roads);
        if (!_ofSegment.TryGetValue(point.Segment, out List<WalkEdge>? edges) || !roads.ContainsSegment(point.Segment))
        {
            return null;
        }

        WalkSide wanted = point.OnLeft == false ? WalkSide.Right : WalkSide.Left;
        IEnumerable<WalkEdge> along = edges.Where(edge => edge.Kind is WalkEdgeKind.Pavement or WalkEdgeKind.Footpath);
        IEnumerable<WalkEdge> mine = along.Where(edge => edge.Side == wanted || edge.Side == WalkSide.Centre);
        return Best(mine.Any() ? mine : along, point.PositionIn(roads), double.PositiveInfinity);
    }

    private static WalkPosition? Best(IEnumerable<WalkEdge> edges, Point3 position, double maxDistance)
    {
        WalkPosition? best = null;
        double nearest = maxDistance * maxDistance;
        foreach (WalkEdge edge in edges)
        {
            (double along, double squared) = Polyline.Nearest(edge.Path, position, reverse: false);
            if (squared < nearest || (best is null && squared <= nearest))
            {
                best = new WalkPosition(edge, along);
                nearest = squared;
            }
        }

        return best;
    }

    private static int Bucket(double v) => (int)Math.Floor(v / BucketSize);

    /// <summary>Works out where people can walk on some roads.</summary>
    public static WalkNetwork Build(RoadNetwork roads)
    {
        ArgumentNullException.ThrowIfNull(roads);
        var network = new WalkNetwork();

        // The walk nodes the pavements of each road end stop at, left and right as seen going out from the node.
        var roadEnds = new Dictionary<(SegmentId, bool AtStart), (WalkNode Left, WalkNode Right)>();
        var pathEnds = new Dictionary<(SegmentId, bool AtStart), WalkNode>();
        foreach (RoadNode node in roads.Nodes.OrderBy(node => node.Id.Value))
        {
            network.AddNodeParts(roads, node, roadEnds, pathEnds);
        }

        foreach (RoadSegment segment in roads.Segments.OrderBy(segment => segment.Id.Value))
        {
            if (segment.Kind == RoadKind.Rail)
            {
                continue; // Nobody walks along the line.
            }

            IReadOnlyList<Point3> points = roads.PolylineOf(segment.Id);
            if (segment.Kind == RoadKind.Footpath)
            {
                network.AddFootpath(segment, points, pathEnds[(segment.Id, true)], pathEnds[(segment.Id, false)]);
                continue;
            }

            (WalkNode startLeft, WalkNode startRight) = roadEnds[(segment.Id, true)];
            (WalkNode endLeft, WalkNode endRight) = roadEnds[(segment.Id, false)];
            if ((segment.Pavements & Pavements.Left) != 0)
            {
                // Going out from the end node, the segment's left is on the right.
                network.AddPavement(segment, points, Offset(segment.LanesBackward), WalkSide.Left, startLeft, endRight);
            }

            if ((segment.Pavements & Pavements.Right) != 0)
            {
                network.AddPavement(segment, points, -Offset(segment.LanesForward), WalkSide.Right, startRight, endLeft);
            }
        }

        return network;
    }

    private static double Offset(int lanes) => Crossings.PavementOffset(lanes);

    private sealed record Arm(
        RoadSegment Segment, bool AtStart, IReadOnlyList<Point3> Outward, double Length, double Bearing, double Left, double Right);

    private void AddNodeParts(
        RoadNetwork roads, RoadNode node,
        Dictionary<(SegmentId, bool), (WalkNode, WalkNode)> roadEnds, Dictionary<(SegmentId, bool), WalkNode> pathEnds)
    {
        var arms = new List<Arm>();
        var paths = new List<(RoadSegment Segment, bool AtStart, double Bearing)>();
        foreach (SegmentId id in roads.SegmentsAt(node.Id).Distinct().OrderBy(id => id.Value))
        {
            RoadSegment segment = roads.GetSegment(id);
            if (segment.Kind == RoadKind.Rail)
            {
                continue;
            }

            bool atStart = segment.Start == node.Id;
            IReadOnlyList<Point3> points = roads.PolylineOf(id);
            IReadOnlyList<Point3> outward = atStart ? points : [.. points.Reverse()];
            double length = roads.LengthOf(id);
            Point3 to = Polyline.PointAt(outward, Math.Min(BearingDistance, length));
            double bearing = Math.Atan2(to.Y - node.Position.Y, to.X - node.Position.X);
            if (segment.Kind == RoadKind.Footpath)
            {
                paths.Add((segment, atStart, bearing));
                continue;
            }

            // Traffic keeps to the right, so the lanes into the node are left of the way out.
            int lanesIn = atStart ? segment.LanesBackward : segment.LanesForward;
            int lanesOut = atStart ? segment.LanesForward : segment.LanesBackward;
            arms.Add(new Arm(segment, atStart, outward, length, bearing, Offset(lanesIn), Offset(lanesOut)));
        }

        arms.Sort(static (a, b) =>
        {
            int byBearing = a.Bearing.CompareTo(b.Bearing);
            return byBearing != 0 ? byBearing : a.Segment.Id.Value.CompareTo(b.Segment.Id.Value);
        });

        int m = arms.Count;
        if (m == 0)
        {
            if (paths.Count > 0)
            {
                WalkNode only = AddNode(node.Position, node.Id);
                foreach (var path in paths)
                {
                    pathEnds[(path.Segment.Id, path.AtStart)] = only;
                }
            }

            return;
        }

        if (m == 1)
        {
            // Round the end of the road, by way of a point behind it where a footpath may join.
            Arm arm = arms[0];
            WalkNode left = AddNode(Beside(node.Position, arm.Bearing, 0, arm.Left), node.Id);
            WalkNode right = AddNode(Beside(node.Position, arm.Bearing, 0, -arm.Right), node.Id);
            WalkNode apex = AddNode(Beside(node.Position, arm.Bearing, -Math.Max(arm.Left, arm.Right), 0), node.Id);
            AddEdge(left, apex, WalkEdgeKind.Corner, [left.Position, apex.Position], arm.Segment.Id, WalkSide.Centre);
            AddEdge(apex, right, WalkEdgeKind.Corner, [apex.Position, right.Position], arm.Segment.Id, WalkSide.Centre);
            roadEnds[(arm.Segment.Id, arm.AtStart)] = (left, right);
            foreach (var path in paths)
            {
                pathEnds[(path.Segment.Id, path.AtStart)] = apex;
            }

            return;
        }

        // Corner i is between arm i, on its left, and the next one round, on its right.
        var corners = new WalkNode[m];
        for (int i = 0; i < m; i++)
        {
            corners[i] = AddNode(Corner(node.Position, arms[i], arms[(i + 1) % m]), node.Id);
        }

        for (int i = 0; i < m; i++)
        {
            roadEnds[(arms[i].Segment.Id, arms[i].AtStart)] = (corners[i], corners[(i + m - 1) % m]);
        }

        foreach (var path in paths)
        {
            // The corner of the sector it lies in: that of the last arm before it, counter-clockwise.
            int before = arms.FindLastIndex(arm => arm.Bearing <= path.Bearing);
            pathEnds[(path.Segment.Id, path.AtStart)] = corners[before < 0 ? m - 1 : before];
        }

        if (m == 2)
        {
            // Two roads that carry on into each other are crossed only where a footpath meets them or one is marked.
            if (Crossings.BetweenJunctions(roads, node.Id))
            {
                AddEdge(corners[1], corners[0], WalkEdgeKind.Crossing, [corners[1].Position, corners[0].Position],
                    arms[0].Segment.Id, WalkSide.Centre, node.Id);
            }

            return;
        }

        IReadOnlyDictionary<JunctionArm, double> places = Crossings.AtJunction(roads, node.Id);
        for (int i = 0; i < m; i++)
        {
            Arm arm = arms[i];
            double at = places[new JunctionArm(arm.Segment.Id, arm.AtStart)];
            PolylineSample on = Polyline.SampleAt(arm.Outward, at);
            WalkNode from = corners[(i + m - 1) % m], to = corners[i];
            AddEdge(from, to, WalkEdgeKind.Crossing,
                [from.Position, Beside(on.Position, on.Heading, 0, -arm.Right), Beside(on.Position, on.Heading, 0, arm.Left), to.Position],
                arm.Segment.Id, WalkSide.Centre, node.Id);
        }
    }

    // A point some way along a heading from another and some way to its left.
    private static Point3 Beside(Point3 from, double heading, double along, double left) =>
        new(from.X + (Math.Cos(heading) * along) - (Math.Sin(heading) * left),
            from.Y + (Math.Sin(heading) * along) + (Math.Cos(heading) * left),
            from.Z);

    // Where the middles of the pavements facing each other between two arms meet.
    private static Point3 Corner(Point3 node, Arm first, Arm next)
    {
        double turn = next.Bearing - first.Bearing;
        turn = turn <= 0 ? turn + (2 * Math.PI) : turn;
        Point3 a = Beside(node, first.Bearing, 0, first.Left), b = Beside(node, next.Bearing, 0, -next.Right);
        if (Math.Abs(turn - Math.PI) < Parallel)
        {
            return new Point3((a.X + b.X) / 2, (a.Y + b.Y) / 2, node.Z);
        }

        if (turn < Parallel || turn > (2 * Math.PI) - Parallel)
        {
            double between = first.Bearing + (turn / 2);
            double far = turn < Math.PI ? MaxCorner : Math.Max(first.Left, next.Right);
            return Beside(node, between, far, 0);
        }

        // Along the first arm from a, and along the next from b, to where they cross.
        double ux = Math.Cos(first.Bearing), uy = Math.Sin(first.Bearing);
        double vx = Math.Cos(next.Bearing), vy = Math.Sin(next.Bearing);
        double along = (((b.X - a.X) * vy) - ((b.Y - a.Y) * vx)) / ((ux * vy) - (uy * vx));
        var meet = new Point3(a.X + (ux * along), a.Y + (uy * along), node.Z);
        double reach = turn < Math.PI ? MaxCorner : 2 * Math.Max(first.Left, next.Right);
        double distance = Math.Sqrt(((meet.X - node.X) * (meet.X - node.X)) + ((meet.Y - node.Y) * (meet.Y - node.Y)));
        return distance <= reach
            ? meet
            : new Point3(node.X + ((meet.X - node.X) * reach / distance), node.Y + ((meet.Y - node.Y) * reach / distance), node.Z);
    }

    private void AddPavement(
        RoadSegment segment, IReadOnlyList<Point3> points, double left, WalkSide side, WalkNode from, WalkNode to)
    {
        IReadOnlyList<Point3> line = Aside(points, left);
        AddEdge(from, to, WalkEdgeKind.Pavement, Between(line, from.Position, to.Position), segment.Id, side);
    }

    private void AddFootpath(RoadSegment segment, IReadOnlyList<Point3> points, WalkNode from, WalkNode to) =>
        AddEdge(from, to, WalkEdgeKind.Footpath, Between(points, from.Position, to.Position), segment.Id, WalkSide.Centre);

    // A line from one place to another by way of the part of a line between where they are nearest to it.
    private static List<Point3> Between(IReadOnlyList<Point3> line, Point3 from, Point3 to)
    {
        double start = Polyline.Nearest(line, from, reverse: false).Along;
        double end = Polyline.Nearest(line, to, reverse: false).Along;
        var path = new List<Point3> { from };
        if (end - start > RoadNetwork.SnapDistance)
        {
            Add(Polyline.PointAt(line, start));
            double along = 0;
            for (int i = 1; i < line.Count - 1; i++)
            {
                along += line[i - 1].DistanceTo(line[i]);
                if (along > start && along < end)
                {
                    Add(line[i]);
                }
            }

            Add(Polyline.PointAt(line, end));
        }

        Add(to);
        if (path.Count == 1)
        {
            path.Add(to);
        }

        return path;

        void Add(Point3 point)
        {
            if (point.DistanceTo(path[^1]) > RoadNetwork.SnapDistance)
            {
                path.Add(point);
            }
        }
    }

    // A line some metres to the left of another, mitred at its bends.
    private static List<Point3> Aside(IReadOnlyList<Point3> points, double left)
    {
        var headings = new double[points.Count - 1];
        for (int i = 0; i < headings.Length; i++)
        {
            headings[i] = Math.Atan2(points[i + 1].Y - points[i].Y, points[i + 1].X - points[i].X);
        }

        var line = new List<Point3>(points.Count);
        for (int i = 0; i < points.Count; i++)
        {
            double before = headings[Math.Max(i - 1, 0)], after = headings[Math.Min(i, headings.Length - 1)];
            double turn = Math.IEEERemainder(after - before, 2 * Math.PI);
            double stretch = 1 / Math.Max(Math.Cos(turn / 2), 0.5);
            line.Add(Beside(points[i], before + (turn / 2), 0, left * stretch));
        }

        return line;
    }

    private WalkNode AddNode(Point3 position, NodeId road)
    {
        var node = new WalkNode(_nodes.Count, position, road);
        _nodes.Add(node);
        _edgesAt.Add([]);
        if (!_atRoadNode.TryGetValue(road, out List<WalkNode>? list))
        {
            _atRoadNode[road] = list = [];
        }

        list.Add(node);
        return node;
    }

    private void AddEdge(
        WalkNode from, WalkNode to, WalkEdgeKind kind, List<Point3> path, SegmentId segment, WalkSide side, NodeId? crossing = null)
    {
        // Corners that coincide leave a crossing with the same point twice.
        for (int i = path.Count - 1; i > 0 && path.Count > 2; i--)
        {
            if (path[i].DistanceTo(path[i - 1]) <= RoadNetwork.SnapDistance)
            {
                path.RemoveAt(i == path.Count - 1 ? i - 1 : i);
            }
        }

        var edge = new WalkEdge(_edges.Count, from.Id, to.Id, kind, path.AsReadOnly(), Polyline.Length(path), segment, side, crossing);
        _edges.Add(edge);
        _edgesAt[from.Id].Add(edge);
        if (to.Id != from.Id)
        {
            _edgesAt[to.Id].Add(edge);
        }

        if (!_ofSegment.TryGetValue(segment, out List<WalkEdge>? list))
        {
            _ofSegment[segment] = list = [];
        }

        list.Add(edge);
        var buckets = new HashSet<(int, int)>();
        for (int i = 1; i < path.Count; i++)
        {
            Point3 a = path[i - 1], b = path[i];
            for (int x = Bucket(Math.Min(a.X, b.X)); x <= Bucket(Math.Max(a.X, b.X)); x++)
            {
                for (int y = Bucket(Math.Min(a.Y, b.Y)); y <= Bucket(Math.Max(a.Y, b.Y)); y++)
                {
                    buckets.Add((x, y));
                }
            }
        }

        foreach ((int, int) key in buckets)
        {
            if (!_buckets.TryGetValue(key, out List<WalkEdge>? there))
            {
                _buckets[key] = there = [];
            }

            there.Add(edge);
        }
    }
}
