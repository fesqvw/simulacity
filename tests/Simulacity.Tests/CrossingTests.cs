using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Walking;
using Simulacity.Renderer.Console;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>People and vehicles give way to each other where people cross a road (decision 0049).</summary>
public class CrossingTests : InterpreterTest
{
    private const double Tick = 0.5;
    private readonly AgentTechnique _technique;

    public CrossingTests()
        : this(new AgentTechnique())
    {
    }

    private CrossingTests(AgentTechnique technique)
        : base(60, 60, technique: technique) =>
        _technique = technique;

    private NodeId NodeAt(double x, double y) =>
        World.Roads.Nodes.Single(node => Math.Abs(node.Position.X - x) < 0.01 && Math.Abs(node.Position.Y - y) < 0.01).Id;

    private Agent Send(AgentKind kind, NodeId from, NodeId to)
    {
        Agent agent = _technique.AddAgent(World, kind, from);
        _technique.Send(World, agent, to);
        return agent;
    }

    private static bool IsOnCrossing(Agent agent) => agent is { State: AgentState.Travelling, IsOnCrossing: true }
        && agent.Walk!.Steps[agent.WalkStep].Edge.Kind == WalkEdgeKind.Crossing;

    [Fact]
    public async Task A_crossing_command_splits_the_road_lists_it_and_takes_it_off_again()
    {
        await RunAllAsync("road 0,100 400,100", "crossing 150,100");

        NodeId node = NodeAt(150, 100);
        Assert.Equal(CrossingKind.Zebra, World.Roads.CrossingAt(node)!.Kind);
        Assert.Equal(2, World.Roads.Segments.Count);
        Assert.Contains("zebra crossing", (await RunAllAsync("roads")).Output);

        await RunAllAsync($"crossing {node} signals");
        Assert.Equal(CrossingKind.Signalled, World.Roads.CrossingAt(node)!.Kind);

        await RunAllAsync($"crossing {node} off");
        Assert.Null(World.Roads.CrossingAt(node));
    }

    [Theory]
    [InlineData("crossing 200,200")]
    [InlineData("crossing 3,100")]
    [InlineData("crossing n1")]
    [InlineData("crossing 150,100 puffin")]
    public async Task A_crossing_needs_a_road_that_carries_on(string command)
    {
        await RunAllAsync("road 0,100 400,100");

        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Single(World.Roads.Segments);
    }

    [Fact]
    public async Task A_vehicle_stops_short_of_a_person_on_a_crossing()
    {
        await RunAllAsync("road 0,100 400,100", "footpath 200,90 200,110");
        Agent vehicle = Send(AgentKind.Vehicle, NodeAt(0, 100), NodeAt(400, 100));
        while (vehicle.Position.X < 90)
        {
            _technique.Step(World, Tick);
        }

        // Walking south, they are over the far half first, and in the vehicle's after that.
        Agent person = Send(AgentKind.Person, NodeAt(200, 110), NodeAt(200, 90));
        bool stopped = false;
        for (int i = 0; i < 200; i++)
        {
            _technique.Step(World, Tick);
            if (IsOnCrossing(person))
            {
                Assert.True(vehicle.Position.X < 200 - Crossings.HalfWidth, $"at {vehicle.Position.X}");
                stopped |= vehicle.CurrentSpeed == 0;
            }
        }

        Assert.True(stopped);
        Assert.Equal((AgentState.Arrived, AgentState.Arrived), (vehicle.State, person.State));
        Assert.False(vehicle.GaveUp);
    }

