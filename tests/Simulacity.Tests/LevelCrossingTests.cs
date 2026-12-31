using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;
using Simulacity.Renderer.Console;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Level crossings (decision 0065): barriers, and nothing on the tracks when a train goes over.</summary>
public class LevelCrossingTests : InterpreterTest
{
    private const double Road = 400, Rail = 1000;

    public LevelCrossingTests()
        : base(200, 80, technique: new AgentTechnique())
    {
    }

    private TransitSystem Running => Simulation.Transit!;

    private NodeId Node(double x, double y)
    {
        Assert.True(World.Roads.TryFindNode(new Point3(x, y, 0), out RoadNode? node), $"no node at {x},{y}");
        return node.Id;
    }

    // A road with a signalled junction 60 m beyond a level crossing, so that its queue reaches back to the tracks.
    private async Task CrossingAsync(int every, string road = "road 20,400 1980,400") => await RunAllAsync(
        road, $"rail {Rail},30 {Rail},770", "road 1060,200 1060,600", "signals 1060,400",
        "road 960,40 960,200", "road 960,600 960,760",
        $"station North {Rail},680", $"station South {Rail},120", $"line train 1 South North return every={every}");

    [Fact]
    public async Task A_road_crosses_a_railway_on_the_level_without_a_node()
    {
        await RunAllAsync("road 20,400 1980,400", "rail 1000,30 1000,770", "footpath 900,500 1100,500");

        Assert.Equal(2, World.Roads.LevelCrossings.Count);
        Assert.Equal(3, World.Roads.Segments.Count);
        Assert.Contains("Road s1", (await RunAllAsync("crossings")).Output);
    }

    [Theory]
    [InlineData("road 970,30 970,200|rail 940,60 1200,60", "40 m of road")] // Too near the road's end.
    [InlineData("road 20,400 1980,400|rail 900,390 1400,440", "30 degrees")]
    [InlineData("tramway 940,400 1060,400|rail 1000,30 1000,770", "70 m of tram track")]
    [InlineData("rail 1000,30 1000,770|road 940,400 1060,400 tram", "70 m of tram track")]
    [InlineData("rail 1000,30 1000,770|road 20,400 1000,400", "take one over or under")]
    [InlineData("rail 1000,30 1000,770|road 20,400 1980,400|road 1020,200 1020,600", "40 m of road")] // A junction too near.
    public async Task A_level_crossing_that_cannot_be_is_refused(string commands, string why)
    {
        string[] all = commands.Split('|');
        await RunAllAsync(all[..^1]);
        int before = World.Roads.Segments.Count;

        CommandResult result = await _interpreter.ExecuteAsync(all[^1]);

        Assert.False(result.Succeeded, result.Output);
        Assert.Contains(why, result.Output);
        Assert.Equal(before, World.Roads.Segments.Count);
    }

    [Fact]
    public async Task No_stop_or_station_is_on_the_tracks()
    {
        await CrossingAsync(300);

        Assert.Contains("level crossing", (await _interpreter.ExecuteAsync("stop A 1012,397")).Output);
        Assert.Contains("level crossing", (await _interpreter.ExecuteAsync($"station B {Rail},430")).Output);
    }

