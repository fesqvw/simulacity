using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The city district (<c>maps/city.txt</c>) loads cleanly and its rush hour flows.</summary>
public class CityMapTests
{
    private static readonly string CityPath = Path.Combine(AppContext.BaseDirectory, "maps", "city.txt");

    private static readonly double[] ArterialSignalXs = [220, 360, 500, 800, 940, 1080];

    private readonly CommandInterpreter _interpreter =
        new(new Simulation(new World(new LandGrid(1, 1, 10))), new RecordingPublisher());

    private World World => _interpreter.Simulation.World;

    [Fact]
    public async Task Every_command_in_the_city_succeeds_and_it_has_signalled_and_priority_junctions()
    {
        await LoadAsync();

        NodeId[] junctions = [.. World.Roads.Nodes.Where(node => World.Roads.SegmentsAt(node.Id).Count >= 3).Select(node => node.Id)];
        Assert.True(junctions.Count(node => World.Roads.SignalAt(node) is not null) >= 8);
        Assert.Contains(junctions, node => World.Roads.SignalAt(node) is null);
        Assert.Contains(
            World.Roads.Segments.SelectMany(segment => World.StretchesOf(segment.Id)), stretch => stretch.Level == RoadLevel.Bridge);
        Assert.True(World.Roads.Segments.Select(segment => segment.SpeedLimit).Distinct().Count() >= 3);
    }

    [Fact]
    public async Task The_arterial_has_three_lanes_turn_pockets_and_protected_lefts_in_a_green_wave()
    {
        await LoadAsync();
        RoadNetwork roads = World.Roads;

        Assert.Contains(roads.Segments, segment => IsOnHighStreet(segment) && segment is { LanesForward: 3, LanesBackward: 3 });

        // A turn pocket: more lanes on the last piece before the lights than on the road that leads to it.
        foreach ((double x, double from, double y) in new[] { (360.0, 350.0, 400.0), (940.0, 350.0, 400.0) })
        {
            RoadSegment pocket = SegmentBetween(new Point3(x, from, 0), new Point3(x, y, 0));
            Assert.Equal(2, pocket.LanesForward);
            Assert.Equal([TurnArrows.Left | TurnArrows.Through, TurnArrows.Right], roads.TurnArrowsAt(new JunctionArm(pocket.Id, AtStart: false)));
        }

        Assert.Equal(3, SegmentBetween(new Point3(170, 400, 0), new Point3(220, 400, 0)).LanesForward);
        Assert.Equal(2, SegmentBetween(new Point3(90, 400, 0), new Point3(170, 400, 0)).LanesForward);

        TrafficSignal[] signals = [.. ArterialSignalXs.Select(x => roads.SignalAt(NodeAt(x, 400))!)];
        Assert.All(signals, signal => Assert.Equal(15, signal.LeftSeconds));
        Assert.All(ArterialSignalXs, x => Assert.Equal(1, Junction.At(roads, NodeAt(x, 400))!.LeftStageCount(signals[0])));
        Assert.Equal(signals.Length, signals.Select(signal => signal.OffsetSeconds).Distinct().Count());
    }

    [Fact]
    public async Task The_green_wave_saves_stops_on_the_way_to_work()
    {
        await LoadAsync();
        (int stops, double meanTrip) = RunRushHour();

        var other = new CityMapTests();
        await other.LoadAsync();
        foreach (double x in ArterialSignalXs)
        {
            CommandResult result = await other._interpreter.ExecuteAsync($"signals {x},400 20 left=15");
            Assert.True(result.Succeeded, result.Output);
        }

        (int stopsWithout, double meanTripWithout) = other.RunRushHour();

        Assert.True(stops < stopsWithout * 0.85, $"{stops} stops eastbound on High Street with the wave, {stopsWithout} without.");
        Assert.True(meanTrip < meanTripWithout, $"Trips took {meanTrip:F0} s with the wave, {meanTripWithout:F0} s without.");
    }

    [Fact]
    public async Task Over_a_whole_day_everyone_gets_to_work_and_home_again_without_giving_up()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        var seen = new HashSet<Agent>();

        for (int tick = 0; tick < 7200; tick++)
        {
            simulation.Step();
            seen.UnionWith(simulation.Agents);
        }

        Assert.DoesNotContain(seen, agent => agent.GaveUp);
        Assert.All(World.Transit.Lines, line => Assert.True(simulation.Transit!.DeparturesOf(line.Id) >= 40));
        Assert.Equal(simulation.Commuters!.Statistics.Commuters, simulation.Commuters.Statistics.AtHome);

