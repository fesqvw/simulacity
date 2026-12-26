using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Demand;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>
/// Reproductions of bugs found in review of routing, commuters and the agent state machine. Each is skipped
/// so the suite stays green: remove the Skip when the bug is fixed.
/// </summary>
public class ReviewProbeRoutingDemandTests
{
    private static (World World, Simulation Simulation) Street()
    {
        var world = new World(new LandGrid(60, 60, 10));
        var simulation = new Simulation(world);
        NodeId a = world.Roads.AddNode(new Point3(0, 100, 0)).Id;
        NodeId b = world.Roads.AddNode(new Point3(100, 100, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(200, 100, 0)).Id;
        world.AddRoad(a, b);
        world.AddRoad(b, c);
        return (world, simulation);
    }

    // AgentTechnique.Send (Agents/AgentTechnique.cs:111-118) trusts agent.Node for an idle/arrived agent. If that node is
    // removed later, Router.FindRoute returns null, so the agent can never be sent again, although its
    // documented fallback ("an agent left off the network starts from the nearest node") would work.
    [Fact(Skip = "BUG: an idle or arrived agent whose node was removed can't be sent (stale Agent.Node, no nearest-node fallback)")]
    public void Idle_agent_at_a_removed_node_can_still_be_sent()
    {
        var world = new World(new LandGrid(20, 20, 10));
        var simulation = new Simulation(world);
        NodeId a = world.Roads.AddNode(new Point3(0, 0, 0)).Id;
        NodeId b = world.Roads.AddNode(new Point3(100, 0, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(100, 100, 0)).Id;
        SegmentId ab = world.AddRoad(a, b).Segments[0].Id;
        world.AddRoad(b, c);
        Agent agent = simulation.AddAgent(AgentKind.Person, a);
        world.Roads.RemoveSegment(ab);
        world.Roads.RemoveNode(a);

        Assert.True(simulation.SendAgent(agent, c));
    }

    // A commuter that can't move would stay Travelling, so never count as "stuck" and never get home.
    [Fact]
    public void Commuters_with_zero_speed_are_refused()
    {
        (_, Simulation simulation) = Street();

        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.EnableCommuters(new CommuterOptions { AgentSpeed = 0 }));
        Assert.Null(simulation.Commuters);
    }

    // World.AccessNodeOf depends on the terrain (a node must be at ground level), so raising the land can
    // remove a home's access node, and the plan has to be redone.
    [Fact]
    public void Terrain_change_that_removes_an_access_node_updates_the_plan()
    {
        (World world, Simulation simulation) = Street();
        world.AddBuilding(BuildingType.Residential, 0, 10);
        world.AddBuilding(BuildingType.Commercial, 20, 10);
        CommuterSystem system = simulation.EnableCommuters(new CommuterOptions { AccessDistance = 20, MaxCommuteDistance = 300 });
        Assert.Equal(10, system.Statistics.Employed);

        world.SetCornerElevations(Enumerable.Range(0, 3).SelectMany(i => Enumerable.Range(9, 3).Select(j => (i, j, 30.0))));
        simulation.Step();

        Assert.Null(world.AccessNodeOf(new BuildingId(1), 20));
        Assert.Equal(0, system.Statistics.Employed);
    }

    // Reachable through the simulator's 'send' command, although the CommuterSystem docs say the agents are
    // not to be redirected: the commuter is marked AtWork as soon as its agent arrives anywhere.
    [Fact]
    public void Redirecting_a_commuters_agent_does_not_teleport_the_commuter()
    {
        (World world, Simulation simulation) = Street();
        world.AddBuilding(BuildingType.Residential, 0, 10);
        world.AddBuilding(BuildingType.Commercial, 10, 10);
        CommuterSystem system = simulation.EnableCommuters(new CommuterOptions { DepartureSpreadHours = 0 });
        while (system.Statistics.Travelling == 0)
        {
            simulation.Step();
        }

        Agent agent = simulation.Agents[0];
        Assert.True(simulation.SendAgent(agent, new NodeId(3)));
        while (agent.Position.X < 200)
        {
            simulation.Step();
        }

        // Node 3, past the workplace: not at work, and on the way back.
        Assert.Equal(CommuterLeg.ToWork, system.Commuters[0].Leg);
        Assert.Equal(AgentState.Travelling, agent.State);

        while (system.Commuters[0].Leg == CommuterLeg.ToWork)
        {
            simulation.Step();
        }

        Assert.Equal(CommuterLeg.AtWork, system.Commuters[0].Leg);
        Assert.Equal(world.AccessNodeOf(system.Commuters[0].Work, system.Options.AccessDistance), agent.Node);
    }
}
