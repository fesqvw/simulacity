using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Simulator;

namespace Simulacity.Tests;

public class LaneCommandTests : InterpreterTest
{
    public LaneCommandTests()
        : base(30, 30)
    {
    }

    private async Task<string> RunAsync(string line) => (await _interpreter.ExecuteAsync(line)).Output;

    // n2 is the middle of a crossroads; s1 comes into it from the west.
    private Task CrossroadsAsync() => RunAllAsync(
        "node 0 100", "node 100 100", "node 200 100", "node 100 0", "node 100 200",
        "road n1 n2 lanes=3/2 limit=30", "road n2 n3", "road n4 n2", "road n2 n5");

    private IEnumerable<string> RoadLine(string listing, string id) =>
        listing.Split('\n').Select(line => line.TrimEnd()).Where(line => line.StartsWith($"  {id} ", StringComparison.Ordinal));

    [Fact]
    public async Task Roads_can_be_added_and_changed_with_lanes()
    {
        await CrossroadsAsync();
        Assert.Equal(
            "  s1 from n1 to n2, 100 m, limit 30 km/h, lanes 3/2, to n2: l,t,tr",
            Assert.Single(RoadLine(await RunAsync("roads"), "s1")));

        await RunAllAsync("lanes s2 2");
        Assert.Equal((2, 2), (World.Roads.Segments.Single(s => s.Id.Value == 2).LanesForward, World.Roads.Segments.Single(s => s.Id.Value == 2).LanesBackward));

        await RunAllAsync("lanes s2 4 1");
        Assert.Contains("lanes 4/1", Assert.Single(RoadLine(await RunAsync("roads"), "s2")));
    }

    [Fact]
    public async Task Turn_lanes_can_be_set_and_made_automatic_again()
    {
        await CrossroadsAsync();

        await RunAllAsync("turnlanes s1 n2 L,lt,r");
        Assert.EndsWith("to n2: l,lt,r (set)", Assert.Single(RoadLine(await RunAsync("roads"), "s1")));
        Assert.Equal(
            [TurnArrowsSnapshot.Left, TurnArrowsSnapshot.Left | TurnArrowsSnapshot.Through, TurnArrowsSnapshot.Right],
            _publisher.Published[^1].Roads.Segments[0].ArrowsForward);

        await RunAllAsync("turnlanes s1 n2 auto");
        Assert.EndsWith("to n2: l,t,tr", Assert.Single(RoadLine(await RunAsync("roads"), "s1")));
    }

    [Fact]
    public async Task Turn_lanes_can_name_the_road_by_the_nodes_at_its_ends()
    {
        await CrossroadsAsync();

        await RunAllAsync("turnlanes 0,100 100,100 lt,t,r");

        Assert.EndsWith("to n2: lt,t,r (set)", Assert.Single(RoadLine(await RunAsync("roads"), "s1")));
    }

    [Theory]
    [InlineData("road n1 n3 lanes=0", "Give the lanes")]
    [InlineData("road n1 n3 lanes=2/1/1", "Give the lanes")]
    [InlineData("road n1 n3 lanes=2 lanes=2", "Give the lanes")]
    [InlineData("lanes s1 0", "Usage:")]
    [InlineData("lanes s1", "Usage:")]
    [InlineData("lanes s9 2", "There is no road")]
    [InlineData("turnlanes s1 n2 l,t", "has 3 lane(s)")]
    [InlineData("turnlanes s1 n2 l,t,x", "Usage:")]
    [InlineData("turnlanes s1 n2 l,t,ll", "Usage:")]
    [InlineData("turnlanes s1 n3 l,t,r", "doesn't lead to")]
    [InlineData("turnlanes 0,100 200,100 l,t,r", "No road runs")]
    [InlineData("turnlanes 0,100 50,50 l,t,r", "There is no road node")]
    public async Task Bad_lane_commands_are_refused(string command, string message)
    {
        await CrossroadsAsync();

        CommandResult result = await _interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains(message, result.Output);
    }

    [Fact]
    public async Task Widening_into_a_building_is_refused_by_the_command()
    {
        await CrossroadsAsync();
        await RunAllAsync("building residential 15 10");

        CommandResult result = await _interpreter.ExecuteAsync("lanes s2 1 2");

        Assert.False(result.Succeeded);
        Assert.Contains("reach into building b1", result.Output);
    }

    [Fact]
    public async Task The_snapshot_carries_lanes_arrows_and_lane_lights_through_json()
    {
        await CrossroadsAsync();
        await RunAllAsync("signals n2 20");

        SimulationSnapshot snapshot = JsonSerializer.Deserialize<SimulationSnapshot>(
            JsonSerializer.SerializeToUtf8Bytes(_publisher.Published[^1]))!;

        RoadSegmentSnapshot wide = snapshot.Roads.Segments[0];
        Assert.Equal((3, 2), (wide.LanesForward, wide.LanesBackward));
        Assert.Equal(3, wide.ArrowsForward.Count);
        Assert.Equal(2, wide.ArrowsBackward.Count);
        IReadOnlyList<SignalArmSnapshot> lights = snapshot.Roads.Nodes.Single(node => node.Signals is not null).Signals!;
        SignalArmSnapshot fromWest = lights.Single(light => light.Segment == 1);
        Assert.Equal([fromWest.IsGreen, fromWest.IsGreen, fromWest.IsGreen], fromWest.LaneGreens);
    }
}
