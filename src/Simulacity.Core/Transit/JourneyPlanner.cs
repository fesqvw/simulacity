using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Walking;

namespace Simulacity.Core.Transit;

/// <summary>A ride on one vehicle, from one stop of a line's pattern to a later one.</summary>
/// <param name="Line">The line.</param>
/// <param name="Pattern">Which of its ways.</param>
/// <param name="From">The place in the pattern to board at.</param>
/// <param name="To">The place in the pattern to get off at.</param>
public readonly record struct Ride(LineId Line, int Pattern, int From, int To);

/// <summary>A way by bus: the rides in order, with a walk to the first, between them and from the last.</summary>
/// <param name="Rides">The rides; at least one.</param>
/// <param name="Cost">What it counts as, in seconds, with walking and waiting weighted (decision 0050).</param>
public sealed record Journey(IReadOnlyList<Ride> Rides, double Cost);

/// <summary>
/// Finds the cheapest way over walking, boarding and riding (decision 0050), at free-flow times. It is
/// deterministic: the same city gives the same journey.
/// </summary>
public sealed class JourneyPlanner
{
    /// <summary>What a second of walking counts as.</summary>
    public const double WalkWeight = 1.2;

    /// <summary>What a second of waiting counts as.</summary>
    public const double WaitWeight = 1.5;

    /// <summary>What each change of bus counts as, in seconds.</summary>
    public const double ChangeSeconds = 60;

    /// <summary>What a stretch between two stops counts as on top of the driving, weighted: the stop at its end.</summary>
    public const double StopSeconds = 8;

    /// <summary>The farthest walk to a stop, between stops or from one, in metres.</summary>
    public const double MaxStopWalk = 500;

    private const double RideWeight = 1.2;

    // How much farther a metre of height counts as on the stairs of a station.
    private const double StairsWeight = 3;

    /// <summary>How far the way between a station's platform and the pavement counts as, in metres.</summary>
    internal static double StairsMetres(Point3 from, Point3 to) =>
        Math.Sqrt(((to.X - from.X) * (to.X - from.X)) + ((to.Y - from.Y) * (to.Y - from.Y)))
        + (StairsWeight * Math.Abs(to.Z - from.Z));

    private readonly World _world;
    private readonly AgentTechnique _technique;
    private Graph? _graph;

    internal JourneyPlanner(World world, AgentTechnique technique)
    {
        _world = world;
        _technique = technique;
    }

    /// <summary>
    /// The journey by bus from where a person is to a node or a point, or <see langword="null"/> if walking all the
    /// way is no dearer or no line helps.
    /// </summary>
    public Journey? Plan(Agent person, NodeId? node, RoadPoint? point, IReadOnlySet<LineId> excluded)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(excluded);
        if (_world.Transit.Lines.Count == 0 || person.Speed <= 0)
        {
            return null;
        }

        RoadNetwork roads = _world.Roads;
        WalkPosition? from = _technique.PlaceOfWalker(roads, person);
        if (Cheapest(from, person.Node, node, point, person.Speed, excluded) is not { } journey)
        {
            return null;
        }

