using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Who may go through a junction, and when (decision 0031).</summary>
public class JunctionTests
{
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    private readonly World _world = new(new LandGrid(100, 100, 10));
    private readonly AgentTechnique _technique = Instant.Technique();

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to, pavements: Pavements.None).Segments.Single().Id;

    private Agent Drive(NodeId from, NodeId to, double speed = 10, double at = 0)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from, speed);
        Assert.True(_technique.Send(_world, agent, to));
        agent.DistanceOnStep = at;
        return agent;
    }

    // A crossroads at (200, 200) with arms 100 m long.
    private (NodeId West, NodeId East, NodeId South, NodeId North, NodeId Centre) Cross(double? northSouthLimit = null)
    {
        NodeId c = Node(200, 200), w = Node(100, 200), e = Node(300, 200), s = Node(200, 100), n = Node(200, 300);
        Road(w, c);
        Road(c, e);
        SegmentId south = Road(s, c);
        SegmentId north = Road(c, n);
        _world.Roads.SetSpeedLimit(south, northSouthLimit);
        _world.Roads.SetSpeedLimit(north, northSouthLimit);
        return (w, e, s, n, c);
    }

    private static bool Through(Agent agent) => agent.StepIndex > 0 || agent.State != AgentState.Travelling;

    private void Step(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            _technique.Step(_world, 1);
        }
    }

    [Fact]
    public void Vehicles_arriving_side_by_side_on_crossing_roads_go_one_at_a_time()
    {
        var (w, e, s, n, _) = Cross();
        Agent east = Drive(w, e, at: 95);
        Agent north = Drive(s, n, at: 95);

        Step();

        Assert.True(Through(east) != Through(north));
        Agent waiting = Through(east) ? north : east;
        Assert.Equal(100 - Radius, waiting.DistanceOnStep, 6);
        Assert.True(waiting.IsBlocked);

        Step();
        Assert.True(Through(waiting));
    }

    [Fact]
    public void Opposite_straight_on_traffic_goes_through_together()
    {
        var (w, e, _, _, _) = Cross();
        Agent east = Drive(w, e, at: 95);
        Agent west = Drive(e, w, at: 95);

        Step();

        Assert.True(Through(east));
        Assert.True(Through(west));
        Assert.False(east.IsBlocked || west.IsBlocked);
    }

    [Fact]
    public void Two_right_turns_and_two_opposing_left_turns_go_together()
    {
        var (w, e, s, n, _) = Cross();
        Agent rightFromWest = Drive(w, s, at: 95);
        Agent rightFromEast = Drive(e, n, at: 95);
        Step();
        Assert.True(Through(rightFromWest) && Through(rightFromEast));

        Step(30);
        Agent leftFromWest = Drive(w, n, at: 95);
        Agent leftFromEast = Drive(e, s, at: 95);
        Step();
        Assert.True(Through(leftFromWest) && Through(leftFromEast));
    }

    [Fact]
    public void A_left_turn_gives_way_to_oncoming_traffic()
    {
        var (w, e, _, n, _) = Cross();
        Agent turning = Drive(w, n, at: 95); // The lower ID, and no farther off.
        Agent oncoming = Drive(e, w, at: 95);

        Step();

        Assert.True(Through(oncoming));
        Assert.False(Through(turning));
    }

    [Fact]
    public void The_faster_road_goes_first()
    {
        var (w, e, s, n, _) = Cross(northSouthLimit: 80 / 3.6);
        Agent east = Drive(w, e, at: 95); // Nearer in every other way.
        Agent north = Drive(s, n, at: 94);

        Step();

        Assert.True(Through(north));
        Assert.False(Through(east));
    }

    [Fact]
    public void At_a_T_junction_the_side_road_gives_way()
    {
        NodeId c = Node(200, 200), w = Node(100, 200), e = Node(300, 200), s = Node(200, 100);
        Road(w, c);
        Road(c, e);
        Road(s, c);
        Agent side = Drive(s, e, at: 95);
        Agent main = Drive(w, e, at: 94);

        Step();

        Assert.True(Through(main));
        Assert.False(Through(side));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(double.PositiveInfinity, false)]
    public void A_side_road_gets_in_after_waiting_long_enough(double patience, bool getsIn)
    {
        var technique = new AgentTechnique(Instant.With(junctionPatience: patience));
        var (w, e, s, n, _) = Cross(northSouthLimit: 30 / 3.6);
        Agent Send(NodeId from, NodeId to)
        {
            Agent agent = technique.AddAgent(_world, AgentKind.Vehicle, from, 10);
            technique.Send(_world, agent, to);
            return agent;
        }

        Agent side = Send(s, n);
        side.DistanceOnStep = 96;

        // A vehicle reaches the junction on the faster road every second.
        bool through = false;
        for (int tick = 0; tick < 60 && !through; tick++)
        {
            Send(w, e).DistanceOnStep = 95;
            technique.Step(_world, 1);
            through = Through(side);
        }

        Assert.Equal(getsIn, through);
    }

    [Fact]
    public void A_vehicle_does_not_enter_a_junction_it_cannot_get_out_of()
    {
        var (w, e, s, n, _) = Cross();
        Agent broken = Drive(w, e, speed: 0);
        broken.StepIndex = 1;
        broken.DistanceOnStep = 6; // Stopped just past the junction.
        Agent east = Drive(w, e, at: 90);
        Agent north = Drive(s, n, at: 90);

        Step(5);

        Assert.Equal(0, east.StepIndex);
        Assert.Equal(100 - Radius, east.DistanceOnStep, 6); // Short of the junction, not in it.
        Assert.True(Through(north)); // So the crossing road still flows.
    }

    [Fact]
    public void Junctions_too_close_to_stop_between_are_taken_together()
    {
        NodeId w = Node(100, 200), a = Node(200, 200), b = Node(205, 200), e = Node(300, 200);
        Road(w, a);
        Road(a, b);
        Road(b, e);
        Road(Node(200, 100), a);
        NodeId bSouth = Node(205, 100), bNorth = Node(205, 300);
        Road(bSouth, b);
        Road(b, bNorth);
        Agent crossing = Drive(bSouth, bNorth, speed: 1, at: 97); // Crawling through the second junction.
        Agent along = Drive(w, e, at: 90);

        Step(2);

        Assert.Equal(0, along.StepIndex);
        Assert.Equal(100 - Radius, along.DistanceOnStep, 6); // It doesn't wait between the two.
        Step(20);
        Assert.True(along.StepIndex > 1 || along.State == AgentState.Arrived);
    }

    [Fact]
    public void Signals_let_the_phases_through_in_turn()
    {
        var (w, e, s, n, c) = Cross();
        _world.Roads.SetSignal(c, new TrafficSignal(20));
        Junction junction = Junction.At(_world.Roads, c)!;
        Assert.Equal(2, junction.PhaseCount);
        Agent east = Drive(w, e, at: 95);
        Agent west = Drive(e, w, at: 95);
        Agent north = Drive(s, n, at: 95);

        // Phases follow the arms counter-clockwise from just past due west, so the south-north pair is first.
        Step();
        Assert.True(Through(north));
        Assert.False(Through(east) || Through(west));

        Step(24); // Seconds 1 to 24: still not their turn.
        Assert.False(Through(east) || Through(west));
        Assert.Equal(0, east.WaitingSeconds); // Waiting at a red light isn't being jammed.
        Step();
        Assert.True(Through(east) && Through(west)); // Second 25, after 3 s amber and 2 s all red.
    }

    [Fact]
    public void A_long_red_does_not_make_anyone_give_up()
    {
        NodeId c = Node(200, 200);
        NodeId[] ends = [Node(100, 200), Node(200, 100), Node(300, 200), Node(200, 300), Node(130, 130)];
        foreach (NodeId end in ends)
        {
            Road(end, c);
        }

        _world.Roads.SetSignal(c, new TrafficSignal(TrafficSignal.MaxGreenSeconds));
        List<Agent> queue = [.. Enumerable.Range(0, 40).Select(_ => Drive(ends[4], ends[0]))];
        List<Agent> others = [.. ends.Take(4).SelectMany(end => Enumerable.Range(0, 10).Select(_ => Drive(end, ends[4])))];

        Step(1500);

        Assert.All(queue.Concat(others), agent => Assert.Equal(AgentState.Arrived, agent.State));
    }

    [Fact]
    public void Removing_a_node_takes_its_signals_with_it()
    {
        var (_, _, _, _, c) = Cross();
        _world.Roads.SetSignal(c, new TrafficSignal(20));
        foreach (SegmentId id in _world.Roads.SegmentsAt(c).ToList())
        {
            _world.Roads.RemoveSegment(id);
        }

        _world.Roads.RemoveNode(c);

        Assert.Null(_world.Roads.SignalAt(c));
    }

    [Theory]
    [InlineData(4.9)]
    [InlineData(46)]
    [InlineData(double.NaN)]
    public void The_green_time_is_limited(double green)
    {
        var (_, _, _, _, c) = Cross();

        Assert.Throws<ArgumentOutOfRangeException>(() => _world.Roads.SetSignal(c, new TrafficSignal(green)));
    }
}
