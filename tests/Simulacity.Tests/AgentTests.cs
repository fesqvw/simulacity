using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

public class AgentTests
{
    private readonly World _world = new(new LandGrid(4, 4, 10));
    private readonly Simulation _simulation;

    // a(0,0) -ab- b(10,0) -bc- c(10,10) -cd- d(20,10): three segments of 10 m, 30 m in all.
    private readonly NodeId _a, _b, _c, _d;
    private readonly SegmentId _ab, _bc, _cd;

    public AgentTests()
    {
        _simulation = Instant.Simulation(_world);
        _a = Node(0, 0);
        _b = Node(10, 0);
        _c = Node(10, 10);
        _d = Node(20, 10);
        _ab = Segment(_a, _b);
        _bc = Segment(_b, _c);
        _cd = Segment(_c, _d);
    }

    private NodeId Node(double x, double y, double z = 0) => _world.Roads.AddNode(new Point3(x, y, z)).Id;

    private SegmentId Segment(NodeId from, NodeId to, params Point3[] via) =>
        _world.Roads.AddSegment(from, to, via.Length == 0 ? null : new PolylineShape(via)).Id;

    private Agent Send(NodeId from, NodeId to, double speed)
    {
        Agent agent = _simulation.AddAgent(AgentKind.Vehicle, from, speed);
        Assert.True(_simulation.SendAgent(agent, to));
        return agent;
    }

