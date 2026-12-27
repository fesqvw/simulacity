using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Slowing for turns, sharp bends and arrivals (decision 0036).</summary>
public class CorneringTests
{
    private const double B = AgentOptions.DefaultDeceleration;
    private const double Fast = 14;

    private readonly World _world = new(new LandGrid(100, 100, 10));
    private readonly AgentTechnique _technique = new();

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private Agent Drive(NodeId from, NodeId to, double speed = Fast)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from, speed);
        Assert.True(_technique.Send(_world, agent, to));
        return agent;
    }

    // Where a vehicle was along its route before and after each step, and the speed it went, until it arrives.
    private List<(double From, double To, double Speed)> Trip(Agent agent, double step = 1)
    {
        double length = agent.Route!.TotalLength;
        var moves = new List<(double From, double To, double Speed)>();
        double velocity = agent.CurrentSpeed;
        for (int i = 0; i < 2000 && agent.State == AgentState.Travelling; i++)
        {
            double from = agent.Progress;
            _technique.Step(_world, step);
            double to = agent.State == AgentState.Travelling ? agent.Progress : length;
            double speed = (to - from) / step;
            Assert.True(velocity - speed <= (B * step) + 1e-6, $"braked from {velocity} to {speed} m/s");
            Assert.False(agent.IsBlocked);
            Assert.Equal(0, agent.WaitingSeconds);
            moves.Add((from, to, speed));
            velocity = speed;
        }

        Assert.Equal(AgentState.Arrived, agent.State);
        return moves;
    }

    // The speed of the step that takes a vehicle past a point of its route.
    private static double Past(List<(double From, double To, double Speed)> moves, double point) =>
        moves.First(move => move.From <= point + 1e-6 && move.To > point + 1e-6).Speed;

    // East 200 m to a node, then 200 m on at an angle to the left, by one road or two.
    private (NodeId From, NodeId To) Turn(double degrees, bool oneRoad)
    {
        double angle = degrees * Math.PI / 180;
        NodeId from = Node(100, 300);
        NodeId to = Node(300 + (200 * Math.Cos(angle)), 300 + (200 * Math.Sin(angle)));
        if (oneRoad)
        {
            _world.AddRoad(from, to, new PolylineShape([new Point3(300, 300, 0)]));
        }
        else
        {
            NodeId corner = Node(300, 300);
            _world.AddRoad(from, corner);
            _world.AddRoad(corner, to);
        }

        return (from, to);
    }

    [Theory]
    [InlineData(30, false, 9.16)]
    [InlineData(45, false, 7.37)]
    [InlineData(90, false, 4.74)]
    [InlineData(135, false, 3.05)]
    [InlineData(170, false, 3)]
    [InlineData(90, true, 4.74)]
    [InlineData(45, true, 7.37)]
    public void A_vehicle_slows_for_a_turn_and_speeds_up_again(double degrees, bool oneRoad, double cornerSpeed)
    {
        var (from, to) = Turn(degrees, oneRoad);

        List<(double From, double To, double Speed)> moves = Trip(Drive(from, to));

        double speed = Past(moves, 200);
        Assert.InRange(speed, cornerSpeed - 0.5, cornerSpeed + 0.01);
        Assert.Contains(moves, move => move.To < 200 && move.Speed == Fast);
        Assert.Contains(moves, move => move.From > 200 && move.Speed == Fast);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    public void The_way_back_round_a_bend_is_as_slow(double degrees)
    {
        var (from, to) = Turn(degrees, oneRoad: true);

        Assert.Equal(Past(Trip(Drive(from, to)), 200), Past(Trip(Drive(to, from)), 200), 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(14)]
    public void A_vehicle_does_not_slow_to_go_straight_on(double degrees)
    {
        var (from, to) = Turn(degrees, oneRoad: false);
        NodeId side = Node(300, 500);
        _world.AddRoad(_world.Roads.Nodes.Single(n => n.Position == new Point3(300, 300, 0)).Id, side);

        List<(double From, double To, double Speed)> moves = Trip(Drive(from, to));

        Assert.Equal(Fast, Past(moves, 200), 6);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(100)]
    public void Whatever_the_step_the_corner_and_the_end_are_not_taken_too_fast(double step)
    {
        var (from, to) = Turn(90, oneRoad: false);

        List<(double From, double To, double Speed)> moves = Trip(Drive(from, to), step);

        Assert.True(Past(moves, 200) <= 4.75, $"{Past(moves, 200)} m/s round the corner");
        Assert.True(moves[^1].Speed <= Math.Max(3, B * step) + 1e-6, $"arrived at {moves[^1].Speed} m/s");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(400)]
    [InlineData(505.5)]
    public void A_vehicle_brakes_before_it_arrives(double length)
    {
        NodeId from = Node(100, 300), to = Node(100 + length, 300);
        _world.AddRoad(from, to);

        List<(double From, double To, double Speed)> moves = Trip(Drive(from, to));

        Assert.InRange(moves[^1].Speed, 0, B + 1e-9);
    }

    [Fact]
    public void A_vehicle_sent_back_while_travelling_turns_round_slowly()
    {
        NodeId from = Node(100, 300), to = Node(300, 300);
        _world.AddRoad(from, to);
        Agent car = Drive(from, to);
        _technique.Step(_world, 1);
        Assert.True(_technique.Send(_world, car, from));

        List<(double From, double To, double Speed)> moves = Trip(car);

        Assert.InRange(Past(moves, 200), 0.1, 3 + 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void The_lateral_acceleration_is_checked(double value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { LateralAcceleration = value }));
}
