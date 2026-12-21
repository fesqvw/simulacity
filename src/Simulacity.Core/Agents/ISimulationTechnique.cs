namespace Simulacity.Core.Agents;

/// <summary>
/// A way of simulating the city (decision 0008): something that advances the shared
/// <see cref="World"/> by one step. Kept minimal until a second technique exists.
/// </summary>
public interface ISimulationTechnique
{
    /// <summary>Advances the world by <paramref name="deltaSeconds"/> seconds of simulated time.</summary>
    void Step(World world, double deltaSeconds);
}
