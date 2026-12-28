using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>How vehicles speed up, brake, follow and stop (decision 0032).</summary>
public class DrivingTests
{
    private const double A = AgentOptions.DefaultAcceleration;
    private const double B = AgentOptions.DefaultDeceleration;
    private const double Headway = AgentOptions.DefaultTimeHeadway;
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    private readonly World _world = new(new LandGrid(1500, 100, 10));
    private readonly AgentTechnique _technique = new();

    private NodeId Node(double x, double y = 500) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to, pavements: Pavements.None).Segments.Single().Id;

    private Agent Drive(NodeId from, NodeId to, double speed, double at = 0)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from, speed);
        Assert.True(_technique.Send(_world, agent, to));
        agent.DistanceOnStep = at;
        return agent;
    }

    // Steps, checking that no vehicle still on the road loses or gains speed faster than it may.
    private void Step(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            var before = _technique.Agents.Select(agent => (Agent: agent, agent.Velocity)).ToList();
            _technique.Step(_world, 1);
            foreach (var (agent, velocity) in before.Where(x => x.Agent.State == AgentState.Travelling))
            {
                Assert.InRange(agent.Velocity - velocity, -B - 1e-9, A + 1e-9);
            }
        }
    }

    [Fact]
    public void A_vehicle_speeds_up_gradually_and_is_not_blocked_by_that()
    {
        NodeId a = Node(0), b = Node(2000);
        Road(a, b);
        Agent car = Drive(a, b, speed: 14);

        foreach (double expected in (double[])[2.5, 5, 7.5, 10, 12.5, 14, 14])
        {
            Step();
            Assert.Equal(expected, car.CurrentSpeed, 9);
            Assert.False(car.IsBlocked);
            Assert.Equal(0, car.WaitingSeconds);
        }
    }

    [Fact]
    public void A_vehicle_brakes_for_a_stopped_one_and_stops_the_spacing_behind_it()
    {
        NodeId a = Node(0), b = Node(2000);
        Road(a, b);
        Agent broken = Drive(a, b, speed: 0, at: 600);
        Agent car = Drive(a, b, speed: 25);

        Step(80);

        Assert.Equal(0, car.CurrentSpeed);
        Assert.Equal(broken.DistanceOnStep - Spacing, car.DistanceOnStep, 6);
    }

    [Fact]
    public void A_follower_keeps_its_time_headway()
    {
        NodeId a = Node(0), b = Node(3000);
        Road(a, b);
        Agent leader = Drive(a, b, speed: 10, at: 40);
        Agent follower = Drive(a, b, speed: 25);

        Step(60);

        Assert.Equal(10, follower.CurrentSpeed, 2);
        Assert.Equal(Spacing + (10 * Headway), leader.DistanceOnStep - follower.DistanceOnStep, 1);
    }

    [Fact]
    public void A_vehicle_has_slowed_to_a_lower_limit_by_the_time_it_reaches_it()
    {
        NodeId a = Node(0), b = Node(500), c = Node(1000);
        Road(a, b);
        _world.Roads.SetSpeedLimit(Road(b, c), 8);
        Agent car = Drive(a, c, speed: 25);

        double fastest = 0;
        while (car.State == AgentState.Travelling)
        {
            Step();
            fastest = Math.Max(fastest, car.CurrentSpeed);
            if (car is { State: AgentState.Travelling, StepIndex: 1 } && car.DistanceOnStep > car.CurrentSpeed)
            {
                Assert.True(car.CurrentSpeed <= 8 + 1e-9, $"{car.CurrentSpeed} m/s on the slow road");
            }
        }

        Assert.Equal(25, fastest);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(14)]
    [InlineData(28)]
    public void A_vehicle_stops_at_the_line_for_a_red_light_and_sets_off_on_green(double speed)
    {
        NodeId w = Node(0), c = Node(1000), e = Node(2000);
        Road(w, c);
        Road(c, e);
        Road(c, Node(1000, 700));
        _world.Roads.SetSignal(c, new TrafficSignal(20));
        Agent car = Drive(w, e, speed, at: 700);
        Junction junction = Junction.At(_world.Roads, c)!;
        var arm = new JunctionArm(car.Route!.Steps[0].Segment, AtStart: false);
        var signal = new TrafficSignal(20);

        bool stopped = false;
        for (int tick = 0; tick < 120 && car.StepIndex == 0; tick++)
        {
            Step();
            stopped |= car is { StepIndex: 0, CurrentSpeed: 0 } && Math.Abs(car.DistanceOnStep - (1000 - Radius)) < 1e-6;
            if (car.StepIndex == 1)
            {
                Assert.True(junction.IsGreen(arm, signal, tick) || junction.IsAmber(arm, signal, tick), $"crossed on red at {tick}");
            }
        }

        Assert.Equal(1, car.StepIndex);
        Assert.True(stopped || speed > 8);
    }

    [Fact]
    public void A_vehicle_too_close_to_stop_when_the_light_changes_goes_through_on_amber()
    {
        NodeId w = Node(0), c = Node(1000), e = Node(2000), s = Node(1000, 300);
        Road(w, c);
        Road(c, e);
        Road(s, c);
        _world.Roads.SetSignal(c, new TrafficSignal(20));
        Junction junction = Junction.At(_world.Roads, c)!;

        // The road from the west is green second: seconds 25 to 44, amber 45 to 47.
        Agent near = Drive(w, e, speed: 14, at: 1000 - Radius - 85);
        var arm = new JunctionArm(near.Route!.Steps[0].Segment, AtStart: false);
        Assert.True(junction.IsGreen(arm, new TrafficSignal(20), 25));
        near.Speed = 0;
        Step(38);
        near.Speed = 14;
        near.DistanceOnStep = 1000 - Radius - 85;
        Step(7);
        Assert.True(near.StepIndex == 0 && 1000 - Radius - near.DistanceOnStep < 21);

        Step(2); // Amber: it can't stop in the distance left.

        Assert.Equal(1, near.StepIndex);
        Assert.Equal(14, near.CurrentSpeed);
    }

    [Fact]
    public void A_vehicle_waits_for_a_gap_rather_than_pull_out_in_front_of_one_that_cannot_stop()
    {
        NodeId a = Node(0), middle = Node(1000), b = Node(2000);
        Road(a, middle);
        Road(middle, b);
        Agent passing = Drive(a, b, speed: 14, at: 800);
        Step(16);
        Assert.Equal(0, passing.StepIndex);
        Assert.True(1000 - passing.DistanceOnStep < 20);
        Agent parked = Drive(middle, b, speed: 14);

        Step();

        Assert.Equal(0, parked.DistanceOnStep);
        Assert.True(parked.IsBlocked);
        Assert.Equal(14, passing.CurrentSpeed);
        Step(5);
        Assert.True(parked.DistanceOnStep > 0);
    }

    [Theory]
    [InlineData(30, 1400, 1800)]
    [InlineData(50, 1650, 2000)]
    [InlineData(100, 1900, 2300)]
    public void A_queue_discharges_at_about_the_rate_real_lanes_carry(double kmh, double least, double most)
    {
        // The road ends far enough on that nobody arrives, and slows the queue, while it is being counted.
        NodeId a = Node(0), mark = Node(3000), b = Node(14_990);
        Road(a, mark);
        Road(mark, b);
        double speed = kmh / 3.6;
        List<Agent> queue = [.. Enumerable.Range(0, 200).Select(i => Drive(a, b, speed, at: 1500 - (i * Spacing)))];

        var passed = new List<int>();
        for (int tick = 0; tick < 600; tick++)
        {
            Step();
            passed.Add(queue.Count(car => car.State != AgentState.Travelling || car.StepIndex > 0));
        }

        int from = passed.FindIndex(n => n >= 20), to = passed.FindIndex(n => n >= 180);
        double perHour = 3600.0 * (passed[to] - passed[from]) / (to - from);
        Assert.InRange(perHour, least, most);
    }

    [Theory]
    [InlineData(0, 3.5, 1.5)]
    [InlineData(2.5, 0, 1.5)]
    [InlineData(2.5, 3.5, -1)]
    [InlineData(2.5, 3.5, double.PositiveInfinity)]
    public void The_driving_options_are_checked(double acceleration, double deceleration, double headway)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new AgentTechnique(new AgentOptions { Acceleration = acceleration, Deceleration = deceleration, TimeHeadway = headway }));
    }
}
