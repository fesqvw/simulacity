using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The starting map (decision 0013) loads cleanly and has a bit of everything.</summary>
public class StarterMapTests
{
    private static readonly string StarterPath = Path.Combine(AppContext.BaseDirectory, "maps", "starter.txt");

    private readonly RecordingPublisher _publisher = new();
    private readonly CommandInterpreter _interpreter;

    public StarterMapTests() => _interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(1, 1, 10))), _publisher);

    private World World => _interpreter.Simulation.World;

    [Fact]
    public async Task Every_command_in_the_starting_map_succeeds_and_it_is_published_once()
    {
        ScriptResult result = await LoadAsync();

        Assert.True(result.Succeeded, result.Message);
        Assert.Single(_publisher.Published);
        Assert.Equal((160, 80), (World.Land.Width, World.Land.Height));
    }

    [Fact]
    public async Task The_starting_map_turns_commuters_on_and_residents_reach_their_jobs()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;

        Assert.NotNull(simulation.Commuters);
        Assert.True(simulation.Commuters.Statistics.Employed > 0);

        int mostTravelling = 0;
        for (int tick = 0; tick < 400; tick++)
        {
            simulation.Step();
            mostTravelling = Math.Max(mostTravelling, simulation.Commuters.Statistics.Travelling);
        }

        Assert.True(mostTravelling > 0, "No commuter ever left home in the first 400 steps.");
    }

    [Fact]
    public async Task The_starting_map_has_water_hills_junctions_bridges_and_tunnels()
    {
        await LoadAsync();

        Assert.Equal(LandType.Water, World.Land[61, 40]); // The river.
        Assert.Equal(LandType.Water, World.Land[110, 10]); // The lake.
        Assert.True(World.Land.GetCornerElevation(125, 60) > 25); // The top of the hill.
        Assert.Contains(World.Roads.Nodes, node => World.Roads.SegmentsAt(node.Id).Count == 4); // Crossroads.
        Assert.Contains(World.Roads.Nodes, node => World.Roads.SegmentsAt(node.Id).Count == 3); // T-junctions.

        RoadLevel[] levels = [.. World.Roads.Segments.SelectMany(segment => World.StretchesOf(segment.Id)).Select(stretch => stretch.Level)];
        Assert.Contains(RoadLevel.Bridge, levels);
        Assert.Contains(RoadLevel.Tunnel, levels);
    }

    [Fact]
    public async Task The_multi_lane_roads_meet_at_a_junction_with_arrows_worked_out_from_it()
    {
        await LoadAsync();
        RoadNetwork roads = World.Roads;

        RoadNode crossing = roads.Nodes.Single(node => node.Position is { X: 1200, Y: 350 });
        JunctionArm[] arms = [.. Junction.At(roads, crossing.Id)!.Arms];

        Assert.Equal(4, arms.Length);
        Assert.All(arms, arm => Assert.True(roads.LanesInto(arm) >= 2));
        Assert.All(arms, arm => Assert.Null(roads.TurnArrowsSetAt(arm)));
        Assert.All(arms, arm => Assert.Equal(TurnArrows.Left, roads.TurnArrowsAt(arm)[0]));
    }

    [Fact]
    public async Task The_road_over_the_hill_stays_on_the_ground_and_the_one_through_it_is_a_tunnel()
    {
        await LoadAsync();

        RoadSegment Along(double y) => World.Roads.Segments.Single(segment =>
            World.Roads.PolylineOf(segment.Id) is var points && points[0].Y == y && points[^1].Y == y && points[^1].X == 1590);

        Assert.All(World.StretchesOf(Along(680).Id), stretch => Assert.Equal(RoadLevel.Ground, stretch.Level));
        Assert.Equal(
            [RoadLevel.Ground, RoadLevel.Tunnel, RoadLevel.Ground],
            World.StretchesOf(Along(520).Id).Select(stretch => stretch.Level));
    }

    [Fact]
    public async Task The_starting_map_has_every_type_of_building_beside_roads_and_never_on_them_or_on_water()
    {
        await LoadAsync();

        foreach (BuildingType type in Enum.GetValues<BuildingType>())
        {
            Assert.Contains(World.Buildings.All, building => building.Type == type);
        }

        Assert.All(World.Buildings.All, building => Assert.Equal(LandType.Ground, World.Land[building.X, building.Y]));
        Assert.All(
            World.Buildings.All,
            building => Assert.NotNull(World.AccessNodeOf(building.Id, 400))); // Each one has a junction or road end within reach.
        Assert.Equal(_publisher.Published[^1].Buildings.Count, World.Buildings.Count);
    }

    [Fact]
    public async Task The_starting_map_has_people_and_vehicles_that_are_all_on_their_way_at_tick_zero()
    {
        await LoadAsync();

        Agent[] agents = [.. _interpreter.Simulation.Agents];
        Assert.Equal(0, _interpreter.Simulation.Tick);
        Assert.Contains(agents, agent => agent.Kind == AgentKind.Person);
        Assert.Contains(agents, agent => agent.Kind == AgentKind.Vehicle);
        Assert.All(agents, agent => Assert.Equal(AgentState.Travelling, agent.State));
        Assert.Equal(agents.Length, _publisher.Published[^1].Agents.Count);
        Assert.All(_publisher.Published[^1].Agents, agent => Assert.Equal(AgentSnapshotState.Travelling, agent.State));
    }

    [Fact]
    public async Task Every_agent_in_the_starting_map_gets_where_it_was_sent_given_time()
    {
        await LoadAsync();
        Agent[] agents = [.. _interpreter.Simulation.Agents];
        NodeId[] destinations = [.. agents.Select(agent => agent.Destination!.Value)];

        // Those who take the bus wait for it. Commuters and buses keep coming and aren't looked at.
        await _interpreter.ExecuteAsync("step 900");

        Assert.All(agents, agent => Assert.Equal(AgentState.Arrived, agent.State));
        Assert.Equal(destinations, agents.Select(agent => agent.Node!.Value));
    }

    [Fact]
    public async Task The_buses_and_trams_of_the_starting_map_go_the_whole_length_of_their_lines()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        var ends = new HashSet<(string Line, string Stop)>();
        var buses = new HashSet<Agent>();

        for (int tick = 0; tick < 900; tick++)
        {
            simulation.Step();
            foreach (Agent bus in simulation.Transit!.Vehicles)
            {
                buses.Add(bus);
                if (bus.IsAtStop)
                {
                    ends.Add((simulation.World.Transit.Find(bus.Line!.Value)!.Name, simulation.Transit.StopOf(bus)!.Name));
                }
            }
        }

        Assert.All(simulation.World.Transit.Lines, line => Assert.Null(simulation.World.Transit.Check(line).Suspended));
        Assert.All(["Homes", "Market", "Works", "Quay"], stop => Assert.Contains(("1", stop), ends));
        Assert.All(["West", "North", "Market"], stop => Assert.Contains(("2", stop), ends));
        Assert.All(["Shore", "Boathouse", "Meadow"], stop => Assert.Contains(("3", stop), ends));
        Assert.DoesNotContain(buses, bus => bus.GaveUp);
    }

    [Fact]
    public async Task People_in_the_starting_map_take_the_bus_the_tram_or_the_train_and_get_there()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        Agent[] riders = [.. simulation.Transit!.Passengers];
        var rode = new HashSet<Agent>();

        for (int tick = 0; tick < 1500; tick++)
        {
            simulation.Step();
            rode.UnionWith(riders.Where(rider => rider.RidingIn is not null));
        }

        Assert.Equal(4, riders.Length);
        Assert.Equal(4, rode.Count);
        Assert.All(riders, rider => Assert.Equal(AgentState.Arrived, rider.State));
    }

    [Fact]
    public async Task The_vehicle_sent_over_the_river_bridge_is_on_the_deck_after_driving_there()
    {
        await LoadAsync();

        await _interpreter.ExecuteAsync("step 70"); // Round by the 80 km/h bypass, then downtown at 30 and on at 50: past the start of the bridge at x = 580 m.

        AgentSnapshot vehicle = _publisher.Published[^1].Agents.Single(agent => agent.Id == 2);
        Assert.InRange(vehicle.Position.X, 580, 660);
        Assert.Equal(300, vehicle.Position.Y);
        Assert.Equal(8, vehicle.Position.Z, 1);
    }

    [Fact]
    public async Task The_downtown_grid_is_30_km_per_h_on_every_piece_even_where_roads_were_split()
    {
        await LoadAsync();

        RoadSegment[] downtown = [.. World.Roads.Segments.Where(segment =>
            World.Roads.PolylineOf(segment.Id).All(point => point is { X: >= 100 and <= 500, Y: >= 100 and <= 400 }))];

        Assert.True(downtown.Length > 30); // 9 roads cut into pieces at the junctions. The bypass runs below y = 100.
        Assert.All(downtown, segment => Assert.Equal(30, SpeedLimits.ToKilometresPerHour(segment.SpeedLimit!.Value), 9));
    }

    [Fact]
    public async Task The_long_road_over_the_hill_is_80_km_per_h_and_the_road_through_it_has_no_limit()
    {
        await LoadAsync();

        RoadSegment Along(double y) => World.Roads.Segments.Single(segment =>
            World.Roads.PolylineOf(segment.Id) is var points && points[0].Y == y && points[^1].Y == y && points[^1].X == 1590);

        Assert.Equal(80, SpeedLimits.ToKilometresPerHour(Along(680).SpeedLimit!.Value), 9);
        Assert.Null(Along(520).SpeedLimit);
    }

    [Fact]
    public async Task A_vehicle_going_across_downtown_is_quicker_on_the_80_km_per_h_bypass_though_the_street_is_shorter()
    {
        await LoadAsync();
        NodeId west = World.Roads.Nodes.Single(node => node.Position is { X: 100, Y: 100 }).Id;
        NodeId east = World.Roads.Nodes.Single(node => node.Position is { X: 500, Y: 100 }).Id;

        Route byLength = Router.FindRoute(World.Roads, west, east)!;
        Route byTime = Router.FindRoute(World.Roads, west, east, RouteCost.TravelTime(Agent.DefaultVehicleSpeed))!;

        Assert.Equal(400, byLength.TotalLength, 6);
        Assert.Equal(520, byTime.TotalLength, 6);
        Assert.All(byTime.Steps, step => Assert.Equal(80, SpeedLimits.ToKilometresPerHour(World.Roads.SpeedLimitOf(step.Segment)!.Value), 9));
        Assert.InRange(byTime.TravelSeconds!.Value, 37, 38); // At 50 km/h: the 80 km/h limit is no hindrance.
        Assert.InRange(byLength.Steps.Sum(step => step.Length / SpeedLimits.FromKilometresPerHour(30)), 47, 49);
    }

    [Fact]
    public async Task The_roads_listing_of_the_starting_map_shows_its_limits()
    {
        await LoadAsync();

        string listing = (await _interpreter.ExecuteAsync("roads")).Output;

        Assert.Contains("limit 30 km/h", listing);
        Assert.Contains("limit 80 km/h", listing);
    }

    private async Task<ScriptResult> LoadAsync() =>
        await _interpreter.RunScriptAsync(await File.ReadAllLinesAsync(StarterPath), "starter.txt");
}
