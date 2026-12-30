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

/// <summary>Trains (decision 0051): railway, stations reached on foot, lines, and trains that never meet.</summary>
public class TrainTests : InterpreterTest
{
    public TrainTests()
        : base(200, 80, technique: new AgentTechnique())
    {
    }

    private TransitSystem Running => Simulation.Transit!;

    // A street with a railway beside it, and a station towards each end.
    private async Task LineAsync(string options = "every=200") => await RunAllAsync(
        "road 20,100 1980,100", "rail 20,140 1980,140", "station West 200,140", "station East 1600,140",
        $"line train 1 West East return {options}");

    private RoadSegment RailAt(double x, double y)
    {
        Assert.True(World.Roads.TryFindRoadNear(new Point3(x, y, 0), 1, out RoadSegment? rail, out _, TravelModes.Train));
        return rail;
    }

    [Theory]
    [InlineData("tramway 100,110 100,300", "70 m of tram track")]
    [InlineData("road 20,140 20,300", "take one over or under")] // From the end of the railway.
    [InlineData("road 100,110 100,300", "40 m of road")] // Ending just short of it.
    public async Task Some_things_cannot_meet_a_railway_on_the_level(string command, string why)
    {
        await RunAllAsync("rail 20,140 420,140");
        int before = World.Roads.Segments.Count;

        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded, result.Output);
        Assert.Contains(why, result.Output);
        Assert.Equal(before, World.Roads.Segments.Count);
    }

    [Fact]
    public async Task A_railway_is_crossed_at_another_height_and_is_only_for_trains()
    {
        await RunAllAsync("rail 20,140 420,140", "road 220,40 220,240 220,110,7 220,170,7");
        RoadSegment rail = RailAt(100, 140);

        Assert.Equal((RoadKind.Rail, TravelModes.Train, Pavements.None), (rail.Kind, rail.Access, rail.Pavements));
        Assert.Null(Router.FindRoute(World.Roads, rail.Start, rail.End));
        Assert.Contains("rail", (await RunAllAsync("roads")).Output);
        foreach (string command in new[]
        {
            $"limit {rail.Id} 30", $"lanes {rail.Id} 2", $"tram {rail.Id} on", $"pavements {rail.Id} both",
            "crossing 120,140 zebra", $"crossing {rail.Start} zebra", "stop A 120,137", "agent train 20,140",
            "rail 20,200 220,200 lanes=2", "rail 20,200 220,200 220,400",
        })
        {
            Assert.False((await _interpreter.ExecuteAsync(command)).Succeeded, command);
        }
    }

    [Theory]
    [InlineData("station A 30,140", "has to be")] // Too near the end.
    [InlineData("station A 1000,140", "no pavement or footpath")]
    [InlineData("station A 200,300", "no railway")]
    public async Task A_station_needs_railway_room_and_a_way_in(string command, string why)
    {
        await RunAllAsync("road 20,100 620,100", "rail 20,140 620,140", "rail 800,140 1400,140");

        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains(why, result.Output);
    }

    [Fact]
    public async Task A_station_has_a_platform_each_side_and_a_train_line_needs_stations()
    {
        await RunAllAsync("road 20,100 620,100", "rail 20,140 620,140", "station A 200,140", "stop Bus 300,97");

        Stop[] platforms = [.. World.Transit.Stops.Where(stop => stop.Name == "A")];
        Assert.Equal([135.5, 144.5], platforms.Select(stop => World.PlatformOf(stop).Y).Order());
        Assert.All(platforms, stop => Assert.NotNull(World.EntranceOf(stop)));
        Assert.Contains("not a train stop", (await _interpreter.ExecuteAsync("line train 1 A Bus")).Output);
    }

    [Fact]
    public async Task A_train_speeds_up_and_brakes_gently_and_calls_at_each_station()
    {
        await LineAsync("every=600");
        var called = new Dictionary<int, List<string>>();
        var speeds = new Dictionary<int, double>();
        double fastest = 0;

        for (int tick = 0; tick < 300; tick++)
        {
            Simulation.Step();
            foreach (Agent train in Running.Trains)
            {
                Assert.Equal((AgentKind.Train, 60.0, 400), (train.Kind, train.Length, train.Capacity));
                Assert.False(train.IsVehicle);
                Assert.InRange(train.Velocity - speeds.GetValueOrDefault(train.Id.Value), -1 - 1e-9, 1 + 1e-9);
                speeds[train.Id.Value] = train.Velocity;
                fastest = Math.Max(fastest, train.Velocity);
                if (train.IsAtStop)
                {
                    Stop stop = Running.StopOf(train)!;
                    List<string> names = called.TryGetValue(train.Id.Value, out List<string>? list) ? list : called[train.Id.Value] = [];
                    if (names.LastOrDefault() != stop.Name)
                    {
                        names.Add(stop.Name);

                        // It stands with its middle at the platform's middle.
                        double middle = train.Position.X + (stop.Forward ? -30 : 30);
                        Assert.Equal(World.PlatformOf(stop).X, middle, 3);
                    }
                }
            }
        }

        Assert.Equal(30, fastest, 6);
        Assert.Equal(2, called.Count); // One each way.
        Assert.All(called.Values, names => Assert.Equal(2, names.Count));
        Assert.Empty(Running.Trains);
    }

    [Fact]
    public async Task People_go_down_to_the_platform_ride_and_come_out_at_the_other_end()
    {
        await LineAsync("every=120");
        await RunAllAsync("agent person 20,100", "send a1 1980,100");
        Agent person = Simulation.Agents.Single(agent => agent.Kind == AgentKind.Person);
        bool stairs = false, waited = false, rode = false;

        for (int tick = 0; tick < 900 && person.State != AgentState.Arrived; tick++)
        {
            Simulation.Step();
            stairs |= Running.StationOf(person) is not null;
            waited |= person.WaitingAt is not null;
            rode |= person.RidingIn?.Kind == AgentKind.Train;
        }

        Assert.Equal((true, true, true, AgentState.Arrived), (stairs, waited, rode, person.State));
        Assert.Contains("1 carried", (await RunAllAsync("lines")).Output);
    }

    [Theory]
    [InlineData("remove-stop East", 100)]
    [InlineData("remove-stop East", 140)]
    [InlineData("remove-line 1", 140)]
    [InlineData("remove {rail}", 140)]
    [InlineData("remove {rail}", 100)]
    public async Task Nobody_is_stranded_when_the_line_is_broken_up(string command, int after)
    {
        await LineAsync("every=120");
        await RunAllAsync("agent person 20,100", "agent person 20,100", "send a1 1980,100", "send a2 1980,100", $"step {after}");

        await RunAllAsync(command.Replace("{rail}", RailAt(1000, 140).Id.ToString()), "step 1600");

        Assert.All(
            Simulation.Agents.Where(agent => agent.Kind == AgentKind.Person),
            person => Assert.Equal(AgentState.Arrived, person.State));
    }

    // Three arms meeting in a triangle of junctions, so that trains can go between any two of them, with a line
    // for each pair, and a fourth line that crosses one arm on the level.
    private async Task TriangleAsync(int every) => await RunAllAsync(
        "rail 20,500 700,500", "rail 1100,500 1980,500", "rail 900,300 900,30",
        "rail 700,500 1100,500", "rail 700,500 900,300", "rail 1100,500 900,300",
        "rail 400,780 400,200",
        "road 20,540 300,540", "road 1600,540 1900,540", "road 940,40 940,200", "road 440,600 440,760", "road 440,240 440,360",
        "station West 200,500", "station East 1750,500", "station South 900,120", "station Top 400,680", "station Foot 400,300",
        $"line train 1 West East return every={every}", $"line train 2 West South return every={every}",
        $"line train 3 East South return every={every}", $"line train 4 Top Foot return every={every}");

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(90)]
    public async Task Trains_never_pass_through_one_another_at_flat_junctions_nor_lock_each_other_in(int every)
    {
        await TriangleAsync(every);
        NodeId[] junctions = [.. World.Roads.Nodes.Where(node => World.Roads.SegmentsAt(node.Id).Count >= 3).Select(node => node.Id)];
        Assert.Equal(4, junctions.Length);
        var seen = new HashSet<int>();
        var ended = new HashSet<int>();
        var on = new Dictionary<int, Agent>();

        var late = new Dictionary<LineId, int>();
        double nearest = double.PositiveInfinity;
        for (int tick = 0; tick < 3000; tick++)
        {
            if (tick == 2000)
            {
                late = World.Transit.Lines.ToDictionary(line => line.Id, line => Running.DeparturesOf(line.Id));
            }

            Simulation.Step();
            Train[] trains = [.. Running.Rail.Trains];
            foreach (Train train in trains)
            {
                seen.Add(train.Agent.Id.Value);
                on[train.Agent.Id.Value] = train.Agent;
            }

            for (int i = 0; i < trains.Length; i++)
            {
                TrackSpan[] mine = [.. trains[i].Spans(trains[i].Back, trains[i].Front)];
                for (int k = i + 1; k < trains.Length; k++)
                {
                    TrackSpan[] theirs = [.. trains[k].Spans(trains[k].Back, trains[k].Front)];
                    Assert.False(mine.Any(a => theirs.Any(a.Overlaps)), $"tick {tick}: two trains on one track");
                }
            }

            // Trains on a junction together take ways through it that don't cross, and on their own tracks, to the
            // right of the middle line, they never touch.
            foreach (NodeId node in junctions)
            {
                IReadOnlyList<(Train Train, Crossover Way)> held = Running.Rail.HoldersOf(node);
                Assert.All(held, one => Assert.All(
                    held.Where(other => other.Train != one.Train), other => Assert.False(one.Way.Conflicts(other.Way), $"tick {tick}: {node}")));
            }

            Point3[][] bodies = [.. trains.Select(train => Enumerable.Range(0, 25).Select(k =>
            {
                PolylineSample at = train.SampleAt(World.Roads, train.Back + (train.Length * k / 24));
                return new Point3(at.Position.X + (1.75 * Math.Sin(at.Heading)), at.Position.Y - (1.75 * Math.Cos(at.Heading)), 0);
            }).ToArray())];
            for (int i = 0; i < bodies.Length; i++)
            {
                for (int k = i + 1; k < bodies.Length; k++)
                {
                    double apart = bodies[i].Min(a => bodies[k].Min(b => a.DistanceTo(b)));
                    nearest = Math.Min(nearest, apart);
                }
            }
        }

        Assert.True(nearest >= 2, $"trains came within {nearest:0.00} m");
        Assert.DoesNotContain(on.Values, agent => agent.GaveUp);
        Assert.True(seen.Count > 100, $"{seen.Count} trains");

        // Every line still runs, to the end.
        Assert.All(Running.Rail.Trains, train => Assert.True(train.Standing < 300, $"stood {train.Standing} s"));
        Assert.All(World.Transit.Lines, line => Assert.True(Running.DeparturesOf(line.Id) > late[line.Id], line.Name));
    }

    // Trains both ways go over a junction at once, so every 45 s each way is within what it can take.
    [Fact]
    public async Task Trains_that_do_not_cross_share_a_junction_so_a_busy_line_hardly_waits()
    {
        await TriangleAsync(45);
        double worst = 0;
        bool shared = false;
        for (int tick = 0; tick < 3000; tick++)
        {
            Simulation.Step();
            worst = Math.Max(worst, Running.Rail.Trains.Select(train => train.Standing).DefaultIfEmpty().Max());
            shared |= World.Roads.Nodes.Any(node => Running.Rail.HoldersOf(node.Id).Select(hold => hold.Train).Distinct().Count() > 1);
        }

        Assert.True(shared);
        Assert.True(worst < 60, $"a train stood {worst} s");
    }

    // Giving way to every train that waited at all let a busy layout take little more than half of this (0073).
    [Fact]
    public async Task Giving_way_only_to_trains_that_have_waited_long_keeps_busy_junctions_moving()
    {
        await TriangleAsync(40);
        for (int tick = 0; tick < 3000; tick++)
        {
            Simulation.Step();
        }

        // 600 are due in that time.
        int sent = World.Transit.Lines.Sum(line => Running.DeparturesOf(line.Id));
        Assert.True(sent > 500, $"{sent} trains sent");
    }

    // More trains than the junctions can take: they queue, and those that wait longest are first over a crossing.
    [Fact]
    public async Task An_overloaded_railway_keeps_moving()
    {
        await TriangleAsync(15);
        int sent = 0;

        for (int tick = 0; tick < 4000; tick++)
        {
            Simulation.Step();
            if (tick == 3000)
            {
                sent = World.Transit.Lines.Sum(line => Running.DeparturesOf(line.Id));
            }
        }

        Assert.True(World.Transit.Lines.Sum(line => Running.DeparturesOf(line.Id)) > sent);
        Assert.Contains(Running.Rail.Trains, train => train.Speed > 0);
    }

    [Fact]
    public async Task A_station_in_a_tunnel_is_a_metro_station_reached_by_longer_stairs()
    {
        await RunAllAsync(
            "road 20,100 1980,100", "rail 20,140,-10 1980,140,-10", "station West 200,140", "station East 1600,140,-10",
            "line metro 1 West East return", "agent person 20,100", "send a1 1980,100");

        Stop[] stations = [.. World.Transit.Stops];
        Assert.All(stations, stop => Assert.Equal(TransitMode.Metro, stop.Mode));
        Line line = Assert.Single(World.Transit.Lines);
        Assert.Equal((180.0, 600), (line.IntervalSeconds, line.Capacity));
        Agent person = Simulation.Agents.Single(agent => agent.Kind == AgentKind.Person);
        double lowest = 0;
        bool rode = false;

        for (int tick = 0; tick < 900 && person.State != AgentState.Arrived; tick++)
        {
            Simulation.Step();
            lowest = Math.Min(lowest, person.Position.Z);
            rode |= person.RidingIn is { Length: 90, Kind: AgentKind.Train };
        }

        Assert.Equal((-10.0, true, AgentState.Arrived), (lowest, rode, person.State));
    }

    [Fact]
    public async Task A_station_can_be_said_to_be_of_either_kind_and_a_line_takes_only_its_own()
    {
        await RunAllAsync(
            "road 20,100 1980,100", "rail 20,140,-10 1980,140,-10", "station A 200,140 mode=train", "station B 900,140");

        Assert.Contains("not a metro stop", (await _interpreter.ExecuteAsync("line metro 1 A B")).Output);
        Assert.Contains("not a train stop", (await _interpreter.ExecuteAsync("line train 1 A B")).Output);
        Assert.False((await _interpreter.ExecuteAsync("station C 1500,140 mode=bus")).Succeeded);
    }

    [Fact]
    public async Task The_renderers_draw_the_subway_under_the_ground()
    {
        await RunAllAsync(
            "road 20,100 1980,100", "rail 20,140,-10 1980,140,-10", "station West 200,140", "station East 1600,140",
            "line metro 1 West East return", "step 20");
        SimulationSnapshot snapshot = _publisher.Published[^1];

        Assert.All(snapshot.Transit.Stops, stop => Assert.Equal(TransitModeSnapshot.Metro, stop.Mode));
        string map = string.Concat(MapView.Draw(snapshot, 200, 40));
        Assert.All(new[] { MapView.RailTunnel, MapView.MetroStation, MapView.Train }, symbol => Assert.Contains(symbol, map));
        Assert.Contains("U metro station", TransitKey.Legend(snapshot.Transit, showRoutes: false).Text);
        Assert.Contains("Metro lines: 1", InfoLine.Describe(snapshot, 0, 0, 1));

        var animator = new AgentAnimator();
        animator.Apply(new SnapshotTracker().Next(new ReceivedSnapshot(snapshot, 0, 1)), 0);
        AgentPose pose = animator.Step(0).First(drawn => drawn.Kind == AgentSnapshotKind.Train);
        Assert.Equal(-10, pose.Front.Z, 3);
        Assert.Equal(90, new PolylinePath(pose.Body!).Length, 3);

        var terrain = new TerrainSurface(snapshot.Land);
        RoadMeshes meshes = RoadMeshBuilder.BuildRoads(new RoadLayout(snapshot.Roads), terrain, new MapFrame(snapshot.Land));
        Assert.False(meshes.Underground.IsEmpty);
    }

    [Fact]
    public async Task The_renderers_draw_railway_stations_and_the_whole_of_a_train()
    {
        await LineAsync("every=600");
        await RunAllAsync("step 20");
        SimulationSnapshot snapshot = _publisher.Published[^1];

        Assert.Contains(snapshot.Roads.Segments, segment => segment.Kind == RoadKindSnapshot.Rail);
        StopSnapshot station = snapshot.Transit.Stops[0];
        Assert.Equal((TransitModeSnapshot.Train, 60.0), (station.Mode, station.Length));
        Assert.NotNull(station.Entrance);
        AgentSnapshot train = snapshot.Agents.First(agent => agent.Kind == AgentSnapshotKind.Train);
        Assert.Equal(60, train.Length);
        Assert.NotNull(train.OnTrack);

        string map = string.Concat(MapView.Draw(snapshot, 200, 40));
        Assert.All(new[] { MapView.Rail, MapView.TrainStation }, symbol => Assert.Contains(symbol, map));
        Assert.True(map.Count(symbol => symbol == MapView.Train) >= 6);
        Assert.Contains("T station", TransitKey.Legend(snapshot.Transit, showRoutes: false).Text);
        Assert.Contains("Train lines: 1", InfoLine.Describe(snapshot, 0, 0, 1));
        Assert.Contains(HudText.Counts(snapshot), line => line.Contains("Trains: 2", StringComparison.Ordinal));

        var animator = new AgentAnimator();
        animator.Apply(new SnapshotTracker().Next(new ReceivedSnapshot(snapshot, 0, 1)), 0);
        AgentPose pose = animator.Step(0).First(drawn => drawn.Kind == AgentSnapshotKind.Train);
        Assert.Equal(60, new PolylinePath(pose.Body!).Length, 3);
        Assert.Equal(RoadDimensions.LaneCentre(0), Math.Abs(pose.Front.Y - 140), 3); // On its own track.

        var layout = new RoadLayout(snapshot.Roads);
        int rail = snapshot.Roads.Segments.Single(segment => segment.Kind == RoadKindSnapshot.Rail).Id;
        Assert.DoesNotContain(layout.Junctions, junction => junction.Arms.Any(arm => arm.Segment == rail));
        var mesh = new MeshData();
        TransitGeometry.AddStop(mesh, new MapFrame(snapshot.Land), new TerrainSurface(snapshot.Land), station, [0]);
        Assert.False(mesh.IsEmpty);
    }
}
