using System.Text.Json;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Probes from a code review: each skipped test demonstrates a real bug.</summary>
public class ReviewProbeTests
{
    private static CommandInterpreter NewInterpreter(int width = 10, int height = 10, double cell = 10) =>
        new(new Simulation(new World(new LandGrid(width, height, cell))), new RecordingPublisher());

    [Fact]
    public async Task A_hill_whose_height_overflows_fails_the_command_instead_of_throwing()
    {
        CommandInterpreter interpreter = NewInterpreter();

        CommandResult result = await interpreter.ExecuteAsync("hill 0 0 100 1e308");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Extreme_heights_are_refused_so_a_node_over_them_gets_a_finite_height()
    {
        CommandInterpreter interpreter = NewInterpreter();

        Assert.False((await interpreter.ExecuteAsync("height 0 0 1e308")).Succeeded);
        Assert.False((await interpreter.ExecuteAsync("height 1 0 -1e308")).Succeeded);
        CommandResult result = await interpreter.ExecuteAsync("node 5 0");

        Assert.True(result.Succeeded, result.Output);
    }

    [Fact]
    public async Task Hills_cannot_pile_up_past_the_height_limit()
    {
        CommandInterpreter interpreter = NewInterpreter();
        Assert.True((await interpreter.ExecuteAsync("hill 0 0 100 6000000")).Succeeded);

        CommandResult result = await interpreter.ExecuteAsync("hill 0 0 100 6000000");

        Assert.False(result.Succeeded);
        Assert.Equal(6000000, interpreter.Simulation.World.Land.GetCornerElevation(0, 0));
    }

    [Theory]
    [InlineData("road 10,10 1e308,10,0")]
    [InlineData("road 10,10 90,10 limit=5e-324")]
    [InlineData("road 10,10 200,200")]
    [InlineData("road 10,10 nonsense")]
    public async Task A_road_that_fails_leaves_no_node_behind(string line)
    {
        CommandInterpreter interpreter = NewInterpreter();

        CommandResult result = await interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.Empty(interpreter.Simulation.World.Roads.Nodes);
    }

    [Fact]
    public async Task A_speed_limit_too_small_to_convert_is_refused()
    {
        CommandInterpreter interpreter = NewInterpreter();
        await interpreter.ExecuteAsync("road 10,10 90,10");

        CommandResult result = await interpreter.ExecuteAsync("limit s1 5e-324");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_map_too_big_to_send_is_refused_and_the_old_one_kept()
    {
        CommandInterpreter interpreter = NewInterpreter();

        CommandResult result = await interpreter.ExecuteAsync("new 3000 3000");

        Assert.False(result.Succeeded);
        Assert.Contains("too big", result.Output, StringComparison.Ordinal);
        Assert.Equal(10, interpreter.Simulation.World.Land.Width);
    }

    [Fact]
    public async Task The_biggest_map_allowed_with_relief_fits_in_one_frame()
    {
        CommandInterpreter interpreter = NewInterpreter();
        Assert.True((await interpreter.ExecuteAsync("new 4000 250")).Succeeded);
        CommandResult hill = await interpreter.ExecuteAsync("hill 20000 1250 30000 50");
        Assert.True(hill.Succeeded, hill.Output);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(SnapshotBuilder.From(interpreter.Simulation));

        Assert.True(payload.Length <= 64 * 1024 * 1024, $"Payload is {payload.Length / (1024 * 1024)} MiB.");
    }

    [Theory]
    [InlineData("new 5 5 1e-320")]
    [InlineData("new 5 5 0.5")]
    public async Task A_cell_size_under_a_metre_is_refused(string line)
    {
        CommandResult result = await NewInterpreter().ExecuteAsync(line);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_hash_inside_a_path_does_not_start_a_comment()
    {
        string path = Path.Combine(Path.GetTempPath(), $"simulacity#{Guid.NewGuid():N}.txt");
        await File.WriteAllLinesAsync(path, ["new 7 5 # a comment"]);
        try
        {
            CommandInterpreter interpreter = NewInterpreter();

            CommandResult result = await interpreter.ExecuteAsync($"load {path} # and another");

            Assert.True(result.Succeeded, result.Output);
            Assert.Equal(7, interpreter.Simulation.World.Land.Width);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Every_command_is_known_and_in_the_help()
    {
        string[] helpLines = CommandInterpreter.HelpText.Split('\n');
        foreach (string command in CommandInterpreter.CommandNames)
        {
            Assert.Contains(helpLines, line => line.TrimStart().Split(' ')[0] == command);
            CommandResult result = await NewInterpreter().ExecuteAsync(command);
            Assert.DoesNotContain("Unknown command", result.Output, StringComparison.Ordinal);
        }
    }
}
