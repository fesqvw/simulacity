using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>The road a vehicle has just left may be removed; only the way ahead of it is kept up to date.</summary>
public class RoadBehindRemovedTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to).Segments[0].Id;

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // With a junction at the node, which it finds itself in.
    public void A_vehicle_at_the_very_start_of_a_road_carries_on_when_the_one_behind_is_removed(bool junction)
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100);
        SegmentId behind = Road(a, b);
        Road(b, c);
        if (junction)
        {
            Road(b, Node(100, 200));
            Road(b, Node(100, 20));
        }

        var technique = Instant.Technique();
        Agent vehicle = technique.AddAgent(_world, AgentKind.Vehicle, a, 10);
        Assert.True(technique.Send(_world, vehicle, c));
        for (int i = 0; i < 10; i++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(1, vehicle.StepIndex);
        Assert.Equal(0, vehicle.DistanceOnStep, 6);

        _world.Roads.RemoveSegment(behind);
        for (int i = 0; i < 10; i++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(AgentState.Arrived, vehicle.State);
        Assert.Equal(c, vehicle.Node);
    }

    [Fact]
    public void A_vehicle_at_the_very_start_of_a_road_carries_on_when_the_one_behind_is_split()
    {
        NodeId a = Node(100, 100), b = Node(200, 100), c = Node(400, 100);
        SegmentId behind = Road(a, b);
        Road(b, c);
        var technique = Instant.Technique();
        Agent vehicle = technique.AddAgent(_world, AgentKind.Vehicle, a, 10);
        Assert.True(technique.Send(_world, vehicle, c));
        for (int i = 0; i < 10; i++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(1, vehicle.StepIndex);
        Assert.Equal(0, vehicle.DistanceOnStep, 6);

        Road(Node(150, 50), Node(150, 150));
        Assert.False(_world.Roads.ContainsSegment(behind));
        for (int i = 0; i < 30; i++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(AgentState.Arrived, vehicle.State);
        Assert.Equal(c, vehicle.Node);
    }
}