        // Vehicles get into the lane for their turn in time.
        var technique = (AgentTechnique)simulation.Technique;
        Assert.True(technique.LaneChanges > 50, $"Only {technique.LaneChanges} lane changes.");
        Assert.True(technique.WrongLaneTurns <= 2, $"{technique.WrongLaneTurns} turns from the wrong lane.");
    }

    [Fact]
    public async Task The_morning_rush_queues_at_the_lights_and_nobody_gets_stuck()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        Agent[] placed = [.. simulation.Agents];
        var seen = new HashSet<Agent>(placed);
        var standing = new Dictionary<Agent, int>();
        int longest = 0, mostStanding = 0;

        // Ten simulated minutes: from 06:00 until just before the evening departures at 17:00.
        for (int tick = 0; tick < 650; tick++)
        {
            simulation.Step();
            int now = 0;
            foreach (Agent agent in simulation.Agents)
            {
                seen.Add(agent);
                bool stands = agent is { Kind: AgentKind.Vehicle, State: AgentState.Travelling, Velocity: < 0.5 };
                standing[agent] = stands ? standing.GetValueOrDefault(agent) + 1 : 0;
                longest = Math.Max(longest, standing[agent]);
                now += stands ? 1 : 0;
            }

            mostStanding = Math.Max(mostStanding, now);
        }

        // Three in ten have no car, and walk or take the bus, so fewer queue than if all drove.
        Assert.True(mostStanding >= 20, $"Only {mostStanding} vehicles ever stood at once.");
        Assert.True(longest < AgentOptions.DefaultGiveUpAfterSeconds, $"A vehicle stood for {longest} s.");
        Assert.DoesNotContain(seen, agent => agent.GaveUp);
        Assert.All(placed, agent => Assert.Equal(AgentState.Arrived, agent.State));

        CommuterStatistics commuters = simulation.Commuters!.Statistics;
        Assert.Equal(0, commuters.AtHome);

        // Walking and waiting take longer than driving, so only the drivers are all but there by now.
        Commuter[] drivers = [.. simulation.Commuters.Commuters.Where(commuter => commuter.Mode == TravelModes.Car)];
        int arrived = drivers.Count(commuter => commuter.Leg == CommuterLeg.AtWork);
        Assert.True(arrived >= drivers.Length * 0.9, $"{arrived} of {drivers.Length} drivers got to work.");
    }

    [Fact]
    public async Task Residents_walk_drive_and_ride_and_the_buses_carry_them_both_ways()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        var waiting = new Dictionary<Agent, int>();
        var riders = new HashSet<Agent>();
        int longest = 0;

        for (int tick = 0; tick < 7200; tick++)
        {
            simulation.Step();
            foreach (Agent agent in simulation.Agents)
            {
                if (agent.WaitingAt is not null)
                {
                    longest = Math.Max(longest, waiting[agent] = waiting.GetValueOrDefault(agent) + 1);
                }
                else
                {
                    waiting.Remove(agent);
                }

                if (agent.RidingIn is not null)
                {
                    riders.Add(agent);
                }
            }
        }

        CommuterStatistics commuters = simulation.Commuters!.Statistics;
        Assert.True(commuters is { Walk: > 10, Drive: > 80, Ride: > 10 }, commuters.ToString());
        Assert.True(riders.Count >= commuters.Ride, $"{riders.Count} rides");
        // The train runs along the foot of the map, so it is the way for few. The metro, through the middle, takes
        // some of the riders from the buses.
        Assert.All(World.Transit.Lines, line => Assert.True(
            simulation.Transit!.CarriedOn(line.Id)
                >= (line.Mode switch { TransitMode.Train => 20, TransitMode.Metro => 50, _ => 100 }),
            $"{line.Name} carried {simulation.Transit!.CarriedOn(line.Id)}"));
        Assert.True(longest < 900, $"Someone waited {longest} s.");
        Assert.Empty(simulation.Transit!.Passengers);
        Assert.Equal(commuters.Commuters, commuters.AtHome);
    }

    // How often vehicles come to a stop on High Street going east, and how long a trip takes on average, over the
    // first ten minutes.
    private (int Stops, double MeanTrip) RunRushHour()
    {
        Simulation simulation = _interpreter.Simulation;
        var ticks = new Dictionary<Agent, int>();
        var moving = new HashSet<Agent>();
        int stops = 0;
        for (int tick = 0; tick < 650; tick++)
        {
            simulation.Step();
            foreach (Agent agent in simulation.Agents)
            {
                if (agent is not { Kind: AgentKind.Vehicle, State: AgentState.Travelling, Route: { } route })
                {
                    continue;
                }

                ticks[agent] = ticks.GetValueOrDefault(agent) + 1;
                RouteStep step = route.Steps[agent.StepIndex];
                bool eastOnHighStreet = IsOnHighStreet(World.Roads.GetSegment(step.Segment))
                    && World.Roads.GetNode(step.To).Position.X > World.Roads.GetNode(step.From).Position.X;
                if (agent.Velocity >= 0.5)
                {
                    moving.Add(agent);
                }
                else if (moving.Remove(agent) && eastOnHighStreet)
                {
                    stops++;
                }
            }
        }

        return (stops, ticks.Values.Average());
    }

    private bool IsOnHighStreet(RoadSegment segment) => World.Roads.PolylineOf(segment.Id).All(point => point.Y == 400);

    private NodeId NodeAt(double x, double y) =>
        World.Roads.Nodes.Single(node => node.Position.X == x && node.Position.Y == y).Id;

    private RoadSegment SegmentBetween(Point3 from, Point3 to) =>
        World.Roads.Segments.Single(segment =>
            segment.Start == NodeAt(from.X, from.Y) && segment.End == NodeAt(to.X, to.Y));

    private async Task LoadAsync()
    {
        ScriptResult result = await _interpreter.RunScriptAsync(await File.ReadAllLinesAsync(CityPath), "city.txt");
        Assert.True(result.Succeeded, result.Message);
    }
}
