using Simulacity.Core.Demand;
using System.Globalization;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The <c>commuters</c> command, and the <c>node</c> command refusing a second node in the same place (decisions 0016 and 0020).</summary>
public class CommuterCommandTests : InterpreterTest
{

    public CommuterCommandTests() : base(20, 20) { }

    [Fact]
    public void Help_gives_the_length_and_start_of_the_day_as_they_are()
    {
        var options = new CommuterOptions();
        string help = string.Join(' ', CommandInterpreter.HelpText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        TimeSpan start = TimeSpan.FromHours(options.StartHour);

        Assert.Contains(
            string.Create(
                CultureInfo.InvariantCulture,
                $"a day is {options.DayLengthSeconds / 3600} simulated hours, and starts at {start:hh\\:mm}"),
            help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Commuters_are_off_until_turned_on()
    {
        CommandResult result = await _interpreter.ExecuteAsync("commuters");

        Assert.True(result.Succeeded);
        Assert.Null(Simulation.Commuters);
        Assert.Contains("off", result.Output);
    }

    [Fact]
    public async Task Turning_commuters_on_and_off_enables_and_disables_them_and_publishes()
    {
        CommandResult on = await _interpreter.ExecuteAsync("commuters on");
        Assert.True(on.Succeeded, on.Output);
        Assert.NotNull(Simulation.Commuters);
        Assert.Single(_publisher.Published);

        CommandResult off = await _interpreter.ExecuteAsync("commuters off");
        Assert.True(off.Succeeded, off.Output);
        Assert.Null(Simulation.Commuters);
        Assert.Equal(2, _publisher.Published.Count);
    }

    [Fact]
    public async Task Turning_commuters_off_when_they_are_off_changes_nothing()
    {
        CommandResult result = await _interpreter.ExecuteAsync("commuters off");

        Assert.True(result.Succeeded);
        Assert.Empty(_publisher.Published);
    }

    [Theory]
    [InlineData("commuters maybe")]
    [InlineData("commuters on off")]
    public async Task Commuters_with_a_bad_argument_fails_with_the_usage(string line)
    {
        CommandResult result = await _interpreter.ExecuteAsync(line);

        Assert.False(result.Succeeded);
        Assert.Contains("Usage: commuters", result.Output);
    }

    [Fact]
    public async Task Statistics_count_the_residents_and_jobs_of_the_buildings()
    {
        foreach (string line in new[] { "road 10,10 110,10", "building residential 2 0", "building commercial 9 0", "commuters on" })
        {
            Assert.True((await _interpreter.ExecuteAsync(line)).Succeeded, line);
        }

        CommandResult result = await _interpreter.ExecuteAsync("commuters");

        Assert.True(result.Succeeded);
        Assert.Contains("Residents 20", result.Output);
        Assert.Contains("Jobs 10", result.Output);
    }

    [Fact]
    public async Task The_node_command_refuses_a_second_node_in_the_same_place()
    {
        Assert.True((await _interpreter.ExecuteAsync("node 50 50 0")).Succeeded);

        CommandResult result = await _interpreter.ExecuteAsync("node 50 50 0");

        Assert.False(result.Succeeded);
        Assert.Contains("already at", result.Output);
        Assert.Single(Simulation.World.Roads.Nodes);
    }
}
