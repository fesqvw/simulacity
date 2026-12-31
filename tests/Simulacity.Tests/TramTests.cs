using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Trams: track in streets and on its own, stopping in the lane, and lines run like bus lines.</summary>
public class TramTests : InterpreterTest
{
    public TramTests()
        : base(160, 40, technique: new AgentTechnique())
    {
    }

    private AgentTechnique Technique => (AgentTechnique)Simulation.Technique;

    private TransitSystem Running => Simulation.Transit!;

    // A street with track, 400 m, then a tramway of 400 m and a street with track again.
    private async Task TrackAsync() => await RunAllAsync(
        "road 20,100 420,100 tram", "tramway 420,100 820,100", "road 820,100 1220,100 tram");

    private async Task LineAsync(string options = "every=600") => await RunAllAsync(
        "stop West 150,97 mode=tram", "stop Mid 620,97 mode=tram", "stop East 1100,97 mode=tram",
        $"line tram 1 West Mid East {options}");

    private RoadSegment RoadAt(double x, double y = 100)
    {
        Assert.True(World.Roads.TryFindRoadNear(new Point3(x, y, 0), 1, out RoadSegment? road, out _, TravelModes.Car | TravelModes.Tram));
        return road;
    }

    [Fact]
    public async Task Track_is_laid_in_roads_and_tramways_are_for_trams_alone()
    {
        await TrackAsync();

        Assert.Equal([true, false, true], new[] { 100.0, 600, 1000 }.Select(x => RoadAt(x).HasTram));
        Assert.Equal(RoadKind.Tramway, RoadAt(600).Kind);
        NodeId west = World.Roads.Nodes.Single(node => node.Position.X == 20).Id;
        NodeId east = World.Roads.Nodes.Single(node => node.Position.X == 1220).Id;
        Assert.Null(Router.FindRoute(World.Roads, west, east));
        Assert.NotNull(Router.FindRoute(World.Roads, west, east, RouteCost.Length.For(TravelModes.Tram)));

        await RunAllAsync($"tram {RoadAt(100).Id} off");
        Assert.Null(Router.FindRoute(World.Roads, west, east, RouteCost.Length.For(TravelModes.Tram)));
        Assert.Contains("tramway", (await RunAllAsync("roads")).Output);
    }

    [Fact]
    public async Task Splitting_a_road_keeps_its_track()
    {
        await TrackAsync();

        await RunAllAsync("road 220,20 220,180");

        Assert.Equal([true, true], new[] { 100.0, 300 }.Select(x => RoadAt(x).HasTram));
        Assert.False(RoadAt(220, 50).HasTram);
    }

    [Theory]
    [InlineData("lanes {0} 2", "one track each way")]
    [InlineData("tram {0} off", "all track")]
    [InlineData("tramway 20,200 120,200 lanes=2", "one track each way")]
    public async Task A_tramway_has_one_track_each_way_and_is_all_track(string command, string why)
    {
        await TrackAsync();

        CommandResult result = await _interpreter.ExecuteAsync(string.Format(command, RoadAt(600).Id));

        Assert.False(result.Succeeded);
        Assert.Contains(why, result.Output);
    }

    [Theory]
    [InlineData("stop A 150,197 mode=tram", "no track")] // A road without it.
    [InlineData("stop A 45,97 mode=tram", "has to be")] // The tram would stand out past the road's end.
    [InlineData("stop A 600,100 mode=bus", "no road")] // A bus stop can't be on a tramway.
    public async Task A_tram_stop_needs_track_and_room_for_a_tram(string command, string why)
    {
        await TrackAsync();
        await RunAllAsync("road 20,200 420,200");

        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains(why, result.Output);
    }

    [Fact]
    public async Task A_tram_line_needs_tram_stops()
    {
        await TrackAsync();
        await RunAllAsync("stop West 150,97 mode=tram", "stop Bus 300,97");

        Assert.Contains("not a tram stop", (await _interpreter.ExecuteAsync("line tram 1 West Bus")).Output);
        Assert.Contains("not a bus stop", (await _interpreter.ExecuteAsync("line bus 1 West Bus")).Output);
    }

