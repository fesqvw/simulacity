using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Vehicles that have yet to get on to the road (decision 0043).</summary>
public class SettingOffTests
{
    [Fact]
    public void A_long_queue_to_set_off_from_a_junction_is_waited_out_rather_than_given_up()
    {
        var world = new World(new LandGrid(100, 100, 10));
        NodeId centre = world.Roads.AddNode(new Point3(500, 500, 0)).Id;
        NodeId west = world.Roads.AddNode(new Point3(300, 500, 0)).Id;
        NodeId east = world.Roads.AddNode(new Point3(700, 500, 0)).Id;
        NodeId north = world.Roads.AddNode(new Point3(500, 700, 0)).Id;
        foreach (NodeId end in new[] { west, east, north })
        {
            world.AddRoad(centre, end);
        }

        var technique = new AgentTechnique(new AgentOptions { GiveUpAfterSeconds = 30 });
        var vehicles = new List<Agent>();
        for (int i = 0; i < 60; i++)
        {
            Agent agent = technique.AddAgent(world, AgentKind.Vehicle, centre);
            technique.Send(world, agent, east);
            vehicles.Add(agent);
        }

        double longest = 0;
        for (int tick = 0; tick < 600; tick++)
        {
            technique.Step(world, 1);
            longest = Math.Max(longest, vehicles.Max(v => v.WaitingSeconds));
        }

        Assert.True(longest > 30, $"Nobody waited longer than {longest} s.");
        Assert.All(vehicles, v => Assert.Equal(AgentState.Arrived, v.State));
    }
}