    [Theory]
    [InlineData(20, "road 20,400 1980,400")]
    [InlineData(60, "road 20,400 1980,400")]
    [InlineData(200, "road 20,400 1980,400 lanes=2")]
    public async Task Nothing_is_on_the_tracks_when_a_train_goes_over_and_neither_side_is_held_for_ever(int every, string road)
    {
        await CrossingAsync(every, road);
        NodeId west = Node(20, Road), east = Node(1980, Road), north = Node(1060, 600), south = Node(1060, 200);
        LevelCrossing crossing = Assert.Single(World.Roads.LevelCrossings);
        var people = new List<Agent>();
        var cars = new List<Agent>();
        int trainPasses = 0, shut = 0, stoodOn = 0;
        var over = new HashSet<int>();
        var walked = new HashSet<Agent>();

        for (int tick = 0; tick < 3000; tick++)
        {
            if (tick < 1800 && tick % 3 == 0)
            {
                (NodeId from, NodeId to) = (tick % 12) switch { 0 => (west, east), 3 => (east, west), 6 => (west, north), _ => (south, west) };
                Agent car = Simulation.AddAgent(tick % 27 == 0 ? AgentKind.Bus : AgentKind.Vehicle, from);
                Simulation.SendAgent(car, to);
                cars.Add(car);
            }

            if (tick < 1800 && tick % 20 == 0)
            {
                bool eastward = tick % 40 == 0;
                SegmentId at = Assert.Single(World.Roads.LevelCrossings).Road;
                var technique = (AgentTechnique)Simulation.Technique;
                Agent person = technique.AddAgent(World, AgentKind.Person, new RoadPoint(at, eastward ? 940 : 1020));
                Assert.True(technique.Send(World, person, new RoadPoint(at, eastward ? 1020 : 940)));
                people.Add(person);
            }

            Simulation.Step();
            if (Simulation.Agents.Count == 0)
            {
                continue;
            }

            if (((AgentTechnique)Simulation.Technique).LevelCrossingStateOf(World.Roads, crossing) != LevelCrossingState.Open)
            {
                shut++;
            }

            bool train = false;
            foreach (Train running in Running.Rail.Trains)
            {
                double[] ys = [.. Enumerable.Range(0, 31).Select(k => running.SampleAt(World.Roads, running.Back + (running.Length * k / 30)).Position.Y)];
                if (ys.Min() < Road + crossing.RailReach - 0.1 && ys.Max() > Road - crossing.RailReach + 0.1)
                {
                    train = true;
                    over.Add(running.Agent.Id.Value);
                }
            }

            trainPasses += train ? 1 : 0;
            foreach (Agent agent in Simulation.Agents.Where(agent => agent.State == AgentState.Travelling && !agent.IsPullingOut))
            {
                if (agent.Kind == AgentKind.Person)
                {
                    bool on = Math.Abs(agent.Position.X - Rail) < 3 && Math.Abs(agent.Position.Y - Road) < 20;
                    Assert.False(on && train, $"tick {tick}: {agent.Id} on foot under a train at {agent.Position}");
                    if (on)
                    {
                        walked.Add(agent);
                    }
                }
                else if (agent.IsVehicle && Math.Abs(agent.Position.Y - Road) < 1)
                {
                    // Its body reaches back from where it is, against the way it faces.
                    double front = agent.Position.X, back = front - (Math.Cos(agent.Heading) * agent.Length);
                    bool on = Math.Min(front, back) < Rail + 3 && Math.Max(front, back) > Rail - 3;
                    Assert.False(on && train, $"tick {tick}: {agent.Id} under a train at {front:0.0} v {agent.Velocity:0.0}");
                    if (on && agent.Velocity < 0.1)
                    {
                        stoodOn++;
                    }
                }
            }
        }

        Assert.True(over.Count >= 3, $"{over.Count} trains went over");
        Assert.True(walked.Count > 20, $"{walked.Count} people");
        Assert.True(shut > 0 && shut < 3000 * 0.9, $"shut {shut} steps");
        Assert.True(stoodOn == 0, $"vehicles stood on the tracks for {stoodOn} steps");
        Assert.DoesNotContain(cars, car => car.GaveUp);
        Assert.All(cars, car => Assert.Equal(AgentState.Arrived, car.State));
        Assert.All(people, person => Assert.Equal(AgentState.Arrived, person.State));
        Assert.All(Running.Rail.Trains, running => Assert.True(running.Standing < 120, $"stood {running.Standing}"));
    }

    [Theory]
    [InlineData("road 20,400 1980,400 tram", 30)]
    [InlineData("road 20,400 1980,400 tram", 120)]
    [InlineData("tramway 20,400 1980,400", 45)]
    public async Task Trams_cross_a_railway_and_never_meet_a_train(string track, int every)
    {
        // A tram stop just west of the crossing, and signals 75 m east of it, so that trams wait close by both sides.
        await RunAllAsync(
            track, $"rail {Rail},30 {Rail},770", "road 1075,200 1075,600", "signals 1075,400",
            "road 960,40 960,200", "road 960,600 960,760",
            $"station North {Rail},680", $"station South {Rail},120", $"line train 1 South North return every={every}",
            "stop West 200,400 both mode=tram", "stop Near 955,400 both mode=tram", "stop East 1800,400 both mode=tram",
            "line tram 2 West Near East return every=45");
        LevelCrossing crossing = Assert.Single(World.Roads.LevelCrossings);
        var trams = new HashSet<Agent>();
        var crossed = new HashSet<Agent>();
        int trainPasses = 0, held = 0;

        for (int tick = 0; tick < 3000; tick++)
        {
            Simulation.Step();
            bool train = Running.Rail.Trains.Any(running =>
            {
                double[] ys = [.. Enumerable.Range(0, 31).Select(k => running.SampleAt(World.Roads, running.Back + (running.Length * k / 30)).Position.Y)];
                return ys.Min() < Road + crossing.RailReach - 0.1 && ys.Max() > Road - crossing.RailReach + 0.1;
            });
            trainPasses += train ? 1 : 0;
            foreach (Agent tram in Running.Vehicles.Where(agent => agent.Kind == AgentKind.Tram))
            {
                trams.Add(tram);
                double front = tram.Position.X, back = front - (Math.Cos(tram.Heading) * tram.Length);
                if (Math.Min(front, back) < Rail + 3 && Math.Max(front, back) > Rail - 3)
                {
                    Assert.False(train, $"tick {tick}: {tram.Id} under a train at {front:0.0}");
                    Assert.False(tram.IsHalted || (tram.Velocity < 0.1 && tram.IsBlocked), $"tick {tick}: {tram.Id} stands on the tracks");
                    crossed.Add(tram);
                }

                held += Math.Abs(front - Rail) < 20 && tram.Velocity < 0.1 && !tram.IsHalted ? 1 : 0;
            }
        }

        Assert.True(trainPasses > 0);
        Assert.True(crossed.Count > 40, $"{crossed.Count} trams crossed");
        Assert.True(held > 0, "no tram waited for a train");
        Assert.DoesNotContain(trams, tram => tram.GaveUp);
        Assert.All(Running.Rail.Trains, running => Assert.True(running.Standing < 120, $"stood {running.Standing}"));
    }

