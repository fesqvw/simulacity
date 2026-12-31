using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// Random networks of one to three lanes, limits, signals with left-turn stages and offsets, and traffic: no two
/// vehicles whose paths cross are ever in a junction in the same step, and every trip ends (decisions 0031, 0038
/// and 0039).
/// </summary>
public class JunctionFuzzTests(ITestOutputHelper output)
{
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    // The wide grid, and a tight one where signalled junctions have short links and blocks are rings (decision 0034).
    [Theory]
    [InlineData(70, 1)]
    [InlineData(25, 1)]
    [InlineData(70, 2)]
    [InlineData(70, 3)]
    [InlineData(25, 3)]
    public void Crossing_vehicles_never_share_a_junction_and_every_trip_ends(int pitch, int lanes) =>
        Run(pitch, lanes, fast: false);

    // Vehicles that can do 130 km/h, on limits up to that (decision 0044).
    [Theory]
    [InlineData(150, 2)]
    [InlineData(25, 2)]
    public void The_same_holds_at_high_speeds(int pitch, int lanes) => Run(pitch, lanes, fast: true);

    // With one vehicle in five a bus, which is in a junction for longer (decision 0050).
    [Theory]
    [InlineData(70, 1)]
    [InlineData(25, 1)]
    [InlineData(70, 3)]
    [InlineData(25, 3)]
    public void The_same_holds_with_buses_among_the_cars(int pitch, int lanes) => Run(pitch, lanes, fast: false, buses: true);

    // With track in every road and one vehicle in five a tram, 30 m long and slow to stop.
    [Theory]
    [InlineData(70, 1)]
    [InlineData(150, 1)]
    [InlineData(70, 3)]
    public void The_same_holds_with_trams_among_the_cars(int pitch, int lanes) => Run(pitch, lanes, fast: false, trams: true);

    private void Run(int pitch, int lanes, bool fast, bool buses = false, bool trams = false)
    {
        int gaveUp = 0, trips = 0, visits = 0, shared = 0;
        var totals = new object();
        Seeds.Run(Enumerable.Range(0, fast ? 30 : 60), seed =>
        {
            // This seed's share of the totals, added to them at the end.
            int lost = 0, sent = 0, passed = 0, met = 0;
            var random = new Random(seed);
            var world = new World(new LandGrid(100, 100, 10));
            NodeId[] nodes = RandomRoads(world, random, pitch, lanes);
            if (fast)
            {
                foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
                {
                    world.Roads.SetSpeedLimit(segment.Id, random.Next(4) == 0 ? null : 14 + (random.NextDouble() * 24));
                }
            }

            if (trams)
            {
                foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
                {
                    world.SetTram(segment.Id, true);
                }
            }

            var technique = new AgentTechnique();
            var vehicles = new List<Agent>();
            for (int i = 0; i < 80; i++)
            {
                double? speed = fast ? null : 2 + (random.NextDouble() * 18);
                AgentKind kind = i % 5 != 0 ? AgentKind.Vehicle : buses ? AgentKind.Bus : trams ? AgentKind.Tram : AgentKind.Vehicle;
                Agent agent = technique.AddAgent(world, kind, nodes[random.Next(nodes.Length)], speed);
                technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                sent += agent.State == AgentState.Travelling ? 1 : 0;
                vehicles.Add(agent);
            }

            var lanesTaken = new Dictionary<(Agent, Route, int), int>(); // Which lane, on each step of a route.
            for (int tick = 0; tick < 4000 && vehicles.Any(v => v.State == AgentState.Travelling); tick++)
            {
                double dt = seed % 3 == 0 ? 0.5 : 1;
                var before = vehicles.Where(v => v.State == AgentState.Travelling)
                    .Select(v => (Agent: v, v.Route!, v.StepIndex, v.DistanceOnStep)).ToList();

                technique.Step(world, dt);

                var inJunction = new Dictionary<NodeId, List<(Agent Agent, End? In, End? Out)>>();
                foreach (var (agent, route, index, distance) in before)
                {
                    double moved = agent.CurrentSpeed * dt;
                    for (int i = 0; i < agent.Planned.Count; i++)
                    {
                        lanesTaken[(agent, route, agent.PlannedFrom + i)] = agent.Planned[i];
                    }

                    End? InLane(int i, (SegmentId, bool)? arm) => arm is var (segment, atStart) ? (segment, atStart, lanesTaken[(agent, route, i)]) : null;

                    double behind = Radius + (agent.Length - AgentOptions.DefaultVehicleLength); // Its back follows it out.
                    foreach (var (node, step, at, fromArm, toArm) in Passes(world.Roads, route, index, distance, behind))
                    {
                        bool settingOff = index == 0 && distance == 0 && moved == 0;
                        if (!settingOff && 0 < at + behind - 1e-5 && moved > at - Radius + 1e-5)
                        {
                            if (!inJunction.TryGetValue(node, out var list))
                            {
                                inJunction[node] = list = [];
                            }

                            // A junction far off may not have had its lanes chosen, but this one is being passed.
                            End? from = InLane(step, fromArm), to = InLane(step + 1, toArm);
                            passed++;
                            foreach (var other in list)
                            {
                                met++;
                                Assert.False(
                                    Cross(world.Roads, node, (from, to), (other.In, other.Out)),
                                    $"seed {seed} tick {tick}: {agent.Id} and {other.Agent.Id} cross at {node}");
                            }

                            list.Add((agent, from, to));
                        }
                    }
                }

                // Send a few of those that have arrived off again for a while, to keep the traffic up.
                if (tick < 200)
                {
                    foreach (Agent agent in vehicles.Where(v => v.State != AgentState.Travelling && random.Next(5) == 0))
                    {
                        lost += agent.GaveUp ? 1 : 0;
                        technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                        sent += agent.State == AgentState.Travelling ? 1 : 0;
                    }
                }
            }

            lost += vehicles.Count(v => v.GaveUp);
            Assert.True(vehicles.All(v => v.State != AgentState.Travelling), $"seed {seed}: still travelling");
            lock (totals)
            {
                gaveUp += lost;
                trips += sent;
                visits += passed;
                shared += met;
            }
        });

        output.WriteLine($"{trips} trips, {gaveUp} given up, {visits} junction visits, {shared} pairs sharing");

        // The test would be pointless without traffic at junctions, or if giving up were how it got through.
        Assert.True(visits > (fast ? 3000 : 10000) && shared > (fast ? 150 : 500), $"{visits} visits, {shared} shared");
        Assert.True(gaveUp < trips / 100, $"{gaveUp} of {trips} trips given up");
    }

