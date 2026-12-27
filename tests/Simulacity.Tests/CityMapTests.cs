using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Demand;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>The city district (<c>maps/city.txt</c>) loads cleanly and its rush hour flows.</summary>
public class CityMapTests
{
    private static readonly string CityPath = Path.Combine(AppContext.BaseDirectory, "maps", "city.txt");

    private readonly CommandInterpreter _interpreter =
        new(new Simulation(new World(new LandGrid(1, 1, 10))), new RecordingPublisher());

    private World World => _interpreter.Simulation.World;

    [Fact]
    public async Task Every_command_in_the_city_succeeds_and_it_has_signalled_and_priority_junctions()
    {
        await LoadAsync();

        NodeId[] junctions = [.. World.Roads.Nodes.Where(node => World.Roads.SegmentsAt(node.Id).Count >= 3).Select(node => node.Id)];
        Assert.True(junctions.Count(node => World.Roads.SignalAt(node) is not null) >= 8);
        Assert.Contains(junctions, node => World.Roads.SignalAt(node) is null);
        Assert.Contains(
            World.Roads.Segments.SelectMany(segment => World.StretchesOf(segment.Id)), stretch => stretch.Level == RoadLevel.Bridge);
        Assert.True(World.Roads.Segments.Select(segment => segment.SpeedLimit).Distinct().Count() >= 3);
    }

    [Fact]
    public async Task The_morning_rush_queues_at_the_lights_and_nobody_gets_stuck()
    {
        await LoadAsync();
        Simulation simulation = _interpreter.Simulation;
        Agent[] placed = [.. simulation.Agents];
        var seen = new HashSet<Agent>(placed);
        var standing = new Dictionary<Agent, int>();
        int longest = 0, mostStanding = 0;

        // Ten simulated minutes: from 06:00 until just before the evening departures at 17:00.
        for (int tick = 0; tick < 650; tick++)
        {
            simulation.Step();
            int now = 0;
            foreach (Agent agent in simulation.Agents)
            {
                seen.Add(agent);
                bool stands = agent is { Kind: AgentKind.Vehicle, State: AgentState.Travelling, Velocity: < 0.5 };
                standing[agent] = stands ? standing.GetValueOrDefault(agent) + 1 : 0;
                longest = Math.Max(longest, standing[agent]);
                now += stands ? 1 : 0;
            }

            mostStanding = Math.Max(mostStanding, now);
        }

        Assert.True(mostStanding >= 30, $"Only {mostStanding} vehicles ever stood at once.");
        Assert.True(longest < AgentOptions.DefaultGiveUpAfterSeconds, $"A vehicle stood for {longest} s.");
        Assert.DoesNotContain(seen, agent => agent.GaveUp);
        Assert.All(placed, agent => Assert.Equal(AgentState.Arrived, agent.State));

        CommuterStatistics commuters = simulation.Commuters!.Statistics;
        Assert.Equal(0, commuters.AtHome);
        Assert.True(commuters.AtWork >= commuters.Commuters * 0.9, $"{commuters.AtWork} of {commuters.Commuters} got to work.");
    }

    private async Task LoadAsync()
    {
        ScriptResult result = await _interpreter.RunScriptAsync(await File.ReadAllLinesAsync(CityPath), "city.txt");
        Assert.True(result.Succeeded, result.Message);
    }
}
