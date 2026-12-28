using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Commuters on roads where vehicles queue (decisions 0020 and 0021).</summary>
public class CommuterQueueTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly Simulation _simulation;
    private readonly CommuterSystem _commuters;

    public CommuterQueueTests()
    {
        _simulation = Instant.Simulation(_world);
        NodeId[] nodes = [.. Enumerable.Range(0, 3).Select(i => _world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
        _world.AddRoad(nodes[0], nodes[1]);
        _world.AddRoad(nodes[1], nodes[2]);

        // One home of 20 residents at node 0, and 20 jobs at node 2. A commuter for every resident, all leaving at 07:00.
        _world.AddBuilding(BuildingType.Residential, 0, 10);
        _world.AddBuilding(BuildingType.Commercial, 20, 10);
        _world.AddBuilding(BuildingType.Commercial, 20, 11);
        _commuters = _simulation.EnableCommuters(new CommuterOptions
            {
                ResidentsPerAgent = 1, DepartureSpreadHours = 0, Modes = TravelModes.Car, DayLengthSeconds = 1440, StartHour = 6,
            });
    }

    private void StepUntil(Func<bool> condition, int limit = 3000)
    {
        for (int i = 0; i < limit; i++)
        {
            if (condition())
            {
                return;
            }

            _simulation.Step();
        }

        throw new Xunit.Sdk.XunitException("The condition didn't come true in time.");
    }

    private static int Travelling(Commuter commuter) => commuter.Agent is { State: AgentState.Travelling } ? 1 : 0;

    [Fact]
    public void Commuters_who_leave_the_same_home_at_the_same_moment_queue_up_and_all_get_to_work()
    {
        Assert.Equal(20, _commuters.Commuters.Count);

        StepUntil(() => _simulation.Agents.Count > 0);

        // Everyone is out on the road together, still travelling, spaced out along it.
        Assert.Equal(20, _simulation.Agents.Count);
        Assert.Equal(20, _commuters.Commuters.Sum(Travelling));

        // Twenty cars starting on the same spot take about 10 ticks to string out; after that none may be closer than the spacing.
        double minimumGap = double.MaxValue;
        for (int tick = 0; tick < 400 && _commuters.Statistics.AtWork < 20; tick++)
        {
            _simulation.Step();
            if (tick < 12)
            {
                continue;
            }

            var onRoad = _simulation.Agents.Where(agent => agent.State == AgentState.Travelling).ToList();
            for (int i = 0; i < onRoad.Count; i++)
            {
                for (int j = i + 1; j < onRoad.Count; j++)
                {
                    if (onRoad[i].Position.X != onRoad[j].Position.X || onRoad[i].Position.Y != onRoad[j].Position.Y)
                    {
                        minimumGap = Math.Min(minimumGap, Math.Abs(onRoad[i].Position.X - onRoad[j].Position.X));
                    }
                }
            }
        }

        Assert.Equal(20, _commuters.Statistics.AtWork);
        Assert.Empty(_simulation.Agents);
        Assert.True(minimumGap < double.MaxValue, "No two commuters were ever on the road together after they had strung out.");
        Assert.True(minimumGap >= AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap - 1e-6, $"The closest two commuters got was {minimumGap:F3} m.");
    }

    [Fact]
    public void A_commuter_waiting_in_a_queue_is_not_stuck()
    {
        StepUntil(() => _simulation.Agents.Count > 0);
        Agent leader = _simulation.Agents[0];
        leader.Speed = 0;

        // Almost the two hours commuters keep trying for before being put back home, and short of when vehicles give up.
        for (int tick = 0; tick < 100; tick++)
        {
            _simulation.Step();
        }

        Assert.Equal(20, _simulation.Agents.Count);
        Assert.Equal(20, _commuters.Commuters.Sum(Travelling));
        Assert.All(_commuters.Commuters, commuter => Assert.Equal(CommuterLeg.ToWork, commuter.Leg));
        Assert.Contains(_simulation.Agents, agent => agent.IsBlocked);

        // When the road clears, they all get to work.
        leader.Speed = Agent.DefaultVehicleSpeed;
        StepUntil(() => _commuters.Statistics.AtWork == 20, 1000);
        Assert.Empty(_simulation.Agents);
    }

    [Fact]
    public void Commuters_who_give_up_on_a_jam_are_put_back_home()
    {
        // Those still waiting outside home behind the one that stands are in nobody's way, so they are ten times as
        // patient (decision 0043): a short patience keeps this within the day.
        var simulation = new Simulation(_world, new AgentTechnique(Instant.With(giveUp: 30)));
        CommuterSystem commuters = simulation.EnableCommuters(
            new CommuterOptions
            {
                ResidentsPerAgent = 1, DepartureSpreadHours = 0, Modes = TravelModes.Car, DayLengthSeconds = 1440, StartHour = 6,
            });
        while (simulation.Agents.Count == 0)
        {
            simulation.Step();
        }

        Agent leader = simulation.Agents[0];
        leader.Speed = 0;

        // Long enough for the other nineteen to give up one at a time, well within the same day.
        for (int tick = 0; tick < 600; tick++)
        {
            simulation.Step();
        }

        Assert.Same(leader, Assert.Single(simulation.Agents));
        Assert.Equal(19, commuters.Statistics.AtHome);
    }
}
