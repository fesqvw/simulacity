using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Land;

namespace Simulacity.Tests;

public class SimulationTechniqueTests
{
    private sealed class RecordingTechnique : ISimulationTechnique
    {
        public List<(World World, double DeltaSeconds)> Calls { get; } = [];

        public void Step(World world, double deltaSeconds) => Calls.Add((world, deltaSeconds));
    }

    [Fact]
    public void A_tick_is_one_second()
    {
        Assert.Equal(1.0, Simulation.TickSeconds);
    }

    [Fact]
    public void Each_step_calls_the_technique_once_with_the_world_and_the_tick_length()
    {
        var world = new World(new LandGrid(4, 4, 10));
        var technique = new RecordingTechnique();
        var simulation = new Simulation(world, technique);

        simulation.Step();
        simulation.Step();

        Assert.Same(technique, simulation.Technique);
        Assert.Equal(2, technique.Calls.Count);
        Assert.All(technique.Calls, call =>
        {
            Assert.Same(world, call.World);
            Assert.Equal(Simulation.TickSeconds, call.DeltaSeconds);
        });
        Assert.Equal(2, simulation.Tick);
    }

    [Fact]
    public void Elapsed_time_is_ticks_times_the_tick_length()
    {
        var simulation = new Simulation(new World(new LandGrid(4, 4, 10)));

        for (int i = 0; i < 5; i++)
        {
            simulation.Step();
        }

        Assert.Equal(5 * Simulation.TickSeconds, simulation.ElapsedSeconds);
    }

    [Fact]
    public void A_simulation_uses_the_agent_technique_by_default()
    {
        var simulation = new Simulation(new World(new LandGrid(4, 4, 10)));

        Assert.IsType<AgentTechnique>(simulation.Technique);
        Assert.Empty(simulation.Agents);
    }

    [Fact]
    public void A_technique_is_required()
    {
        Assert.Throws<ArgumentNullException>(() => new Simulation(new World(new LandGrid(4, 4, 10)), null!));
        Assert.Throws<ArgumentNullException>(() => new Simulation(null!));
    }
}
