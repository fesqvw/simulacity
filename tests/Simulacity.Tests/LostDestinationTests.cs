using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>A vehicle whose destination has been removed idles; it hasn't arrived (decisions 0017 and 0045).</summary>
public class LostDestinationTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly AgentTechnique _technique = Instant.Technique();

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to).Segments[0].Id;

    private void Step(int count)
    {
        for (int i = 0; i < count; i++)
        {
            _technique.Step(_world, 1);
        }
    }

    [Theory]
    [InlineData(0)] // Before it sets off.
    [InlineData(2)] // Under way on an earlier road.
    public void A_point_on_a_removed_road_is_not_arrived_at_by_way_of_its_far_end(int steps)
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100), d = Node(150, 150);
        Road(a, b);
        SegmentId last = Road(b, c);
        Road(b, d);
        Road(d, c);
        Agent vehicle = _technique.AddAgent(_world, AgentKind.Vehicle, a, 10);
        Assert.True(_technique.Send(_world, vehicle, new RoadPoint(last, 60)));
        Step(steps);

        _world.Roads.RemoveSegment(last);
        Step(60);

        Assert.Equal(AgentState.Idle, vehicle.State);
    }

    [Fact]
    public void A_vehicle_cut_off_and_then_losing_its_own_road_has_not_arrived()
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100);
        SegmentId first = Road(a, b);
        SegmentId second = Road(b, c);
        NodeId d = Node(50, 150);
        Road(a, d);
        Road(d, b); // Another way to b, which is not where it was going.
        Agent vehicle = _technique.AddAgent(_world, AgentKind.Vehicle, a, 10);
        Assert.True(_technique.Send(_world, vehicle, c));
        Step(2);
        _world.Roads.RemoveSegment(second);
        Step(1);

        _world.Roads.RemoveSegment(first);
        Step(60);

        Assert.Equal(AgentState.Idle, vehicle.State);
    }

    [Theory]
    [InlineData(0)] // Waiting to pull out.
    [InlineData(2)]
    public void A_vehicle_left_with_no_road_at_all_keeps_nothing_of_its_trip(int steps)
    {
        NodeId a = Node(0, 100), b = Node(100, 100);
        SegmentId road = Road(a, b);
        Agent vehicle = _technique.AddAgent(_world, AgentKind.Vehicle, new RoadPoint(road, 10), 10);
        Assert.True(_technique.Send(_world, vehicle, new RoadPoint(road, 90)));
        Step(steps);

        _world.Roads.RemoveSegment(road);
        _world.Roads.RemoveNode(a);
        _world.Roads.RemoveNode(b);
        Step(1);

        Assert.Equal(AgentState.Idle, vehicle.State);
        Assert.Null(vehicle.Route);
        Assert.Null(vehicle.Goal);
        Assert.False(vehicle.IsPullingOut);
    }

    [Fact]
    public void A_train_cannot_be_put_beside_a_road()
    {
        SegmentId road = Road(Node(0, 100), Node(100, 100));

        Assert.Throws<ArgumentException>(() => _technique.AddAgent(_world, AgentKind.Train, new RoadPoint(road, 50)));
    }
}
