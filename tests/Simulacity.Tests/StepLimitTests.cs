using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>'step' can't be stopped with Ctrl+C, so a mistyped count must be refused.</summary>
public class StepLimitTests
{
    [Theory]
    [InlineData("step 86401")]
    [InlineData("step 100000000000")]
    public async Task StepRefusesMoreThanADayAtOnce(string command)
    {
        var interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(2, 2, 10))), new RecordingPublisher());

        CommandResult result = await interpreter.ExecuteAsync(command);

        Assert.False(result.Succeeded);
        Assert.Contains("86400", result.Output, StringComparison.Ordinal);
        Assert.Equal(0, interpreter.Simulation.Tick);
    }

    [Fact]
    public async Task StepTakesADayAtOnce()
    {
        var interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(2, 2, 10))), new RecordingPublisher());

        Assert.True((await interpreter.ExecuteAsync("step 86400")).Succeeded);
        Assert.Equal(86400, interpreter.Simulation.Tick);
    }
}