    [Theory]
    [InlineData(90, 120, false)] // Walking away from the vehicle's half: it goes once they are past the middle.
    [InlineData(120, 90, true)] // Walking towards it: it waits until they are over.
    public async Task A_vehicle_waits_only_while_a_person_is_in_or_nearing_its_half(int from, int to, bool towards)
    {
        await RunAllAsync("road 170,100 400,100 lanes=3", "footpath 200,85 200,125");
        NodeId start = NodeAt(200, from < 100 ? 85 : 125), end = NodeAt(200, to < 100 ? 85 : 125);
        Agent person = Send(AgentKind.Person, start, end);
        // Going east, the vehicle keeps to the south half. It sets off once the person is past the middle.
        while (!IsOnCrossing(person) || (from < to ? person.Position.Y < 101 : person.Position.Y > 99))
        {
            _technique.Step(World, Tick);
        }

        Agent vehicle = Send(AgentKind.Vehicle, NodeAt(170, 100), NodeAt(400, 100));
        bool passedThem = false;
        for (int i = 0; i < 400; i++)
        {
            _technique.Step(World, Tick);
            passedThem |= IsOnCrossing(person) && vehicle.Position.X > 200;
        }

        Assert.Equal(!towards, passedThem);
        Assert.Equal((AgentState.Arrived, AgentState.Arrived), (vehicle.State, person.State));
    }

    [Fact]
    public async Task A_person_waits_for_a_vehicle_that_cannot_stop()
    {
        await RunAllAsync("road 0,100 400,100", "footpath 200,95 200,120");
        Agent person = _technique.AddAgent(World, AgentKind.Person, NodeAt(200, 95));
        Agent vehicle = Send(AgentKind.Vehicle, NodeAt(0, 100), NodeAt(400, 100));
        while (vehicle.Position.X < 190)
        {
            _technique.Step(World, Tick);
        }

        _technique.Send(World, person, NodeAt(200, 120));
        _technique.Step(World, Tick);

        Assert.True(person.IsAtKerb);
        for (int i = 0; i < 200; i++)
        {
            _technique.Step(World, Tick);
        }

        Assert.Equal(AgentState.Arrived, person.State);
    }

    [Fact]
    public async Task A_push_button_crossing_turns_red_for_vehicles_before_people_walk()
    {
        await RunAllAsync("road 0,100 400,100", "footpath 200,95 200,120", "crossing 200,100 signals");
        NodeId node = NodeAt(200, 100);
        Agent person = Send(AgentKind.Person, NodeAt(200, 95), NodeAt(200, 120));
        var stages = new List<PushStage> { _technique.PushStageAt(node) };
        for (int i = 0; i < 100; i++)
        {
            _technique.Step(World, Tick);
            if (_technique.PushStageAt(node) != stages[^1])
            {
                stages.Add(_technique.PushStageAt(node));
            }

            if (IsOnCrossing(person))
            {
                Assert.NotEqual(PushStage.Vehicles, _technique.PushStageAt(node));
                Assert.NotEqual(PushStage.Amber, _technique.PushStageAt(node));
            }
        }

        Assert.Equal(AgentState.Arrived, person.State);
        Assert.Equal([PushStage.Vehicles, PushStage.Amber, PushStage.Walk, PushStage.Clear, PushStage.Vehicles], stages);
    }

    [Fact]
    public async Task A_junction_gives_an_arm_a_walk_light_only_outside_its_own_phase()
    {
        await RunAllAsync("road 0,100 200,100", "road 100,0 100,200", "signals 100,100 20");
        NodeId node = NodeAt(100, 100);
        Junction junction = Junction.At(World.Roads, node)!;
        TrafficSignal signal = World.Roads.SignalAt(node)!;

        foreach (JunctionArm arm in junction.Arms)
        {
            int walking = 0;
            for (int second = 0; second < junction.CycleSeconds(signal); second++)
            {
                if (junction.IsWalk(arm, signal, second, out _, out _) == true)
                {
                    walking++;
                    Assert.False(junction.IsGreen(arm, signal, second));
                }
            }

            Assert.Equal(20, walking);
        }
    }

    [Theory]
    [InlineData(100, 6.95)]
    [InlineData(48, 0)]
    public async Task Stop_lines_move_back_behind_the_crossings_only_where_every_road_has_room(int link, double expected)
    {
        // Two crossroads, joined by a road of the given length. 45 m of it must be left to queue on.
        await RunAllAsync(
            "road 100,100 200,100", "road 200,0 200,200", $"road 200,100 {200 + link},100",
            $"road {200 + link},0 {200 + link},200", $"road {200 + link},100 {300 + link},100");

        Junction junction = Junction.At(World.Roads, NodeAt(200, 100))!;

        Assert.All(junction.Arms, arm => Assert.Equal(expected, junction.StopDistance(arm, 0), 6));
    }

