using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Turning back where there is no junction makes nobody stop dead (decision 0047).</summary>
public class TurningBackTests
{
    private readonly World _world = new(new LandGrid(50, 50, 10));
    private readonly AgentTechnique _technique = new();
    private readonly List<Agent> _agents = [];

    [Fact]
    public void One_going_straight_on_and_one_turning_back_into_its_lane_see_each_other()
    {
        // Whenever the two come to the node about together, whichever is nearer.
        foreach (double speed in new double[] { 2, 3, 4, 6 })
        {
            for (int delay = 0; delay < 100; delay++)
            {
                var test = new TurningBackTests();
                NodeId a = test.Node(0, 0), b = test.Node(200, 0), c = test.Node(400, 0);
                test._world.AddRoad(a, b);
                test._world.AddRoad(b, c);
                test.Send(a, c, speed);
                test.Run(delay);

                // Sent back while on its way, the other turns at the next node.
                Agent back = test.Send(c, a, 14);
                test.Run(1);
                Assert.True(test._technique.Send(test._world, back, c));
                test.Run(300);

                Assert.All(test._agents, agent => Assert.Equal(AgentState.Arrived, agent.State));
            }
        }
    }

    [Fact]
    public void A_new_limit_does_not_turn_one_back_too_close_and_fast_to_stop_for_what_is_there()
    {
        NodeId a = Node(0, 0), b = Node(300, 0), c = Node(320, 100), d = Node(0, 100);
        _world.AddRoad(a, b);
        SegmentId onward = _world.AddRoad(b, c).Segments[0].Id;
        _world.AddRoad(c, d);
        _world.AddRoad(d, a);

        Agent agent = Send(a, c, 14);
        Send(b, a, 0.2); // Crawls off the way back.
        while (agent.DistanceOnStep < 280)
        {
            Run(1);
        }

        // Now it would be quicker to go back the way it came.
        _world.Roads.SetSpeedLimit(onward, 1);
        Run(300);

        Assert.Equal(AgentState.Arrived, agent.State);
    }

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private Agent Send(NodeId from, NodeId to, double speed)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from, speed);
        Assert.True(_technique.Send(_world, agent, to));
        _agents.Add(agent);
        return agent;
    }

    private void Run(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            double[] before = [.. _agents.Select(agent => agent.Velocity)];
            bool[] travelling = [.. _agents.Select(agent => agent.State == AgentState.Travelling)];
            _technique.Step(_world, 1);
            for (int i = 0; i < before.Length; i++)
            {
                if (travelling[i] && _agents[i].State == AgentState.Travelling)
                {
                    double braked = before[i] - _agents[i].Velocity;
                    Assert.True(braked <= AgentOptions.DefaultDeceleration + 1e-6, $"a{_agents[i].Id.Value} braked {braked:F2} m/s in a step");
                }
            }
        }
    }
}
