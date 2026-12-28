using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Moving vehicles across nodes: order, merging and blocked flags (decision 0024).</summary>
public class VehicleMovementTests
{
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly AgentTechnique _technique = Instant.Technique();

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to, pavements: Pavements.None).Segments.Single().Id;

    private Agent Drive(NodeId from, NodeId to, double speed, double at = 0)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from, speed);
        Assert.True(_technique.Send(_world, agent, to));
        agent.DistanceOnStep = at;
        return agent;
    }

    // Two 100 m feeders, from the west and the north, into a road east.
    private (NodeId West, NodeId North, NodeId Junction, NodeId East) Junction()
    {
        NodeId w = Node(0, 400), n = Node(100, 500), c = Node(100, 400), e = Node(300, 400);
        Road(w, c);
        Road(n, c);
        Road(c, e);
        return (w, n, c, e);
    }

    // How far a vehicle still has to the junction, negative once it is past.
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    private static double ToJunction(Agent agent) => agent.StepIndex == 0 ? 100 - agent.DistanceOnStep : -agent.DistanceOnStep;

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(100)]
    public void A_convoy_flows_freely_over_segments_of_any_length(double length)
    {
        NodeId[] nodes = [.. Enumerable.Range(0, (int)(600 / length) + 1).Select(i => Node(i * length, 100))];
        for (int i = 0; i + 1 < nodes.Length; i++)
        {
            Road(nodes[i], nodes[i + 1]);
        }

        // Each 8 m behind the one before, given by ID from the back so IDs don't help.
        List<Agent> convoy = [.. Enumerable.Range(0, 5).Select(i => Drive(nodes[0], nodes[^1], 2))];
        for (int i = 0; i < convoy.Count; i++)
        {
            convoy[i].DistanceOnStep = 0;
        }

        for (int tick = 0; tick < 30; tick++)
        {
            _technique.Step(_world, 4);
        }

        foreach (Agent agent in convoy)
        {
            agent.Speed = 14;
        }

        // By now they have strung out; from here nobody is in anybody's way.
        double[] before = [.. convoy.Select(a => a.Progress)];
        _technique.Step(_world, 0.5);

        for (int i = 0; i < convoy.Count; i++)
        {
            Assert.Equal(before[i] + 7, convoy[i].Progress, 6);
            Assert.False(convoy[i].IsBlocked);
        }
    }

    [Fact]
    public void A_merging_vehicle_waits_for_the_one_in_the_junction_and_follows_it_in()
    {
        var (w, n, _, e) = Junction();
        Agent slow = Drive(w, e, 0.5, at: 98.5);
        Agent fast = Drive(n, e, 12.5, at: 90);

        for (int tick = 0; tick < 40; tick++)
        {
            _technique.Step(_world, 1);
            bool slowInJunction = Math.Abs(ToJunction(slow)) < Radius;
            Assert.False(slowInJunction && Math.Abs(ToJunction(fast)) < Radius - 1e-6);
            Assert.True(fast.StepIndex == 0 || ToJunction(fast) - ToJunction(slow) >= Spacing - 1e-6);
        }

        Assert.Equal(1, slow.StepIndex);
        Assert.Equal(1, fast.StepIndex);
    }

    [Fact]
    public void A_merging_vehicle_that_can_get_well_clear_goes_past_the_waiting_one()
    {
        var (w, n, _, e) = Junction();
        Agent slow = Drive(w, e, 0.5, at: 95);
        Agent fast = Drive(n, e, 20, at: 90);

        _technique.Step(_world, 1);

        Assert.Equal(1, fast.StepIndex);
        Assert.False(fast.IsBlocked);
        Assert.True(ToJunction(slow) - ToJunction(fast) >= Spacing);
    }

    [Fact]
    public void A_stopped_vehicle_far_from_the_junction_does_not_hold_up_the_other_road()
    {
        var (w, n, _, e) = Junction();
        Drive(w, e, 0, at: 80);
        Agent other = Drive(n, e, 3, at: 98);

        _technique.Step(_world, 1);

        Assert.Equal(1, other.StepIndex);
        Assert.False(other.IsBlocked);
    }

    [Fact]
    public void Merging_past_a_short_segment_keeps_the_spacing()
    {
        // The feeders meet at c; the lane that matters is a second segment further on for the fast one.
        NodeId w = Node(0, 400), n = Node(100, 500), c = Node(100, 400), d = Node(102, 400), e = Node(300, 400);
        Road(w, c);
        Road(n, c);
        Road(c, d);
        Road(d, e);
        Agent slow = Drive(w, e, 0.5, at: 99);
        Agent fast = Drive(n, e, 12, at: 90);

        _technique.Step(_world, 1);

        Assert.Equal(0, fast.StepIndex);
        Assert.True((100 - fast.DistanceOnStep) - (100 - slow.DistanceOnStep) >= Spacing - 1e-6);
    }

    [Fact]
    public void Three_roads_merging_together_never_cut_in()
    {
        NodeId w = Node(0, 400), n = Node(100, 500), s = Node(100, 300), c = Node(100, 400), e = Node(300, 400);
        foreach (NodeId from in new[] { w, n, s })
        {
            Road(from, c);
        }

        Road(c, e);
        Agent[] cars = [Drive(w, e, 0.7, at: 97), Drive(n, e, 9, at: 92), Drive(s, e, 14, at: 85)];

        for (int tick = 0; tick < 400; tick++)
        {
            _technique.Step(_world, 1);
            Agent[] entered = [.. cars.Where(a => a.State == AgentState.Travelling && a.StepIndex == 1).OrderBy(a => a.DistanceOnStep)];
            for (int i = 1; i < entered.Length; i++)
            {
                Assert.True(entered[i].DistanceOnStep - entered[i - 1].DistanceOnStep >= Spacing - 1e-6);
            }
        }

        Assert.All(cars, a => Assert.Equal(AgentState.Arrived, a.State));
    }

    [Fact]
    public void A_vehicle_arriving_on_a_slower_last_segment_is_not_blocked()
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(104, 100);
        Road(a, b);
        _world.Roads.SetSpeedLimit(Road(b, c), 5);
        Agent car = Drive(a, c, 14, at: 95);

        _technique.Step(_world, 2);

        Assert.Equal(AgentState.Arrived, car.State);
        Assert.False(car.IsBlocked);
        Assert.Equal(4.5, car.CurrentSpeed, 6);
    }

    [Theory]
    [InlineData(AgentState.Idle)]
    [InlineData(AgentState.Arrived)]
    public void A_parked_agent_forgets_a_removed_node_and_can_be_sent_again(AgentState state)
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100);
        SegmentId ab = Road(a, b);
        Road(b, c);
        Agent car = _technique.AddAgent(_world, AgentKind.Vehicle, a, 14);
        if (state == AgentState.Arrived)
        {
            Assert.True(_technique.Send(_world, car, a));
        }

        Assert.Equal(state, car.State);
        _world.Roads.RemoveSegment(ab);
        _world.Roads.RemoveNode(a);
        _technique.Step(_world, 1);

        Assert.Null(car.Node);
        Assert.True(_technique.Send(_world, car, c));
        Assert.Equal(b, car.Route!.Start);
    }
}