    // A jittered grid of nodes joined to some neighbours, with diagonals that cross, stubs a few metres long,
    // speed limits and signals.
    internal static NodeId[] RandomRoads(World world, Random random, int pitch = 70, int lanes = 1)
    {
        const int size = 5;
        var grid = new NodeId[size, size];
        for (int i = 0; i < size; i++)
        {
            for (int j = 0; j < size; j++)
            {
                int jitter = pitch * 3 / 14;
                grid[i, j] = world.Roads.AddNode(new Point3(
                    100 + (i * pitch) + random.Next(-jitter, jitter + 1), 100 + (j * pitch) + random.Next(-jitter, jitter + 1), 0)).Id;
            }
        }

        void TryRoad(NodeId from, NodeId to)
        {
            try
            {
                world.AddRoad(from, to);
            }
            catch (ArgumentException)
            {
            }
        }

        for (int i = 0; i < size; i++)
        {
            for (int j = 0; j < size; j++)
            {
                if (i + 1 < size && random.Next(8) != 0)
                {
                    TryRoad(grid[i, j], grid[i + 1, j]);
                }

                if (j + 1 < size && random.Next(8) != 0)
                {
                    TryRoad(grid[i, j], grid[i, j + 1]);
                }

                if (i + 1 < size && j + 1 < size && random.Next(5) == 0)
                {
                    TryRoad(grid[i, j], grid[i + 1, j + 1]);
                }

                if (random.Next(6) == 0)
                {
                    Point3 at = world.Roads.GetNode(grid[i, j]).Position;
                    TryRoad(grid[i, j], world.Roads.AddNode(new Point3(at.X + random.Next(2, 12), at.Y - random.Next(2, 12), 0)).Id);
                }
            }
        }

        foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
        {
            if (random.Next(3) == 0)
            {
                world.Roads.SetSpeedLimit(segment.Id, 3 + (random.NextDouble() * 20));
            }
        }

        // Drawn only when asked for, so that one lane gives the same roads as ever.
        if (lanes > 1)
        {
            foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
            {
                world.Roads.SetLanes(segment.Id, 1 + random.Next(lanes), 1 + random.Next(lanes));
            }
        }

        NodeId[] nodes = [.. world.Roads.Nodes.Select(n => n.Id).Where(n => world.Roads.SegmentsAt(n).Count > 0).OrderBy(n => n.Value)];
        foreach (NodeId node in nodes)
        {
            if (world.Roads.SegmentsAt(node).Count >= 3 && random.Next(4) == 0)
            {
                world.Roads.SetSignal(node, new TrafficSignal(5 + random.Next(20)));
                if (lanes > 1)
                {
                    double green = world.Roads.SignalAt(node)!.GreenSeconds;
                    double left = random.Next(2) == 0 ? 0 : 3 + random.Next(18);
                    world.Roads.SetSignal(node, new TrafficSignal(green, left, random.Next(60)));
                }
            }
        }

        // Some arrows painted by hand, that needn't suit the roads.
        if (lanes > 1)
        {
            foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
            {
                var arm = new JunctionArm(segment.Id, AtStart: random.Next(2) == 0);
                if (random.Next(8) == 0)
                {
                    world.Roads.SetTurnArrows(
                        arm, [.. Enumerable.Range(0, world.Roads.LanesInto(arm)).Select(_ => (TurnArrows)(1 + random.Next(7)))]);
                }
            }
        }

        return nodes;
    }