        double walk = WalkCost(from, person.Node, node, point, person.Speed);
        return journey.Cost < walk ? journey : null;
    }

    /// <summary>
    /// The cheapest journey by bus between two places beside roads, whether or not walking is cheaper, or
    /// <see langword="null"/> if no line helps.
    /// </summary>
    public Journey? Between(RoadPoint from, RoadPoint to, double walkSpeed)
    {
        if (_world.Transit.Lines.Count == 0 || walkSpeed <= 0)
        {
            return null;
        }

        RoadNetwork roads = _world.Roads;
        return _technique.WalkFor(roads).Beside(roads, from) is { } start
            ? Cheapest(start, null, null, to, walkSpeed, new HashSet<LineId>())
            : null;
    }

    private Journey? Cheapest(
        WalkPosition? from, NodeId? fromNode, NodeId? toNode, RoadPoint? toPoint, double speed, IReadOnlySet<LineId> excluded) =>
        Search(GraphNow(), from, fromNode, toNode, toPoint, speed, excluded, ride: true) is { } found
            ? new Journey(found.Rides, found.Cost)
            : null;

    private double WalkCost(WalkPosition? from, NodeId? fromNode, NodeId? toNode, RoadPoint? toPoint, double speed) =>
        Search(GraphNow(), from, fromNode, toNode, toPoint, speed, new HashSet<LineId>(), ride: false) is { } found
            ? found.Cost
            : double.PositiveInfinity;

    private Graph GraphNow()
    {
        RoadNetwork roads = _world.Roads;
        WalkNetwork walk = _technique.WalkFor(roads);
        if (_graph is null || _graph.Walk != walk || _graph.TransitVersion != _world.TransitVersion
            || _graph.LandVersion != _world.LandVersion)
        {
            _graph = new Graph(_world, walk);
        }

        return _graph;
    }

    // Dijkstra over places (walk nodes, stops and being aboard), each with and without a ride behind it.
    private static (List<Ride> Rides, double Cost)? Search(
        Graph graph, WalkPosition? from, NodeId? fromNode, NodeId? toNode, RoadPoint? toPoint, double speed,
        IReadOnlySet<LineId> excluded, bool ride)
    {
        WalkNetwork walk = graph.Walk;

        // The way into the destination from the places near it, as metres.
        var ends = new Dictionary<int, double>();
        WalkPosition? goal = null;
        if (toPoint is { } point)
        {
            if (walk.Beside(graph.Roads, point) is not { } beside)
            {
                return null;
            }

            goal = beside;
            foreach ((int vertex, double at) in graph.On(beside.Edge))
            {
                ends[vertex] = Math.Abs(at - beside.Distance);
            }
        }
        else if (toNode is { } node)
        {
            foreach (WalkNode corner in walk.NodesAt(node))
            {
                ends[corner.Id] = 0;
            }
        }

        const int End = -1;
        var cost = new Dictionary<(int Vertex, bool Ridden), double>();
        var walked = new Dictionary<(int, bool), double>();
        var came = new Dictionary<(int, bool), (int, bool)>();
        var done = new HashSet<(int, bool)>();
        var queue = new PriorityQueue<(int Vertex, bool Ridden), (double, int, bool)>();

        void Offer((int, bool) next, double total, double metres, (int, bool)? previous)
        {
            if (!done.Contains(next) && (!cost.TryGetValue(next, out double known) || total < known - 1e-9))
            {
                cost[next] = total;
                walked[next] = metres;
                if (previous is { } before)
                {
                    came[next] = before;
                }

                queue.Enqueue(next, (total, next.Item1, next.Item2));
            }
        }

        double Seconds(double metres) => metres / speed * WalkWeight;

        if (from is { } start)
        {
            foreach ((int vertex, double at) in graph.On(start.Edge))
            {
                double metres = Math.Abs(at - start.Distance);
                Offer((vertex, false), Seconds(metres), metres, null);
            }

            if (goal is { } same && same.Edge.Id == start.Edge.Id)
            {
                double metres = Math.Abs(same.Distance - start.Distance);
                Offer((End, false), Seconds(metres), metres, null);
            }
        }
        else if (fromNode is { } at)
        {
            foreach (WalkNode corner in walk.NodesAt(at))
            {
                Offer((corner.Id, false), 0, 0, null);
            }
        }

        while (queue.TryDequeue(out (int Vertex, bool Ridden) current, out (double Cost, int, bool) key))
        {
            if (!done.Add(current))
            {
                continue;
            }

            if (current.Vertex == End)
            {
                if (current.Ridden == ride)
                {
                    break;
                }

                continue;
            }

            double here = key.Cost, gone = walked[current];
            if (ends.TryGetValue(current.Vertex, out double last) && (!current.Ridden || gone + last <= MaxStopWalk))
            {
                Offer((End, current.Ridden), here + Seconds(last), gone + last, current);
            }

            if (graph.Aboard(current.Vertex) is { } aboard)
            {
                // A stop that can't be walked to, for want of a pavement or a way into its station, lets nobody off.
                if (aboard.Index > 0 && graph.VertexOf(aboard.Stop) is { } platform)
                {
                    Offer((platform, true), here, 0, current);
                }

                if (aboard.Onward is { } onward)
                {
                    Offer((current.Vertex + 1, true), here + (onward * RideWeight) + StopSeconds, 0, current);
                }

                continue;
            }

            foreach ((int next, double metres) in graph.Walks(current.Vertex))
            {
                // The walk to the first stop is limited as those between stops are.
                if (!ride || gone + metres <= MaxStopWalk)
                {
                    Offer((next, current.Ridden), here + Seconds(metres), gone + metres, current);
                }
            }

            if (ride)
            {
                foreach ((int next, LineId line, double interval) in graph.Boardings(current.Vertex))
                {
                    if (!excluded.Contains(line))
                    {
                        double wait = (interval / 2 * WaitWeight) + (current.Ridden ? ChangeSeconds : 0);
                        Offer((next, true), here + wait, 0, current);
                    }
                }
            }
        }

        if (!cost.TryGetValue((End, ride), out double best) || !done.Contains((End, ride)))
        {
            return null;
        }

        // Back along the way, the stretches aboard are the rides.
        var rides = new List<Ride>();
        Onboard? off = null;
        for ((int, bool) at = (End, ride); came.TryGetValue(at, out (int, bool) before); at = before)
        {
            Onboard? aboard = before.Item1 == End ? null : graph.Aboard(before.Item1);
            if (aboard is { } on)
            {
                off ??= on;
                if (came.TryGetValue(before, out (int, bool) earlier) && graph.Aboard(earlier.Item1) is null)
                {
                    rides.Add(new Ride(on.Line, on.Pattern, on.Index, off.Value.Index));
                    off = null;
                }
            }
        }

        rides.Reverse();
        return ride && rides.Count == 0 ? null : (rides, best);
    }

    private readonly record struct Onboard(LineId Line, int Pattern, int Index, StopId Stop, double? Onward);

    // The walk graph with the stops on its edges, and a place for being aboard at each stop of each pattern.
    private sealed class Graph
    {
        private readonly Dictionary<int, List<(int, double)>> _walks = [];
        private readonly Dictionary<int, List<(int Vertex, double At)>> _on = [];
        private readonly Dictionary<StopId, int> _stops = [];
        private readonly Dictionary<int, List<(int, LineId, double)>> _boardings = [];
        private readonly List<Onboard> _aboard = [];
        private readonly int _firstAboard;

        public Graph(World world, WalkNetwork walk)
        {
            Walk = walk;
            Roads = world.Roads;
            TransitVersion = world.TransitVersion;
            LandVersion = world.LandVersion;

            var onEdge = new Dictionary<int, List<(int Vertex, double At)>>();
            int vertex = walk.Nodes.Count;
            foreach (Stop stop in world.Transit.Stops)
            {
                // A station is reached by stairs from a place on the pavement, which is a place of its own.
                bool station = World.IsStation(stop.Mode);
                RoadPoint? way = station ? world.EntranceOf(stop) : stop.At;
                if (way is not { } point || walk.Beside(Roads, point) is not { } beside)
                {
                    continue;
                }

                if (station)
                {
                    double stairs = StairsMetres(point.PositionIn(Roads), world.PlatformOf(stop));
                    _stops[stop.Id] = vertex + 1;
                    Link(vertex, vertex + 1, stairs);
                    Link(vertex + 1, vertex, stairs);
                }
                else
                {
                    _stops[stop.Id] = vertex;
                }

                if (!onEdge.TryGetValue(beside.Edge.Id, out var list))
                {
                    onEdge[beside.Edge.Id] = list = [];
                }

                list.Add((vertex, beside.Distance));
                vertex += station ? 2 : 1;
            }

            foreach (WalkEdge edge in walk.Edges)
            {
                List<(int Vertex, double At)> points = [(edge.From, 0), (edge.To, edge.Length)];
                points.AddRange(onEdge.GetValueOrDefault(edge.Id) ?? []);
                _on[edge.Id] = points;
                double penalty = WalkRouter.Penalty(Roads, edge);
                List<(int Vertex, double At)> sorted = [.. points.OrderBy(p => p.At).ThenBy(p => p.Vertex)];
                for (int i = 1; i < sorted.Count; i++)
                {
                    double metres = sorted[i].At - sorted[i - 1].At + penalty;
                    Link(sorted[i - 1].Vertex, sorted[i].Vertex, metres);
                    Link(sorted[i].Vertex, sorted[i - 1].Vertex, metres);
                }
            }

            _firstAboard = vertex;
            foreach (Line line in world.Transit.Lines)
            {
                LineCheck check = world.Transit.Check(line);
                if (check.Suspended is not null)
                {
                    continue;
                }

                for (int pattern = 0; pattern < line.Patterns.Count; pattern++)
                {
                    IReadOnlyList<StopId> stops = line.Patterns[pattern];
                    for (int i = 0; i < stops.Count; i++, vertex++)
                    {
                        bool onward = i + 1 < stops.Count;
                        _aboard.Add(new Onboard(line.Id, pattern, i, stops[i], onward ? check.Legs[pattern][i].Seconds : null));
                        if (onward && _stops.TryGetValue(stops[i], out int platform))
                        {
                            if (!_boardings.TryGetValue(platform, out var list))
                            {
                                _boardings[platform] = list = [];
                            }

                            list.Add((vertex, line.Id, line.IntervalSeconds));
                        }
                    }
                }
            }

            void Link(int a, int b, double metres)
            {
                if (!_walks.TryGetValue(a, out var list))
                {
                    _walks[a] = list = [];
                }

                list.Add((b, metres));
            }
        }

        public WalkNetwork Walk { get; }

        public RoadNetwork Roads { get; }

        public long TransitVersion { get; }

        public long LandVersion { get; }

        /// <summary>The places on a walk edge: its ends and the stops beside it, each with how far along it is.</summary>
        public IReadOnlyList<(int Vertex, double At)> On(WalkEdge edge) => _on[edge.Id];

        public IReadOnlyList<(int Next, double Metres)> Walks(int vertex) => _walks.GetValueOrDefault(vertex) ?? [];

        public IReadOnlyList<(int Next, LineId Line, double Interval)> Boardings(int vertex) =>
            _boardings.GetValueOrDefault(vertex) ?? [];

        public int? VertexOf(StopId stop) => _stops.TryGetValue(stop, out int vertex) ? vertex : null;

        public Onboard? Aboard(int vertex) => vertex >= _firstAboard ? _aboard[vertex - _firstAboard] : null;
    }
}