    [Fact]
    public async Task A_tram_stops_in_its_lane_and_goes_to_the_end_of_its_line()
    {
        await TrackAsync();
        await LineAsync();
        var called = new List<string>();
        Agent? tram = null;
        double fastest = 0, speed = 0;

        for (int tick = 0; tick < 300; tick++)
        {
            Simulation.Step();
            tram ??= Running.Vehicles.FirstOrDefault();
            if (tram is null || !Running.Vehicles.Contains(tram))
            {
                continue;
            }

            Assert.Equal((AgentKind.Tram, 30.0, 200, 0), (tram.Kind, tram.Length, tram.Capacity, tram.Lane));
            Assert.InRange(tram.CurrentSpeed - speed, -1.4 - 1e-9, 1.2 + 1e-9);
            speed = tram.CurrentSpeed;
            fastest = Math.Max(fastest, speed);
            if (tram.IsAtStop)
            {
                string stop = Running.StopOf(tram)!.Name;
                if (called.LastOrDefault() != stop)
                {
                    called.Add(stop);
                }

                // In the lane, where the stop is, and still on its way as far as anyone behind knows.
                Assert.True(tram.IsHalted);
                Assert.Equal(AgentState.Travelling, tram.State);
                Assert.Equal(Running.StopOf(tram)!.At.PositionIn(World.Roads).X, tram.Position.X, 3);
            }
        }

        Assert.Equal(["West", "Mid", "East"], called);
        Assert.Equal(50 / 3.6, fastest, 6);
        Assert.Empty(Running.Vehicles);
    }

    [Fact]
    public async Task Traffic_waits_behind_a_tram_at_a_stop_without_counting_it_a_jam()
    {
        await TrackAsync();
        await RunAllAsync("stop West 75,97 mode=tram", "stop Far 350,97 mode=tram", "line tram 1 West Far every=600", "step 1");
        NodeId west = World.Roads.Nodes.Single(node => node.Position.X == 20).Id;
        NodeId join = World.Roads.Nodes.Single(node => node.Position.X == 420).Id;
        Agent car = Simulation.AddAgent(AgentKind.Vehicle, west);
        Simulation.SendAgent(car, join);
        bool waited = false;
        for (int tick = 0; tick < 200 && car.State == AgentState.Travelling; tick++)
        {
            Simulation.Step();
            if (Running.Vehicles is [var tram, ..] && tram.IsAtStop && car.CurrentSpeed < 3 && tick >= 2)
            {
                waited = true;
                Assert.True(car.Position.X <= tram.Position.X - tram.Length, $"{car.Position.X} behind {tram.Position.X}");
                Assert.Equal(0, car.WaitingSeconds);
            }
        }

        Assert.True(waited);
        Assert.False(car.GaveUp);
        Assert.Equal(AgentState.Arrived, car.State);
    }

    [Fact]
    public async Task With_two_lanes_cars_go_round_a_tram_at_a_stop()
    {
        await RunAllAsync("road 20,100 620,100 tram lanes=2", "stop A 100,93 mode=tram", "stop B 400,93 mode=tram",
            "line tram 1 A B every=600");
        NodeId west = World.Roads.Nodes.Single(node => node.Position.X == 20).Id;
        NodeId east = World.Roads.Nodes.Single(node => node.Position.X == 620).Id;
        await RunAllAsync("step 3");
        Agent car = Simulation.AddAgent(AgentKind.Vehicle, west);
        Simulation.SendAgent(car, east);
        bool passed = false;

        for (int tick = 0; tick < 100 && car.State == AgentState.Travelling; tick++)
        {
            Simulation.Step();
            passed |= Running.Vehicles is [var tram, ..] && tram.IsAtStop && car.Position.X > tram.Position.X && car.Lane == 1;
        }

        Assert.True(passed);
    }

    [Fact]
    public async Task Passengers_ride_a_tram_and_none_are_stranded_when_the_track_is_taken_up()
    {
        await TrackAsync();
        await LineAsync("every=120");
        await RunAllAsync("agent person 20,100", "agent person 20,100", "send a1 1220,100", "send a2 1220,100");
        Agent[] people = [.. Simulation.Agents.Where(agent => agent.Kind == AgentKind.Person)];
        Assert.Equal(2, Running.Passengers.Count);

        for (int tick = 0; tick < 400 && people[0].RidingIn is null; tick++)
        {
            Simulation.Step();
        }

        Assert.Equal(AgentKind.Tram, people[0].RidingIn!.Kind);
        Assert.Contains("riding tram", (await RunAllAsync("agents")).Output);

        await RunAllAsync($"tram {RoadAt(1000).Id} off", "step 2000");

        Assert.Empty(Running.Vehicles);
        Assert.Contains("A tram stop needs track", (await RunAllAsync("lines")).Output);
        Assert.All(people, person => Assert.Equal((AgentState.Arrived, null), (person.State, person.RidingIn)));
    }

