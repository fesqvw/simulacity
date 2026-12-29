using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Routes that go round queues (decision 0069).</summary>
public class QueueRoutingTests
{
    private readonly World _world = new(new LandGrid(100, 100, 10));
    private readonly NodeId _from, _near, _far, _beyond;
    private readonly SegmentId _direct;

    // A road 600 m long with an arm off its far end, and a way round it that is about 50 m longer.
    public QueueRoutingTests()
    {
        _from = Node(0, 100);
        _near = Node(200, 100);
        _far = Node(800, 100);
        _beyond = Node(900, 100);
        NodeId round = Node(500, 230);
        _world.AddRoad(_from, _near);
        _direct = _world.AddRoad(_near, _far).Segments[0].Id;
        _world.AddRoad(_far, _beyond);
        _world.AddRoad(_near, round);
        _world.AddRoad(round, _far);
    }

    [Theory]
    [InlineData(AgentOptions.DefaultQueueDelaySeconds, false)]
    [InlineData(0, true)]
    public void A_new_trip_goes_round_a_queue_only_where_asked_to(double delay, bool direct)
    {
        var technique = new AgentTechnique(new AgentOptions { QueueDelaySeconds = delay });
        Queue(technique);

        Agent car = Send(technique, _from, _beyond);

        Assert.Equal(direct, Takes(car, _direct));
    }

    [Fact]
    public void One_under_way_goes_round_a_queue_that_has_formed_since_it_set_off()
    {
        var technique = new AgentTechnique(new AgentOptions { QueueDelaySeconds = AgentOptions.DefaultQueueDelaySeconds });
        Agent? car = null;
        Queue(technique, () =>
        {
            car = technique.AddAgent(_world, AgentKind.Vehicle, _from, 3);
            Assert.True(technique.Send(_world, car, _beyond));
            Assert.True(Takes(car, _direct));
        });

        // It looks again once a minute, and is still short of the fork when it does.
        Step(technique, 30);

        Assert.False(Takes(car!, _direct));
    }

    // Stops a vehicle part way along the long road, with another waiting behind it.
    private void Queue(AgentTechnique technique, Action? meanwhile = null)
    {
        Agent stopped = technique.AddAgent(_world, AgentKind.Vehicle, _near, 0);
        Assert.True(technique.Send(_world, stopped, _beyond));
        stopped.Speed = 10;
        Step(technique, 20);
        stopped.Speed = 0;
        Send(technique, _near, _beyond);
        meanwhile?.Invoke();
        Step(technique, 30);
    }

    private void Step(AgentTechnique technique, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            technique.Step(_world, 1);
        }
    }

    private Agent Send(AgentTechnique technique, NodeId from, NodeId to)
    {
        Agent agent = technique.AddAgent(_world, AgentKind.Vehicle, from);
        Assert.True(technique.Send(_world, agent, to));
        return agent;
    }

    private static bool Takes(Agent agent, SegmentId segment) => agent.Route!.Steps.Any(step => step.Segment == segment);

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;
}