    [Fact]
    public async Task The_snapshot_shows_every_crossing_its_light_and_who_waits()
    {
        await RunAllAsync(
            "road 0,100 200,100", "road 100,0 100,200", "footpath 300,95 300,120", "road 200,100 400,100",
            "crossing 300,100 signals");
        Agent person = Send(AgentKind.Person, NodeAt(300, 95), NodeAt(300, 120));
        _technique.Step(World, Tick);

        SimulationSnapshot snapshot = SnapshotBuilder.From(Simulation);
        SimulationSnapshot copy = JsonSerializer.Deserialize<SimulationSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot))!;

        CrossingSnapshot[] junction = [.. copy.Roads.Nodes.Single(n => n.Id == NodeAt(100, 100).Value).Crossings!];
        Assert.Equal(4, junction.Length);
        Assert.All(junction, crossing => Assert.Equal((CrossingKindSnapshot.Zebra, 5.2), (crossing.Kind, Math.Round(crossing.Distance, 6))));

        RoadNodeSnapshot button = copy.Roads.Nodes.Single(n => n.Id == NodeAt(300, 100).Value);
        CrossingSnapshot only = Assert.Single(button.Crossings!);
        Assert.Equal((CrossingKindSnapshot.Signalled, false, 0.0), (only.Kind, only.Walk, only.Distance));
        Assert.Equal(2, button.Signals!.Count);
        Assert.True(person.IsAtKerb);
        Assert.True(Assert.Single(copy.Agents).OnWalk!.IsWaiting);

        // The console marks each, and the 3D renderer places and draws each.
        MapPicture picture = MapView.Render(copy, new MapViewport(0, 200, 5), 180, 40);
        string map = string.Join('\n', picture.Rows);
        Assert.Equal(4, map.Count(c => c == MapView.ZebraCrossing));
        Assert.Contains(MapView.WaitCrossing, map);

        var layout = new RoadLayout(copy.Roads);
        IReadOnlyList<CrossingPlacement> placed = CrossingMarks.Place(layout, copy.Roads);
        Assert.Equal(5, placed.Count);
        TerrainSurface terrain = new TerrainSurface(copy.Land);
        foreach (CrossingPlacement crossing in placed)
        {
            var mesh = new MeshData();
            CrossingMarks.Add(mesh, new MapFrame(copy.Land), terrain, crossing);
            Assert.False(mesh.IsEmpty);
            Assert.All(CrossingMarks.Posts(crossing, terrain), post =>
                Assert.True(Math.Abs(post.X - crossing.Centre.X) > crossing.LeftWidth || Math.Abs(post.Y - crossing.Centre.Y) > crossing.LeftWidth));
        }
    }

    [Theory]
    [InlineData(70, 1)]
    [InlineData(25, 1)]
    [InlineData(70, 3)]
    public void No_vehicle_drives_on_to_a_crossing_with_a_person_in_its_half_and_everyone_gets_through(int pitch, int lanes)
    {
        int entries = 0, vehiclesLeft = 0, gaveUp = 0, trips = 0;
        var totals = new object();
        Seeds.Run(Enumerable.Range(0, 25), seed =>
        {
            // This seed's share of the totals, added to them at the end.
            int driven = 0, sent = 0;
            var random = new Random(seed);
            var world = new World(new LandGrid(100, 100, 10));
            NodeId[] nodes = JunctionFuzzTests.RandomRoads(world, random, pitch, lanes);
            var technique = new AgentTechnique();
            var vehicles = new List<Agent>();
            var people = new List<Agent>();
            for (int i = 0; i < 120; i++)
            {
                Agent agent = technique.AddAgent(world, i < 60 ? AgentKind.Vehicle : AgentKind.Person, nodes[random.Next(nodes.Length)]);
                (i < 60 ? vehicles : people).Add(agent);
            }

            for (int tick = 0; tick < 8000 && (tick < 300 || vehicles.Any(v => v.State == AgentState.Travelling)); tick++)
            {
                if (tick < 300)
                {
                    foreach (Agent agent in vehicles.Concat(people).Where(a => a.State != AgentState.Travelling && random.Next(5) == 0))
                    {
                        technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                        sent += agent.Kind == AgentKind.Vehicle && agent.State == AgentState.Travelling ? 1 : 0;
                    }
                }

                var before = vehicles.Where(v => v.State == AgentState.Travelling)
                    .Select(v => (Agent: v, v.Route!, v.StepIndex, v.DistanceOnStep)).ToList();
                technique.Step(world, Tick * 2);

                // Who is on the crossing of which road at which node; segment 0 for both roads of a node.
                var occupied = new List<((NodeId, int), Agent)>();
                foreach (Agent person in people.Where(IsOnCrossing))
                {
                    WalkEdge edge = person.Walk!.Steps[person.WalkStep].Edge;
                    NodeId node = edge.Crossing!.Value;
                    occupied.Add(((node, Crossings.AtJunction(world.Roads, node).Count > 0 ? edge.Segment.Value : 0), person));
                }

                foreach (var (agent, route, index, distance) in before)
                {
                    foreach ((int step, double at, NodeId node, int segment) in Places(world.Roads, route, index))
                    {
                        double near = at - Crossings.HalfWidth;
                        bool was = step > index || distance < near;
                        bool isNow = agent.Route == route
                            && (agent.StepIndex > step || (agent.StepIndex == step && agent.DistanceOnStep > near));
                        if (was && isNow)
                        {
                            driven++;
                            Assert.False(
                                occupied.Any(on => on.Item1 == (node, segment) && IsInTheWay(world.Roads, on.Item2, route.Steps[step])),
                                $"seed {seed} tick {tick}: {agent.Id} at {node}");
                        }
                    }
                }
            }

            lock (totals)
            {
                entries += driven;
                trips += sent;
                vehiclesLeft += vehicles.Count(v => v.State == AgentState.Travelling);
                gaveUp += vehicles.Count(v => v.GaveUp);
            }
        });

        Assert.True(entries > 1000, $"{entries} crossings driven over");
        Assert.Equal(0, vehiclesLeft);
        Assert.True(gaveUp < trips / 100, $"{gaveUp} of {trips} trips given up");
    }

    // Whether a person on a crossing is on the side of the road a vehicle keeps to, or has yet to get to it.
    private static bool IsInTheWay(RoadNetwork roads, Agent person, RouteStep vehicle)
    {
        IReadOnlyList<Point3> road = roads.PolylineOf(vehicle.Segment);
        (double along, _) = Polyline.Nearest(road, person.Position, reverse: !vehicle.Forward);
        PolylineSample sample = Polyline.SampleAt(road, along, reverse: !vehicle.Forward);
        double Right(Point3 at) => (Math.Sin(sample.Heading) * (at.X - sample.Position.X))
            - (Math.Cos(sample.Heading) * (at.Y - sample.Position.Y));

        WalkStep step = person.Walk!.Steps[person.WalkStep];
        return Right(step.SampleAt(step.Length).Position) > 0 || Right(person.Position) > -0.4;
    }

    // The crossings a vehicle is coming to: the step of its route, and how far along it the middle of each is.
    private static IEnumerable<(int Step, double At, NodeId Node, int Segment)> Places(RoadNetwork roads, Route route, int from)
    {
        for (int i = from; i < Math.Min(from + 2, route.Steps.Count); i++)
        {
            RouteStep step = route.Steps[i];
            foreach (bool leaving in new[] { true, false })
            {
                NodeId node = leaving ? step.From : step.To;
                IReadOnlyDictionary<JunctionArm, double> arms = Crossings.AtJunction(roads, node);
                var arm = new JunctionArm(step.Segment, (roads.GetSegment(step.Segment).Start == step.From) == leaving);
                if (arms.TryGetValue(arm, out double c) && c < step.Length)
                {
                    yield return (i, leaving ? c : step.Length - c, node, step.Segment.Value);
                }
                else if (!leaving && arms.Count == 0 && Crossings.BetweenJunctions(roads, node))
                {
                    yield return (i, step.Length, node, 0);
                }
            }
        }
    }
}