    [Fact]
    public async Task Those_without_a_car_take_the_tram_to_work_and_home()
    {
        await TrackAsync();
        await RunAllAsync(
            "stop West 100,97 both mode=tram", "stop East 1130,97 both mode=tram", "line tram 1 West East return every=200",
            "building residential 4 11", "building commercial 115 11");
        CommuterSystem commuters = Simulation.EnableCommuters(new CommuterOptions { CarOwnership = 0 });
        Assert.Equal((1, 1), (commuters.Statistics.Commuters, commuters.Statistics.Ride));

        await RunAllAsync("step 7200");

        Assert.True(Running.CarriedOn(World.Transit.LineNamed("1")!.Id) >= 2);
        Assert.Equal(1, commuters.Statistics.AtHome);
        Assert.Empty(Running.Passengers);
    }

    [Fact]
    public async Task Turn_arrows_leave_a_tramway_out()
    {
        await RunAllAsync("road 20,200 320,200 lanes=2", "road 320,200 620,200 lanes=2", "tramway 320,200 320,350");

        Node(320, 200, out NodeId node);
        Junction junction = Junction.At(World.Roads, node)!;
        foreach (JunctionArm arm in junction.Arms.Where(arm => junction.LanesInto(arm) == 2))
        {
            Assert.All(junction.ArrowsAt(arm), arrows => Assert.Equal(TurnArrows.Through, arrows));
        }

        void Node(double x, double y, out NodeId id) =>
            id = World.Roads.Nodes.Single(n => n.Position.X == x && n.Position.Y == y).Id;
    }

    [Fact]
    public async Task A_busy_grid_with_a_tram_line_does_not_lock_up()
    {
        // Three streets each way, 150 m apart, the middle one east to west with track, and lights in the middle.
        foreach (int i in new[] { 0, 1, 2 })
        {
            await RunAllAsync(
                $"road 100,{50 + (i * 150)} 800,{50 + (i * 150)}{(i == 1 ? " tram" : "")}",
                $"road {250 + (i * 200)},20 {250 + (i * 200)},380");
        }

        await RunAllAsync(
            "signals 450,200 15", "stop A 150,197 both mode=tram", "stop B 350,197 both mode=tram",
            "stop C 550,197 both mode=tram", "stop D 750,197 both mode=tram", "line tram 1 A B C D return every=60");
        NodeId[] ends = [.. World.Roads.Nodes.Where(node => World.Roads.SegmentsAt(node.Id).Count == 1).Select(node => node.Id).OrderBy(id => id.Value)];
        var random = new Random(1);
        var cars = Enumerable.Range(0, 80).Select(_ => Simulation.AddAgent(AgentKind.Vehicle, ends[random.Next(ends.Length)])).ToList();
        int trips = 0, gaveUp = 0;
        var trams = new HashSet<Agent>();

        for (int tick = 0; tick < 2000; tick++)
        {
            foreach (Agent car in cars.Where(car => tick < 1500 && car.State != AgentState.Travelling && random.Next(5) == 0))
            {
                gaveUp += car.GaveUp ? 1 : 0;
                Simulation.SendAgent(car, ends[random.Next(ends.Length)]);
                trips++;
            }

            Simulation.Step();
            trams.UnionWith(Running.Vehicles);
        }

        gaveUp += cars.Count(car => car.GaveUp);
        Assert.Equal((0, 0), (gaveUp, trams.Count(tram => tram.GaveUp)));
        Assert.True(trips > 500, $"{trips} trips");
        Assert.All(cars, car => Assert.NotEqual(AgentState.Travelling, car.State));
        Assert.True(trams.Count > 40, $"{trams.Count} trams");
    }

    [Fact]
    public async Task The_snapshot_says_what_is_a_tram_and_where_the_track_is()
    {
        await TrackAsync();
        await LineAsync();
        await RunAllAsync("step 10");

        SimulationSnapshot snapshot = _publisher.Published[^1];

        Assert.Equal(
            [(RoadKindSnapshot.Road, true), (RoadKindSnapshot.Tramway, false), (RoadKindSnapshot.Road, true)],
            snapshot.Roads.Segments.Select(segment => (segment.Kind, segment.HasTram)));
        AgentSnapshot tram = Assert.Single(snapshot.Agents);
        Assert.Equal((AgentSnapshotKind.Tram, 30.0, 200), (tram.Kind, tram.Length, tram.Capacity));
        Assert.Equal(0, tram.OnRoad!.Lane);
        Assert.All(snapshot.Transit.Stops, stop => Assert.Equal(TransitModeSnapshot.Tram, stop.Mode));
        Assert.Equal(TransitModeSnapshot.Tram, Assert.Single(snapshot.Transit.Lines).Mode);
    }
}
