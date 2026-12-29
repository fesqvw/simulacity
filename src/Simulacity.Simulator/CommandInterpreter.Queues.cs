using Simulacity.Core;
using Simulacity.Core.Agents;

namespace Simulacity.Simulator;

public sealed partial class CommandInterpreter
{
    /// <summary>
    /// A simulation as the simulator runs it: its vehicles choose ways that go round queues (decision 0069).
    /// </summary>
    internal static Simulation NewSimulation(World world) =>
        new(world, new AgentTechnique(new AgentOptions { QueueDelaySeconds = AgentOptions.DefaultQueueDelaySeconds }));
}
