using Simulacity.Core.Agents;
using Simulacity.Contracts;
using Simulacity.Core.Roads;
using Simulacity.Simulator;
using Simulacity.Renderer.Console;

namespace Simulacity.Tests;

/// <summary>The signals command, and how signals are sent and drawn (decision 0031).</summary>
public class SignalCommandTests() : InterpreterTest(40, 40)
{
    private Task CrossroadsAsync() => RunAllAsync(
        "road 100,200 200,200", "road 200,200 300,200", "road 200,100 200,200", "road 200,200 200,300");

    private async Task<string> RunAsync(string line) => (await _interpreter.ExecuteAsync(line)).Output;

    [Fact]
    public async Task Signals_are_put_on_a_junction_listed_and_taken_off()
    {
        await CrossroadsAsync();

        Assert.Equal("Put signals on node n2: 2 phases, each green for 20 s with 2 s all red between.", await RunAsync("signals 200,200"));
        Assert.Contains("signals (20 s green)", await RunAsync("roads"));
        Assert.Equal("Node n2 already has those signals.", await RunAsync("signals n2 20"));
        Assert.Equal("Took the signals off node n2.", await RunAsync("signals n2 off"));
        Assert.Equal("Node n2 has no signals.", await RunAsync("signals n2 off"));
    }

    [Theory]
    [InlineData("signals", "Usage:")]
    [InlineData("signals n2 4", "Usage:")]
    [InlineData("signals n2 46", "Usage:")]
    [InlineData("signals n2 soon", "Usage:")]
    [InlineData("signals n9", "There is no node")]
    [InlineData("signals n1", "isn't a junction")]
    public async Task A_bad_signals_command_is_refused(string command, string message)
    {
        await CrossroadsAsync();

        Assert.Contains(message, await RunAsync(command));
    }

    [Fact]
    public async Task The_snapshot_has_a_light_for_each_road_in_and_the_map_draws_them()
    {
        await CrossroadsAsync();
        await RunAsync("signals n2 20");

        SimulationSnapshot snapshot = _publisher.Published[^1];
        IReadOnlyList<SignalArmSnapshot> lights = snapshot.Roads.Nodes.Single(node => node.Signals is not null).Signals!;
        Assert.Equal(4, lights.Count);
        Assert.Equal(2, lights.Count(light => light.IsGreen));

        string map = string.Join('\n', MapView.Draw(snapshot, 80, 40));
        Assert.Equal(1, map.Count(c => c == MapView.SignalNode));
        Assert.Equal(2, map.Count(c => c == MapView.GreenLight));
        Assert.Equal(2, map.Count(c => c == MapView.RedLight));

        await RunAsync("step 21");
        Assert.All(_publisher.Published[^1].Roads.Nodes.SelectMany(node => node.Signals ?? []), light => Assert.False(light.IsGreen));
    }
}

/// <summary>Left-turn stages, offsets and green waves from the commands (decision 0038).</summary>
public class GreenWaveCommandTests() : InterpreterTest(60, 40)
{
    // Two crossroads 200 m apart, n2 and n5.
    private Task CorridorAsync() => RunAllAsync(
        "road 100,200 200,200", "road 200,200 400,200", "road 200,100 200,200", "road 200,200 200,300",
        "road 400,100 400,200", "road 400,200 400,300", "road 400,200 500,200");

    private async Task<string> RunAsync(string line) => (await _interpreter.ExecuteAsync(line)).Output;

    private TrafficSignal? SignalAt(string point) =>
        World.Roads.SignalAt(World.Roads.Nodes.Single(node => $"{node.Position.X},{node.Position.Y}" == point).Id);

    [Fact]
    public async Task Signals_take_a_left_time_and_an_offset_which_the_listing_shows()
    {
        await CorridorAsync();
        await RunAllAsync("lanes s2 2", "signals 200,200 15 left=6 offset=12");

        Assert.Equal(new TrafficSignal(15, 6, 12), SignalAt("200,200"));
        Assert.Contains("signals (15 s green, 6 s left, offset 12 s), cycle 51 s", await RunAsync("roads"));
        Assert.Equal(new TrafficSignal(20, 0, 3), await Set("signals 200,200 offset=3"));

        async Task<TrafficSignal?> Set(string line)
        {
            await RunAllAsync(line);
            return SignalAt("200,200");
        }
    }

