using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Land;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>For tests of the simulator's commands: an interpreter on an empty map, and what it publishes.</summary>
public abstract class InterpreterTest
{
    private protected readonly RecordingPublisher _publisher = new();
    private protected readonly CommandInterpreter _interpreter;

    protected InterpreterTest(
        int width, int height, Func<TimeSpan, CancellationToken, Task>? delay = null, ISimulationTechnique? technique = null) =>
        _interpreter = new CommandInterpreter(
            new Simulation(new World(new LandGrid(width, height, 10)), technique ?? Instant.Technique()), _publisher, delay);

    private protected Simulation Simulation => _interpreter.Simulation;

    private protected World World => _interpreter.Simulation.World;

    /// <summary>Runs commands that must all succeed, and returns the last one's result.</summary>
    private protected async Task<CommandResult> RunAllAsync(params string[] lines)
    {
        CommandResult result = default;
        foreach (string line in lines)
        {
            result = await _interpreter.ExecuteAsync(line);
            Assert.True(result.Succeeded, $"{line}: {result.Output}");
        }

        return result;
    }
}
