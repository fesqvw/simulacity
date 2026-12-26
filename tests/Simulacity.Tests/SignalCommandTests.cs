using Simulacity.Contracts;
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