    [Fact]
    public async Task A_tram_stop_is_all_a_trams_length_beyond_the_tracks()
    {
        await RunAllAsync("road 20,400 1980,400 tram", $"rail {Rail},30 {Rail},770");

        Assert.Contains("tram stop", (await _interpreter.ExecuteAsync("stop A 1030,397 mode=tram")).Output);
        await RunAllAsync("stop B 960,400 both mode=tram", "stop C 1045,397 mode=tram");
    }

    // A grid of streets with two railways across it, one of them close to a row of signals, and random trips.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_grid_of_streets_over_two_railways_keeps_moving_and_never_meets_a_train(int seed)
    {
        await RunAllAsync(
            "road 40,100 1960,100", "road 40,300 1960,300", "road 40,500 1960,500", "road 40,700 1960,700",
            "road 100,40 100,760", "road 640,40 640,760", "road 900,40 900,760", "road 1700,40 1700,760",
            "rail 700,20 700,780", "rail 1400,20 1400,780", "signals 640,300", "signals 640,500", "signals 900,300",
            "station A 700,200", "station B 700,600", "station C 1400,200", "station D 1400,600",
            "line train 1 A B return every=45", "line train 2 C D return every=30");
        LevelCrossing[] crossings = [.. World.Roads.LevelCrossings];
        Assert.Equal(8, crossings.Length);
        var random = new Random(seed);
        NodeId[] nodes = [.. World.Roads.Nodes.Where(node => World.Roads.RoadsAt(node.Id).Count > 0).Select(node => node.Id).OrderBy(id => id.Value)];
        var cars = new List<Agent>();
        var passed = new HashSet<(int, int)>();
        for (int tick = 0; tick < 2500; tick++)
        {
            if (tick < 1500 && tick % 3 == 0)
            {
                Agent car = Simulation.AddAgent(random.Next(10) == 0 ? AgentKind.Bus : AgentKind.Vehicle, nodes[random.Next(nodes.Length)]);
                Simulation.SendAgent(car, nodes[random.Next(nodes.Length)]);
                cars.Add(car);
            }

            Simulation.Step();
            for (int k = 0; k < crossings.Length; k++)
            {
                LevelCrossing crossing = crossings[k];
                foreach (Train train in Running.Rail.Trains)
                {
                    bool over = train.Spans(train.Back, train.Front).Any(span => span.Segment == crossing.Rail
                        && Math.Abs((span.Forward ? crossing.RailAlong : World.Roads.LengthOf(span.Segment) - crossing.RailAlong) - ((span.From + span.To) / 2))
                            < ((span.To - span.From) / 2) + crossing.RailReach - 0.1);
                    if (!over)
                    {
                        continue;
                    }

                    passed.Add((k, train.Agent.Id.Value));
                    foreach (Agent agent in Simulation.Agents.Where(agent => agent.IsVehicle && agent.State == AgentState.Travelling && !agent.IsPullingOut))
                    {
                        Point3 back = new(
                            agent.Position.X - (Math.Cos(agent.Heading) * agent.Length), agent.Position.Y - (Math.Sin(agent.Heading) * agent.Length), 0);
                        bool on = Math.Abs(agent.Position.Y - crossing.Position.Y) < 1 && Math.Abs(back.Y - crossing.Position.Y) < 1
                            && Math.Min(back.X, agent.Position.X) < crossing.Position.X + 3
                            && Math.Max(back.X, agent.Position.X) > crossing.Position.X - 3;
                        Assert.False(on, $"tick {tick}: {agent.Id} under {train.Agent.Id} at {agent.Position}, {agent.Velocity} m/s");
                    }
                }
            }
        }

        Assert.True(passed.Count > 100, $"{passed.Count} passes");
        Assert.True(cars.Count(car => car.GaveUp) == 0, $"{cars.Count(car => car.GaveUp)} gave up");
        Assert.True(cars.Count(car => car.State != AgentState.Arrived) == 0, $"{cars.Count(car => car.State != AgentState.Arrived)} of {cars.Count} still out");
        Assert.DoesNotContain(Running.Rail.Trains, train => train.Standing > 120);
    }

