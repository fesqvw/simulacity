using Simulacity.Core.Agents;
using Simulacity.Core.Roads;

namespace Simulacity.Core;

/// <summary>
/// The simulation itself: it owns the <see cref="World"/> and one <see cref="ISimulationTechnique"/>,
/// and advances the technique on every tick (decision 0008). Unless told otherwise the technique is
/// the agent-based one, <see cref="AgentTechnique"/>.
/// </summary>
/// <remarks>
/// This project must not depend on Godot, on a renderer, or on a transport (decisions 0003 and 0005).
/// </remarks>
public sealed class Simulation
{
    /// <summary>
    /// How much simulated time one tick covers, in seconds (decision 0017). It is a constant so that
    /// results don't depend on how often the front end happens to call <see cref="Step"/>.
    /// </summary>
    public const double TickSeconds = 1.0;

    /// <summary>Creates a simulation of a world, using the agent-based technique.</summary>
    public Simulation(World world)
        : this(world, new AgentTechnique())
    {
    }

    /// <summary>Creates a simulation of a world, using the given technique.</summary>
    public Simulation(World world, ISimulationTechnique technique)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        Technique = technique ?? throw new ArgumentNullException(nameof(technique));
    }

    /// <summary>The city being simulated.</summary>
    public World World { get; }

    /// <summary>The technique that advances the world on each tick.</summary>
    public ISimulationTechnique Technique { get; }

    /// <summary>The number of steps simulated so far.</summary>
    public long Tick { get; private set; }

    /// <summary>The simulated time so far, in seconds.</summary>
    public double ElapsedSeconds => Tick * TickSeconds;

    /// <summary>The agents, in ID order. Empty if the technique isn't agent-based.</summary>
    public IReadOnlyList<Agent> Agents => Technique is AgentTechnique agents ? agents.Agents : [];

    /// <summary>Advances the simulation by one tick of <see cref="TickSeconds"/> seconds.</summary>
    public void Step()
    {
        Technique.Step(World, TickSeconds);
        Tick++;
    }

    /// <summary>Puts a new, idle agent at a node (see <see cref="AgentTechnique.AddAgent"/>).</summary>
    /// <exception cref="InvalidOperationException">The technique isn't agent-based.</exception>
    /// <exception cref="ArgumentException">There is no such node.</exception>
    public Agent AddAgent(AgentKind kind, NodeId at, double? speed = null) =>
        AgentTechniqueOrThrow().AddAgent(World, kind, at, speed);

    /// <summary>
    /// Sends an agent to a node along the shortest route (see <see cref="AgentTechnique.Send"/>).
    /// </summary>
    /// <returns><see langword="true"/> if the agent is on its way; <see langword="false"/> if there is no route.</returns>
    /// <exception cref="InvalidOperationException">The technique isn't agent-based.</exception>
    public bool SendAgent(Agent agent, NodeId destination) =>
        AgentTechniqueOrThrow().Send(World, agent, destination);

    private AgentTechnique AgentTechniqueOrThrow() =>
        Technique as AgentTechnique ?? throw new InvalidOperationException("This simulation doesn't use the agent-based technique.");
}
