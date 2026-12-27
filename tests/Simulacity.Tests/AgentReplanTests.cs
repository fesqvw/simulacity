using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Agents under way when limits or roads change, or traffic jams (decision 0028).</summary>
public class AgentReplanTests
{
    private readonly World _world = new(new LandGrid(60, 60, 10));

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to).Segments[0].Id;

    private static void Step(AgentTechnique technique, World world, int count)
    {
        for (int i = 0; i < count; i++)
        {
            technique.Step(world, 1);
        }
    }

    private static Agent Vehicle(AgentTechnique technique, World world, NodeId from, NodeId to, double speed = 10)
    {
        Agent agent = technique.AddAgent(world, AgentKind.Vehicle, from, speed);
        Assert.True(technique.Send(world, agent, to));
        return agent;
    }

    /// <summary>A straight street a-b-c, with a longer way from b to c through d.</summary>
    private (NodeId A, NodeId B, NodeId C, SegmentId Straight, SegmentId Detour) Fork()
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100), d = Node(150, 150);
        Road(a, b);
        SegmentId straight = Road(b, c);
        SegmentId detour = Road(b, d);
        Road(d, c);
        return (a, b, c, straight, detour);
    }

    // ---- Speed limits -------------------------------------------------------------------------

    [Fact]
    public void A_vehicle_takes_another_way_when_a_limit_changes_under_way()
    {
        var (a, _, c, straight, detour) = Fork();
        var technique = Instant.Technique();
        Agent vehicle = Vehicle(technique, _world, a, c);
        Step(technique, _world, 2);
        Assert.Equal(straight, vehicle.Route!.Steps[1].Segment);

        _world.Roads.SetSpeedLimit(straight, 1);
        Step(technique, _world, 1);

        Assert.Equal(detour, vehicle.Route!.Steps[1].Segment);
        Assert.Equal(30, vehicle.Position.X, 6); // Still on its first segment, and not held up.

        _world.Roads.SetSpeedLimit(straight, null);
        Step(technique, _world, 1);

        Assert.Equal(straight, vehicle.Route!.Steps[1].Segment);
    }

    [Theory]
    [InlineData(0)] // Sent, and not stepped yet.
    [InlineData(1)] // Queued off the road behind another.
    public void A_vehicle_not_on_the_road_yet_chooses_its_way_again_from_the_start(int steps)
    {
        var (a, _, c, straight, _) = Fork();
        NodeId e = Node(100, 40);
        Road(a, e);
        Road(e, c);
        Road(a, Node(0, 180)); // Makes the start a junction, where the second waits off the road.
        var technique = new AgentTechnique();
        Vehicle(technique, _world, a, c);
        Agent second = Vehicle(technique, _world, a, c);
        Step(technique, _world, steps);
        Assert.Equal(0, second.DistanceOnStep);
        Assert.Equal(straight, second.Route!.Steps[1].Segment);

        _world.Roads.SetSpeedLimit(straight, 1);
        Step(technique, _world, 1);

        // Straight off the other way, rather than up the first road and back again.
        Assert.Equal(e, second.Route!.Steps[0].To);
        Assert.Equal(c, second.Route!.End);
    }

    // ---- Split segments -----------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_agent_stays_put_on_a_road_split_more_than_once(bool westward)
    {
        NodeId west = Node(0, 100), east = Node(100, 100);
        Road(west, east);
        var technique = Instant.Technique();
        Agent agent = Vehicle(technique, _world, westward ? east : west, westward ? west : east);
        Step(technique, _world, 4);
        double x = westward ? 60 : 40;

        _world.AddRoad(Node(20, 50), Node(20, 150));
        _world.AddRoad(Node(70, 50), Node(70, 150));
        _world.AddRoad(Node(50, 50), Node(50, 150));
        Step(technique, _world, 1);

        Assert.Equal(x + (westward ? -10 : 10), agent.Position.X, 6);
        Assert.True(agent.Route!.IsValidIn(_world.Roads, agent.StepIndex));
        Step(technique, _world, 5);
        Assert.Equal(AgentState.Arrived, agent.State);
    }

    [Fact]
    public void Sending_an_agent_on_a_split_road_finishes_the_piece_it_is_on()
    {
        NodeId west = Node(0, 100), east = Node(100, 100);
        Road(west, east);
        var technique = Instant.Technique();
        Agent agent = Vehicle(technique, _world, west, east);
        Step(technique, _world, 4);
        _world.AddRoad(Node(70, 50), Node(70, 150));

        Assert.True(technique.Send(_world, agent, west));

        Assert.Equal(40, agent.Position.X, 6);
        Step(technique, _world, 1);
        Assert.Equal(50, agent.Position.X, 6);
    }

    [Fact]
    public void An_agent_stops_short_when_the_piece_ahead_of_it_is_removed()
    {
        NodeId west = Node(0, 100), east = Node(100, 100);
        Road(west, east);
        var technique = Instant.Technique();
        Agent agent = Vehicle(technique, _world, west, east);
        Step(technique, _world, 4);

        RoadAddition crossing = _world.AddRoad(Node(70, 50), Node(70, 150));
        _world.Roads.RemoveSegment(crossing.Splits.Single().Pieces[1].Id);
        Step(technique, _world, 1);

        Assert.Equal(50, agent.Position.X, 6);
        Step(technique, _world, 5);
        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(70, agent.Position.X, 6);
    }

    // ---- Jams ---------------------------------------------------------------------------------

    [Fact]
    public void A_vehicle_held_by_a_stalled_one_ahead_goes_round_it()
    {
        var (a, b, c, straight, detour) = Fork();
        var technique = Instant.Technique();
        Agent stalled = Vehicle(technique, _world, b, c, speed: 0);
        stalled.DistanceOnStep = 5; // On the road just past the junction.
        Agent vehicle = Vehicle(technique, _world, a, c);

        Step(technique, _world, 42);
        Assert.Equal(AgentState.Travelling, vehicle.State);
        Assert.Equal(detour, vehicle.Route!.Steps[1].Segment);
        Step(technique, _world, 30);

        Assert.Equal(AgentState.Arrived, vehicle.State);
        Assert.Equal(AgentState.Travelling, stalled.State);
        Assert.Equal(straight, stalled.Route!.Steps[0].Segment);
    }

    [Fact]
    public void A_vehicle_with_no_way_round_gives_up()
    {
        NodeId a = Node(0, 100), b = Node(100, 100), c = Node(200, 100);
        Road(a, b);
        Road(b, c);
        var technique = Instant.Technique();
        Vehicle(technique, _world, b, c, speed: 0);
        Agent vehicle = Vehicle(technique, _world, a, c);

        Step(technique, _world, 125);
        Assert.False(vehicle.GaveUp);
        Assert.True(vehicle.WaitingSeconds > 100);
        Step(technique, _world, 10);

        Assert.True(vehicle.GaveUp);
        Assert.Equal(AgentState.Idle, vehicle.State);
        Assert.Equal(b, vehicle.Node);
        Assert.True(technique.Send(_world, vehicle, a));
        Assert.False(vehicle.GaveUp);
    }

    /// <summary>
    /// Six roads of 13 m in a ring, each with two vehicles the minimum spacing apart, all wanting the
    /// node two along from where their road starts.
    /// </summary>
    private List<Agent> FullRing(AgentTechnique technique)
    {
        NodeId[] ring = [.. Enumerable.Range(0, 6).Select(i =>
            Node(100 + (13 * Math.Cos(i * Math.PI / 3)), 100 + (13 * Math.Sin(i * Math.PI / 3))))];
        for (int i = 0; i < 6; i++)
        {
            Road(ring[i], ring[(i + 1) % 6]);
        }

        var vehicles = new List<Agent>();
        for (int i = 0; i < 12; i++)
        {
            Agent agent = Vehicle(technique, _world, ring[i / 2], ring[((i / 2) + 2) % 6]);
            agent.DistanceOnStep = i % 2 * technique.Options.MinimumSpacing;
            vehicles.Add(agent);
        }

        return vehicles;
    }

    [Theory]
    [InlineData(double.PositiveInfinity, double.PositiveInfinity, false)]
    [InlineData(30, double.PositiveInfinity, true)]
    [InlineData(double.PositiveInfinity, 120, true)]
    public void A_full_ring_clears_by_going_round_or_giving_up(double reroute, double giveUp, bool clears)
    {
        var technique = new AgentTechnique(Instant.With(reroute: reroute, giveUp: giveUp));
        List<Agent> vehicles = FullRing(technique);

        Step(technique, _world, 400);

        Assert.Equal(clears, vehicles.All(v => v.State != AgentState.Travelling));
        if (double.IsFinite(giveUp))
        {
            Assert.InRange(vehicles.Count(v => v.GaveUp), 1, 3);
        }
    }

    [Fact]
    public void The_waiting_times_must_be_above_zero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { RerouteAfterSeconds = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { GiveUpAfterSeconds = double.NaN }));
    }
}