    [Fact]
    public void A_new_agent_is_idle_at_its_node()
    {
        Agent agent = _simulation.AddAgent(AgentKind.Person, _b);

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_b, agent.Node);
        // On the pavement, at the inside corner of the two roads there (decision 0049).
        Assert.Equal(4.8, agent.Position.X, 9);
        Assert.Equal(5.2, agent.Position.Y, 9);
        Assert.Null(agent.Route);
        Assert.Null(agent.Destination);
        Assert.Equal(AgentKind.Person, agent.Kind);
    }

    [Fact]
    public void Agents_get_sequential_ids_and_are_listed_in_order()
    {
        Agent first = _simulation.AddAgent(AgentKind.Person, _a);
        Agent second = _simulation.AddAgent(AgentKind.Vehicle, _a);

        Assert.Equal(new AgentId(1), first.Id);
        Assert.Equal(new AgentId(2), second.Id);
        Assert.Equal([first, second], _simulation.Agents);
    }

    [Fact]
    public void Agents_take_the_default_speed_of_their_kind_unless_given_one()
    {
        Assert.Equal(Agent.DefaultPersonSpeed, _simulation.AddAgent(AgentKind.Person, _a).Speed);
        Assert.Equal(Agent.DefaultVehicleSpeed, _simulation.AddAgent(AgentKind.Vehicle, _a).Speed);
        Assert.Equal(3, _simulation.AddAgent(AgentKind.Person, _a, 3).Speed);
        Assert.True(Agent.DefaultVehicleSpeed > Agent.DefaultPersonSpeed);
    }

    [Fact]
    public void An_agent_cannot_be_added_at_a_missing_node()
    {
        Assert.Throws<ArgumentException>(() => _simulation.AddAgent(AgentKind.Person, new NodeId(999)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void An_agent_cannot_have_a_bad_speed(double speed)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _simulation.AddAgent(AgentKind.Person, _a, speed));
        Agent agent = _simulation.AddAgent(AgentKind.Person, _a);
        Assert.Throws<ArgumentOutOfRangeException>(() => agent.Speed = speed);
    }

    [Fact]
    public void Sending_an_agent_starts_it_travelling_at_the_start_of_its_route()
    {
        Agent agent = Send(_a, _d, 5);

        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(_d, agent.Destination);
        Assert.Null(agent.Node);
        Assert.Equal(3, agent.Route!.Steps.Count);
        Assert.Equal(new Point3(0, 0, 0), agent.Position);
        Assert.Equal(0, agent.Heading, 9);
        Assert.Equal(0, agent.Progress);
    }

    [Fact]
    public void Sending_an_agent_where_there_is_no_route_changes_nothing()
    {
        NodeId island = Node(500, 500);
        Agent agent = _simulation.AddAgent(AgentKind.Vehicle, _a, 5);

        Assert.False(_simulation.SendAgent(agent, island));
        Assert.False(_simulation.SendAgent(agent, new NodeId(999)));

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_a, agent.Node);
    }

    [Fact]
    public void Sending_an_agent_to_where_it_is_makes_it_arrive_at_once()
    {
        Agent agent = _simulation.AddAgent(AgentKind.Person, _b);

        Assert.True(_simulation.SendAgent(agent, _b));

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_b, agent.Node);
    }

    [Fact]
    public void One_tick_moves_an_agent_by_its_speed_times_the_tick_length()
    {
        Agent agent = Send(_a, _d, 4);

        _simulation.Step();

        Assert.Equal(new Point3(4, 0, 0), agent.Position);
        Assert.Equal(0, agent.Heading, 9);
        Assert.Equal(4, agent.Progress, 9);
        Assert.Equal(AgentState.Travelling, agent.State);
    }

    [Fact]
    public void An_agent_carries_leftover_distance_across_several_segments_in_one_tick()
    {
        Agent agent = Send(_a, _d, 25);

        _simulation.Step();

        // 10 m of ab, 10 m of bc, then 5 m along cd.
        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(2, agent.StepIndex);
        Assert.Equal(5, agent.DistanceOnStep, 9);
        Assert.Equal(new Point3(15, 10, 0), agent.Position);
        Assert.Equal(0, agent.Heading, 9);
        Assert.Equal(25, agent.Progress, 9);
    }

    [Fact]
    public void The_heading_turns_at_corners()
    {
        Agent agent = Send(_a, _d, 15);

        _simulation.Step();

        Assert.Equal(new Point3(10, 5, 0), agent.Position);
        Assert.Equal(Math.PI / 2, agent.Heading, 9);
    }

    [Fact]
    public void An_agent_arrives_and_throws_away_distance_beyond_the_end()
    {
        Agent agent = Send(_a, _d, 100);

        _simulation.Step();

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_d, agent.Node);
        Assert.Equal(new Point3(20, 10, 0), agent.Position);
        Assert.Null(agent.Route);
        Assert.Null(agent.Destination);
    }

    [Fact]
    public void An_agent_that_covers_exactly_its_route_arrives()
    {
        Agent agent = Send(_a, _d, 30);

        _simulation.Step();

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_d, agent.Node);
    }

    [Fact]
    public void An_agent_just_short_of_the_end_is_still_travelling()
    {
        Agent agent = Send(_a, _d, 29.999);

        _simulation.Step();

        Assert.Equal(AgentState.Travelling, agent.State);
    }

    [Fact]
    public void Arrival_takes_as_many_ticks_as_the_route_needs()
    {
        Agent agent = Send(_a, _d, 7); // 30 / 7 = 4.3 ticks, so 5 ticks

        for (int i = 0; i < 4; i++)
        {
            _simulation.Step();
            Assert.Equal(AgentState.Travelling, agent.State);
        }

        _simulation.Step();

        Assert.Equal(AgentState.Arrived, agent.State);
    }

    [Fact]
    public void An_arrived_agent_stays_put_and_can_be_sent_again()
    {
        Agent agent = Send(_a, _d, 100);
        _simulation.Step();
        _simulation.Step();
        Assert.Equal(new Point3(20, 10, 0), agent.Position);

        Assert.True(_simulation.SendAgent(agent, _a));
        _simulation.Step();

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_a, agent.Node);
        Assert.Equal(new Point3(0, 0, 0), agent.Position);
    }

    [Fact]
    public void Idle_agents_and_agents_with_zero_speed_do_not_move()
    {
        Agent idle = _simulation.AddAgent(AgentKind.Person, _a);
        Agent still = Send(_a, _d, 0);
        Point3 stood = idle.Position;

        _simulation.Step();

        Assert.Equal(stood, idle.Position);
        Assert.Equal(new Point3(0, 0, 0), still.Position);
        Assert.Equal(AgentState.Travelling, still.State);
    }

    [Fact]
    public void Segments_are_travelled_backwards_when_the_route_goes_that_way()
    {
        Agent agent = Send(_d, _a, 15);

        _simulation.Step();

        // From d west along dc (10 m), then south 5 m down cb.
        Assert.Equal(new Point3(10, 5, 0), agent.Position);
        Assert.Equal(-Math.PI / 2, agent.Heading, 9);
    }

    [Fact]
    public void An_agent_follows_the_shape_of_a_curved_segment()
    {
        NodeId e = Node(0, 100);
        NodeId f = Node(20, 100);
        Segment(e, f, new Point3(10, 110, 0));
        Agent agent = Send(e, f, 5);
        double half = new Point3(0, 100, 0).DistanceTo(new Point3(10, 110, 0));

        _simulation.Step();

        Assert.True(agent.Position.Y > 100);
        Assert.True(agent.Position.X > 0 && agent.Position.X < 10);
        Assert.True(agent.Heading > 0 && agent.Heading < Math.PI / 2);
        Assert.True(half > 5);
    }

    [Fact]
    public void An_agent_climbs_a_ramp_in_3D()
    {
        NodeId low = Node(100, 0, 0);
        NodeId high = Node(103, 0, 4); // 5 m long
        Segment(low, high);
        Agent agent = Send(low, high, 2.5);

        _simulation.Step();

        Assert.Equal(1.5, agent.Position.X - 100, 9);
        Assert.Equal(2, agent.Position.Z, 9);
    }

    [Fact]
    public void A_slow_walker_and_a_fast_vehicle_move_at_their_own_speeds()
    {
        Agent walker = _simulation.AddAgent(AgentKind.Person, _a, 2);
        Agent car = _simulation.AddAgent(AgentKind.Vehicle, _a, 8);
        _simulation.SendAgent(walker, _d);
        _simulation.SendAgent(car, _d);

        _simulation.Step();
        _simulation.Step();

        Assert.Equal(4, walker.Progress, 9);
        Assert.Equal(new Point3(4, 5.2, 0), walker.Position);
        Assert.Equal(new Point3(10, 6, 0), car.Position);
    }

    [Fact]
    public void A_negative_time_step_is_refused()
    {
        var technique = Instant.Technique();

        Assert.Throws<ArgumentOutOfRangeException>(() => technique.Step(_world, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => technique.Step(_world, double.NaN));
    }

    [Fact]
    public void The_same_setup_gives_the_same_result_every_time()
    {
        List<Point3> first = Run();
        List<Point3> second = Run();

        Assert.Equal(first, second);
        Assert.Equal(60, first.Count);
    }

    private static List<Point3> Run()
    {
        var world = new World(new LandGrid(4, 4, 10));
        var simulation = Instant.Simulation(world);
        var nodes = new List<NodeId>();
        for (int i = 0; i < 6; i++)
        {
            nodes.Add(world.Roads.AddNode(new Point3(i * 13, (i % 2) * 7, i)).Id);
        }

        for (int i = 1; i < nodes.Count; i++)
        {
            world.Roads.AddSegment(nodes[i - 1], nodes[i]);
        }

        world.Roads.AddSegment(nodes[0], nodes[3]);
        for (int i = 0; i < 3; i++)
        {
            Agent agent = simulation.AddAgent(i % 2 == 0 ? AgentKind.Person : AgentKind.Vehicle, nodes[i], 3 + i * 4.5);
            simulation.SendAgent(agent, nodes[nodes.Count - 1 - i]);
        }

        var trace = new List<Point3>();
        for (int tick = 0; tick < 20; tick++)
        {
            simulation.Step();
            trace.AddRange(simulation.Agents.Select(agent => agent.Position));
        }

        return trace;
    }

    [Fact]
    public void Agents_are_independent_of_each_other()
    {
        Agent alone = Send(_a, _d, 7);
        var other = Instant.Simulation(_world);
        Agent crowded = other.AddAgent(AgentKind.Vehicle, _a, 7);
        other.AddAgent(AgentKind.Person, _b);
        other.SendAgent(crowded, _d);
        other.SendAgent(other.Agents[1], _a);

        for (int i = 0; i < 3; i++)
        {
            _simulation.Step();
            other.Step();
        }

        Assert.Equal(alone.Position, crowded.Position);
    }

    // ---- Roads that change under an agent ------------------------------------------------------

    [Fact]
    public void Removing_a_later_segment_reroutes_the_agent_when_another_way_exists()
    {
        // A longer way round from b to c.
        NodeId detour = Node(10, -50);
        Segment(_b, detour);
        SegmentId back = Segment(detour, _c);
        Agent agent = Send(_a, _d, 4);

        _world.Roads.RemoveSegment(_bc);
        _simulation.Step();

        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(_d, agent.Destination);
        Assert.Contains(back, agent.Route!.Steps.Select(step => step.Segment));
        Assert.DoesNotContain(_bc, agent.Route.Steps.Select(step => step.Segment));
        Assert.Equal(new Point3(4, 0, 0), agent.Position);
        Assert.True(agent.Route.IsValidIn(_world.Roads));
    }

    [Fact]
    public void A_rerouted_agent_still_reaches_its_destination()
    {
        NodeId detour = Node(10, -50);
        Segment(_b, detour);
        Segment(detour, _c);
        Agent agent = Send(_a, _d, 10);

        _world.Roads.RemoveSegment(_bc);
        for (int i = 0; i < 20 && agent.State == AgentState.Travelling; i++)
        {
            _simulation.Step();
        }

        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_d, agent.Node);
    }

    [Fact]
    public void Removing_a_later_segment_with_no_other_way_stops_the_agent_at_the_end_of_its_segment()
    {
        Agent agent = Send(_a, _d, 4);

        _world.Roads.RemoveSegment(_bc);
        _simulation.Step();

        Assert.Equal(AgentState.Travelling, agent.State);
        for (int i = 0; i < 5; i++)
        {
            _simulation.Step();
        }

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_b, agent.Node);
        Assert.Equal(new Point3(10, 0, 0), agent.Position);
        Assert.Null(agent.Route);
    }

    [Fact]
    public void Removing_the_current_segment_moves_the_agent_to_the_nearer_end_and_reroutes()
    {
        NodeId detour = Node(0, -30);
        Segment(_a, detour);
        Segment(detour, _b);
        Agent agent = Send(_a, _d, 8); // 80 % along ab

        _simulation.Step();
        Assert.Equal(new Point3(8, 0, 0), agent.Position);
        _world.Roads.RemoveSegment(_ab);
        _simulation.Step();

        // The nearer end of ab is b, so the agent restarts there and carries on to d: 20 m left, 8 m moved.
        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(_d, agent.Destination);
        Assert.Equal(new Point3(10, 8, 0), agent.Position);
    }

    [Fact]
    public void Removing_the_current_segment_can_send_the_agent_back_to_the_start()
    {
        NodeId detour = Node(0, -30);
        Segment(_a, detour);
        Segment(detour, _b);
        Agent agent = Send(_a, _d, 2);

        _simulation.Step();
        _world.Roads.RemoveSegment(_ab);
        _simulation.Step();

        // The nearer end is a. The only way on is via the detour: 30 m south first.
        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(new Point3(0, -2, 0), agent.Position);
    }

    [Fact]
    public void Removing_the_current_segment_with_no_other_way_idles_at_the_nearer_end()
    {
        Agent agent = Send(_a, _d, 3);

        _simulation.Step();
        _world.Roads.RemoveSegment(_ab);
        _simulation.Step();

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_a, agent.Node);
        Assert.Equal(new Point3(0, 0, 0), agent.Position);
        Assert.Null(agent.Route);
        Assert.Null(agent.Destination);
    }

    [Fact]
    public void Halfway_exactly_snaps_to_the_start_of_the_segment()
    {
        Agent agent = Send(_a, _d, 5);

        _simulation.Step();
        _world.Roads.RemoveSegment(_ab);
        _simulation.Step();

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_a, agent.Node);
    }

    [Fact]
    public void An_agent_left_with_no_nodes_at_all_is_idle_off_the_network()
    {
        Agent agent = Send(_a, _d, 3);
        _simulation.Step();

        _world.Roads.RemoveSegment(_ab);
        _world.Roads.RemoveSegment(_bc);
        _world.Roads.RemoveNode(_a);
        _world.Roads.RemoveNode(_b);
        _simulation.Step();

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Null(agent.Node);
        Assert.Equal(new Point3(3, 0, 0), agent.Position);
    }

    [Fact]
    public void An_agent_off_the_network_can_be_sent_from_the_nearest_node()
    {
        Agent agent = Send(_a, _d, 3);
        _simulation.Step();
        _world.Roads.RemoveSegment(_ab);
        _world.Roads.RemoveSegment(_bc);
        _world.Roads.RemoveNode(_a);
        _world.Roads.RemoveNode(_b);
        _simulation.Step();

        // Left at (3, 0) with a, b and ab gone; the nearest node is c at (10, 10).
        Assert.True(_simulation.SendAgent(agent, _d));

        Assert.Equal(AgentState.Travelling, agent.State);
    }

    [Fact]
    public void Removing_the_destination_stops_the_agent()
    {
        Agent agent = Send(_a, _d, 3);

        _world.Roads.RemoveSegment(_cd);
        _world.Roads.RemoveNode(_d);
        for (int i = 0; i < 20; i++)
        {
            _simulation.Step();
        }

        Assert.Equal(AgentState.Idle, agent.State);
        Assert.Equal(_b, agent.Node);
    }

    [Fact]
    public void AddRoad_splitting_the_agents_segment_leaves_it_on_the_piece_it_is_on()
    {
        var simulation = Instant.Simulation(_world);
        NodeId west = Node(0, 100), east = Node(100, 100), south = Node(30, 50), north = Node(30, 150);
        _world.AddRoad(west, east);
        Agent agent = simulation.AddAgent(AgentKind.Vehicle, west, 10);
        simulation.SendAgent(agent, east);
        simulation.Step(); // at (10, 100)

        _world.AddRoad(south, north); // splits the road the agent is on: its segment is replaced
        simulation.Step();

        Assert.Equal(AgentState.Travelling, agent.State);
        Assert.Equal(east, agent.Destination);
        Assert.True(agent.Route!.IsValidIn(_world.Roads));
        // It carries on from where it was (decision 0028).
        Assert.Equal(new Point3(20, 100, 0), agent.Position);
        for (int i = 0; i < 20 && agent.State == AgentState.Travelling; i++)
        {
            simulation.Step();
        }

        Assert.Equal(AgentState.Arrived, agent.State);
    }

    // ---- Re-sending ---------------------------------------------------------------------------

    [Fact]
    public void Sending_a_travelling_agent_elsewhere_lets_it_finish_its_segment_first()
    {
        Agent agent = Send(_a, _d, 4);
        _simulation.Step(); // 4 m along ab

        Assert.True(_simulation.SendAgent(agent, _a));

        // It still heads for b first, then turns round.
        Assert.Equal(_ab, agent.Route!.Steps[0].Segment);
        Assert.Equal(new Point3(4, 0, 0), agent.Position);
        Assert.Equal(_a, agent.Destination);
        _simulation.Step();
        _simulation.Step();
        Assert.Equal(new Point3(10, 0, 0).X - 2, agent.Position.X, 9);
        _simulation.Step();
        _simulation.Step();
        _simulation.Step();
        Assert.Equal(AgentState.Arrived, agent.State);
        Assert.Equal(_a, agent.Node);
    }

    [Fact]
    public void Sending_a_travelling_agent_where_there_is_no_route_leaves_its_journey_alone()
    {
        NodeId island = Node(500, 500);
        Agent agent = Send(_a, _d, 4);

        Assert.False(_simulation.SendAgent(agent, island));

        Assert.Equal(_d, agent.Destination);
    }

    [Fact]
    public void A_non_agent_technique_has_no_agents_and_refuses_to_add_them()
    {
        var simulation = new Simulation(_world, new NullTechnique());

        Assert.Empty(simulation.Agents);
        Assert.Throws<InvalidOperationException>(() => simulation.AddAgent(AgentKind.Person, _a));
    }

    private sealed class NullTechnique : ISimulationTechnique
    {
        public void Step(World world, double deltaSeconds)
        {
        }
    }
}