    [Theory]
    [InlineData("signals 200,200 left=2")]
    [InlineData("signals 200,200 left=21")]
    [InlineData("signals 200,200 offset=-1")]
    [InlineData("signals 200,200 offset=1 offset=2")]
    [InlineData("signals 200,200 off offset=1")]
    [InlineData("signals 200,200 20 red=1")]
    [InlineData("greenwave 200,200")]
    [InlineData("greenwave 200,200 50")]
    [InlineData("greenwave 2 400,200")]
    [InlineData("greenwave 200,200 200,200")]
    [InlineData("greenwave 200,200 100,200")]
    [InlineData("greenwave 200,200 400,200 fast")]
    public async Task A_bad_command_is_refused_and_changes_nothing(string command)
    {
        await CorridorAsync();

        Assert.False((await _interpreter.ExecuteAsync(command)).Succeeded);
        Assert.All(World.Roads.Nodes, node => Assert.Null(World.Roads.SignalAt(node.Id)));
    }

    [Theory]
    [InlineData("greenwave 200,200 400,200 50", 14)] // 200 m at 13.9 m/s.
    [InlineData("greenwave 200,200 400,200 36", 20)]
    [InlineData("greenwave n2 400,200", 14)]
    public async Task A_green_wave_offsets_each_junction_by_the_time_it_takes_to_get_there(string command, double offset)
    {
        await CorridorAsync();

        await RunAllAsync("signals 200,200 15", command);

        Assert.Equal(new TrafficSignal(15), SignalAt("200,200"));
        Assert.Equal(new TrafficSignal(15, 0, offset), SignalAt("400,200"));
    }

    [Fact]
    public async Task A_green_wave_allows_for_where_the_corridor_comes_in_each_cycle()
    {
        await CorridorAsync();

        // A third road at 60 degrees gives n5 a phase of its own for the two left over, so it gets a cycle of 75 s.
        await RunAllAsync("road 400,200 450,290");

        CommandResult refused = await _interpreter.ExecuteAsync("greenwave 200,200 400,200");

        Assert.False(refused.Succeeded);
        Assert.Contains("cycle", refused.Output);
        Assert.Null(SignalAt("200,200"));
    }

    [Fact]
    public async Task With_nobody_waiting_to_turn_left_the_snapshot_shows_straight_on_green_instead()
    {
        await CorridorAsync();
        await RunAllAsync("lanes s1 2", "signals 200,200 10 left=4", "step 15");

        SignalArmSnapshot west = _publisher.Published[^1].Roads.Nodes
            .Single(node => node.Signals is not null).Signals!.Single(light => light.Segment == 1);

        Assert.Equal([false, true], west.LaneGreens);
        Assert.True(west.IsGreen);
    }

    // It waits in the left lane, which shows green in the left-turn stage only, though it isn't turning.
    [Theory]
    [InlineData("200,200")]
    [InlineData("200,300")]
    public async Task A_vehicle_in_a_left_lane_gets_there_whether_or_not_it_is_turning_from_it(string destination)
    {
        await CorridorAsync();
        await RunAllAsync("lanes s1 2", "signals 200,200 10 left=4", "agent vehicle 100,200", $"send a1 {destination}");

        await RunAllAsync("step 90");

        Assert.Equal(AgentState.Arrived, Assert.Single(_interpreter.Simulation.Agents).State);
    }

    [Fact]
    public async Task The_snapshot_has_a_light_for_every_lane()
    {
        await CorridorAsync();
        await RunAllAsync("lanes s1 2", "signals 200,200 10 left=4");

        SignalArmSnapshot West() => _publisher.Published[^1].Roads.Nodes
            .Single(node => node.Signals is not null).Signals!.Single(light => light.Segment == 1);

        // North and south go first, with no left-turn stage, for 15 s. Then the left lane from the west, which is
        // called for by a vehicle waiting there to turn left.
        await RunAllAsync("agent vehicle 100,200", "send a1 200,300");
        Assert.Equal([false, false], West().LaneGreens);
        // With nobody to turn left from the east, the west goes straight on at the same time.
        await RunAllAsync("step 15");
        Assert.Equal([true, true], West().LaneGreens);
        Assert.True(West().IsGreen);
        await RunAllAsync("step 9");
        Assert.Equal([false, true], West().LaneGreens);
        Assert.True(West().IsGreen);
    }
}