    // Every junction on a route from the step a vehicle was on: the step that ends at it (-1 for one it sets off
    // from), how far ahead of the vehicle it is, and the arms it uses.
    private static IEnumerable<(NodeId Node, int Step, double At, (SegmentId, bool)? In, (SegmentId, bool)? Out)> Passes(
        RoadNetwork roads, Route route, int index, double distance, double behind)
    {
        bool Junction(NodeId node) => roads.SegmentsAt(node).Count >= 3;

        if (index == 0 && distance < behind && Junction(route.Steps[0].From))
        {
            yield return (route.Steps[0].From, -1, -distance, null, (route.Steps[0].Segment, route.Steps[0].Forward));
        }

        double at = -distance;
        for (int i = 0; i < route.Steps.Count; i++)
        {
            RouteStep step = route.Steps[i];
            if (i < index)
            {
                continue;
            }

            at += step.Length;
            if (Junction(step.To))
            {
                (SegmentId, bool)? next = i + 1 < route.Steps.Count ? (route.Steps[i + 1].Segment, route.Steps[i + 1].Forward) : null;
                yield return (step.To, i, at, (step.Segment, !step.Forward), next);
            }
        }

        // The junctions it has just left.
        double past = distance;
        for (int i = index; i > 0 && past < behind; i--)
        {
            if (Junction(route.Steps[i].From))
            {
                RouteStep last = route.Steps[i - 1];
                yield return (
                    route.Steps[i].From, i - 1, -past, (last.Segment, !last.Forward),
                    (route.Steps[i].Segment, route.Steps[i].Forward));
            }

            past += route.Steps[i - 1].Length;
        }
    }

    // Whether two paths through a node meet, worked out from where the lanes are: traffic keeps to the right, so
    // round the node each arm has its ways out just clockwise of it and its ways in just the other side, lane 0 of
    // each nearest the arm's middle.
    private static bool Cross(RoadNetwork roads, NodeId node, (End? In, End? Out) a, (End? In, End? Out) b)
    {
        if (a.In == b.In)
        {
            return false; // The same lane of the same arm, or both setting off.
        }

        bool sameArm = a.In is { } x && b.In is { } y && (x.Segment, x.AtStart) == (y.Segment, y.AtStart);
        if (a.In is null || a.Out is null || b.In is null || b.Out is null)
        {
            return !sameArm;
        }

        static bool SameArm(End p, End q) => (p.Segment, p.AtStart) == (q.Segment, q.AtStart);

        if (a.Out == b.Out || (!sameArm && (SameArm(a.In.Value, a.Out.Value) || SameArm(b.In.Value, b.Out.Value))))
        {
            return true;
        }

        (double X, double Y) Point(End arm, double side)
        {
            IReadOnlyList<Point3> points = roads.PolylineOf(arm.Segment);
            Point3 from = roads.GetNode(node).Position, to = arm.AtStart ? points[1] : points[^2];
            double angle = Math.Atan2(to.Y - from.Y, to.X - from.X) + (side * (arm.Lane + 1));
            return (Math.Cos(angle), Math.Sin(angle));
        }

        var p = Point(a.In.Value, 0.0002);
        var q = Point(a.Out.Value, -0.0002);
        var r = Point(b.In.Value, 0.0002);
        var s = Point(b.Out.Value, -0.0002);
        static double Side((double X, double Y) from, (double X, double Y) to, (double X, double Y) point) =>
            ((to.X - from.X) * (point.Y - from.Y)) - ((to.Y - from.Y) * (point.X - from.X));
        return Side(p, q, r) * Side(p, q, s) < 0 && Side(r, s, p) * Side(r, s, q) < 0;
    }

    // A lane of an arm.
    private readonly record struct End(SegmentId Segment, bool AtStart, int Lane)
    {
        public static implicit operator End((SegmentId Segment, bool AtStart, int Lane) end) => new(end.Segment, end.AtStart, end.Lane);
    }
}