    // A barrier is no jam, so those at it and behind them don't count the time towards going another way or giving up.
    [Fact]
    public async Task Waiting_at_a_barrier_is_not_being_jammed()
    {
        await RunAllAsync(
            "road 20,400 1980,400", $"rail {Rail},30 {Rail},770", "road 960,40 960,200", "road 960,600 960,760",
            $"station North {Rail},680", $"station South {Rail},120", "line train 1 South North return every=30");
        NodeId west = Node(20, Road), east = Node(1980, Road);
        LevelCrossing crossing = Assert.Single(World.Roads.LevelCrossings);
        int stood = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            if (tick < 400 && tick % 10 == 0)
            {
                Simulation.SendAgent(Simulation.AddAgent(AgentKind.Vehicle, west), east);
            }

            Simulation.Step();
            bool shut = ((AgentTechnique)Simulation.Technique).LevelCrossingStateOf(World.Roads, crossing) != LevelCrossingState.Open;
            foreach (Agent car in Simulation.Agents.Where(
                agent => agent is { Kind: AgentKind.Vehicle, State: AgentState.Travelling, Velocity: < 0.1, IsPullingOut: false }))
            {
                if (shut && car.Position.X is > 900 and < Rail)
                {
                    stood++;
                    Assert.Equal(0, car.WaitingSeconds);
                }
            }
        }

        Assert.True(stood > 20, $"Vehicles stood at the barriers for only {stood} s.");
    }

    [Fact]
    public async Task The_renderers_are_told_of_the_barriers_and_draw_them()
    {
        await CrossingAsync(200);
        var shown = new List<LevelCrossingStateSnapshot>();
        for (int tick = 0; tick < 120; tick++)
        {
            await RunAllAsync("step");
            SimulationSnapshot snapshot = _publisher.Published[^1];
            LevelCrossingSnapshot crossing = Assert.Single(snapshot.Roads.LevelCrossings);
            if (shown.Count == 0 || shown[^1] != crossing.State)
            {
                shown.Add(crossing.State);
                char symbol = crossing.State == LevelCrossingStateSnapshot.Open ? MapView.LevelCrossingOpen : MapView.LevelCrossingShut;
                Assert.Contains(symbol, string.Concat(MapView.Draw(snapshot, 200, 80)));
                var terrain = new TerrainSurface(snapshot.Land);
                var mesh = new MeshData();
                var frame = new MapFrame(snapshot.Land);
                LevelCrossingShapes.AddDeck(mesh, frame, terrain, crossing);
                foreach ((Position foot, double arm) in LevelCrossingShapes.Posts(crossing, terrain))
                {
                    LevelCrossingShapes.AddBarrier(mesh, frame, foot, arm, LevelCrossingShapes.ArmLength(crossing), 0);
                }

                Assert.False(mesh.IsEmpty);
            }
        }

        Assert.Equal(
            [LevelCrossingStateSnapshot.Open, LevelCrossingStateSnapshot.Warning, LevelCrossingStateSnapshot.Closed, LevelCrossingStateSnapshot.Open],
            shown.Take(4));
    }

    [Fact]
    public async Task Tram_track_is_drawn_on_across_the_crossing()
    {
        await RunAllAsync("road 20,400 1980,400 tram", $"rail {Rail},30 {Rail},770");
        SimulationSnapshot snapshot = _publisher.Published[^1];
        LevelCrossingSnapshot crossing = Assert.Single(snapshot.Roads.LevelCrossings);

        var close = new MapViewport(970, 420, 2.5);
        IReadOnlyList<string> rows = DetailView.Render(snapshot, DetailScene.For(snapshot, null), close, 96, 48).Rows;
        int middle = (int)((Rail - 970) / close.MetresPerColumn);
        Assert.Contains(rows, row => row[middle] == '═');

        var terrain = new TerrainSurface(snapshot.Land);
        var frame = new MapFrame(snapshot.Land);
        MeshData plain = new(), trams = new();
        LevelCrossingShapes.AddDeck(plain, frame, terrain, crossing);
        LevelCrossingShapes.AddDeck(trams, frame, terrain, crossing, tramTrack: true);
        Assert.True(trams.Indices.Count > plain.Indices.Count);
    }
}
