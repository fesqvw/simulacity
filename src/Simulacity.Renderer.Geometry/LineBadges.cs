using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// Which line's colour and name each agent is drawn with. They are kept after an agent has left the snapshots,
/// since it is drawn a little longer than that (decision 0033).
/// </summary>
public sealed class LineBadges
{
    private readonly Dictionary<int, (int Colour, string Name)> _of = [];

    /// <summary>Learns the lines of the agents in a snapshot, and forgets those of agents on none.</summary>
    public void Take(SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Dictionary<int, LineSnapshot> lines = snapshot.Transit.Lines.ToDictionary(line => line.Id);
        foreach (AgentSnapshot agent in snapshot.Agents)
        {
            if (agent.Line is { } id && lines.TryGetValue(id, out LineSnapshot? line))
            {
                _of[agent.Id] = (line.Colour, line.Name);
            }
            else
            {
                // IDs start again in a new world.
                _of.Remove(agent.Id);
            }
        }
    }

    /// <summary>The colour, from a renderer's set, and name of an agent's line, if it has one.</summary>
    public bool TryGet(int agent, out (int Colour, string Name) line) => _of.TryGetValue(agent, out line);
}
