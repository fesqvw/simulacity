using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Which lane vehicles drive in, and how they move between them (decision 0039).</summary>
public class LaneDrivingTests
{
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    private readonly World _world = new(new LandGrid(200, 200, 10));
    private AgentTechnique _technique = new();
    private readonly List<Agent> _vehicles = [];

    private NodeId At(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to, int lanes = 1) =>
        Assert.Single(_world.AddRoad(from, to, null, lanes, lanes).Segments).Id;

    private Agent Send(NodeId from, NodeId to)
    {
        Agent agent = _technique.AddAgent(_world, AgentKind.Vehicle, from);
        Assert.True(_technique.Send(_world, agent, to));
        _vehicles.Add(agent);
        return agent;
    }

    // Steps until everyone has arrived, checking that no two in a lane ever come too close.
    private int Run(int limit = 3000, Action<int>? after = null)
    {
        var spacing = new VehicleQueueTests.SpacingChecker(Spacing);
        for (int tick = 0; tick < limit; tick++)
        {
            if (_vehicles.All(vehicle => vehicle.State == AgentState.Arrived))
            {
                return tick;
            }

            _technique.Step(_world, 1);
            spacing.Observe(_vehicles, _world.Roads);
            after?.Invoke(tick);
        }

        Assert.Fail("Not everyone arrived.");
        return limit;
    }

    // A crossroads at (1000, 1000) with arms of one length, each with the same lanes.
    private (NodeId Centre, NodeId West, NodeId East, NodeId North, NodeId South) Crossroads(int lanes, double arm = 400)
    {
        NodeId centre = At(1000, 1000);
        NodeId west = At(1000 - arm, 1000), east = At(1000 + arm, 1000), north = At(1000, 1000 + arm), south = At(1000, 1000 - arm);
        foreach (NodeId end in new[] { west, east, north, south })
        {
            Road(end, centre, lanes);
        }

        return (centre, west, east, north, south);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(57)]
    public void Any_number_of_lanes_works_and_each_turn_is_made_from_a_lane_for_it(int lanes)
    {
        (_, NodeId west, NodeId east, NodeId north, NodeId south) = Crossroads(lanes);
        NodeId[] ends = [west, east, north, south];
        for (int i = 0; i < 48; i++)
        {
            Send(ends[i % 4], ends[((i % 4) + 1 + (i / 4 % 3)) % 4]);
        }

        Run(after: _ => Assert.All(_vehicles, vehicle => Assert.InRange(vehicle.Lane, 0, lanes - 1)));

        Assert.Equal(0, _technique.WrongLaneTurns);
    }

    [Fact]
    public void Long_roads_in_light_traffic_have_no_turns_from_the_wrong_lane()
    {
        var grid = new NodeId[4, 4];
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                grid[i, j] = At(200 + (i * 300), 200 + (j * 300));
            }
        }

        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                if (i < 3)
                {
                    Road(grid[i, j], grid[i + 1, j], 3);
                }

                if (j < 3)
                {
                    Road(grid[i, j], grid[i, j + 1], 2);
                }
            }
        }

        var random = new Random(1);
        for (int tick = 0; tick < 600; tick++)
        {
            if (tick % 6 == 0)
            {
                NodeId from = grid[random.Next(4), random.Next(4)], to = grid[random.Next(4), random.Next(4)];
                if (from != to)
                {
                    Send(from, to);
                }
            }

            _technique.Step(_world, 1);
        }

        Run();

        Assert.Equal(0, _technique.WrongLaneTurns);
    }

    [Fact]
    public void A_vehicle_put_in_the_wrong_lane_moves_over_before_the_junction()
    {
        (_, NodeId west, _, NodeId north, _) = Crossroads(3);
        Agent agent = Send(west, north);
        _technique.Step(_world, 1);
        Assert.Equal(0, agent.Lane);
        agent.Lane = 2;

        var seen = new List<int>();
        Run(after: _ =>
        {
            if (agent.State == AgentState.Travelling && agent.StepIndex == 0)
            {
                seen.Add(agent.Lane);
            }
        });

        Assert.Equal([1, 0], seen.Distinct());
        Assert.Equal(2, _technique.LaneChanges);
        Assert.Equal(0, _technique.WrongLaneTurns);
    }

    [Fact]
    public void Two_vehicles_needing_each_others_lane_both_get_through()
    {
        (_, NodeId west, _, NodeId north, NodeId south) = Crossroads(2, 150);
        Agent left = Send(west, north), right = Send(west, south);
        _technique.Step(_world, 1);
        Assert.Equal((0, 1), (left.Lane, right.Lane));
        Assert.Equal(left.DistanceOnStep, right.DistanceOnStep);
        (left.Lane, right.Lane) = (1, 0);

        // Side by side all the way, neither can move over, and neither waits to.
        int ticks = Run();

        Assert.True(ticks < 60, $"{ticks} s");
        Assert.InRange(_technique.WrongLaneTurns, 0, 2);
    }

    [Fact]
    public void A_left_turn_lane_goes_on_the_left_turn_light()
    {
        (NodeId centre, NodeId west, _, NodeId north, _) = Crossroads(2, 100);
        var signal = new TrafficSignal(20, LeftSeconds: 8);
        _world.Roads.SetSignal(centre, signal);
        Junction junction = Junction.At(_world.Roads, centre)!;
        var vehicles = Enumerable.Range(0, 12).Select(_ => Send(west, north)).ToList();

        var crossed = new HashSet<Agent>();
        var arm = new JunctionArm(vehicles[0].Route!.Steps[0].Segment, AtStart: false);
        Run(after: tick =>
        {
            foreach (Agent agent in vehicles.Where(v => (v.State == AgentState.Arrived || v.StepIndex > 0) && crossed.Add(v)))
            {
                // The step that took it past the node began at this time.
                Assert.True(
                    junction.IsGreen(arm, 0, signal, tick) || junction.IsAmber(arm, 0, signal, tick),
                    $"{agent.Id} crossed at {tick} s");
            }
        });

        Assert.Equal(12, crossed.Count);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    public void Lanes_carry_in_proportion_to_their_number(int few, int many)
    {
        static double Flow(int lanes)
        {
            var test = new LaneDrivingTests { _technique = new(new AgentOptions { GiveUpAfterSeconds = double.PositiveInfinity }) };
            NodeId from = test.At(100, 100), to = test.At(1100, 100);
            test.Road(from, to, lanes);
            for (int i = 0; i < 80; i++)
            {
                test.Send(from, to);
            }

            var arrivals = new List<int>();
            test.Run(after: tick => arrivals.AddRange(
                Enumerable.Repeat(tick, test._vehicles.Count(v => v.State == AgentState.Arrived) - arrivals.Count)));
            return (arrivals.Count - 1.0) / (arrivals[^1] - arrivals[0]);
        }

        Assert.InRange(Flow(many) / Flow(few), 1.8, 2.2);
    }

    [Fact]
    public void Vehicles_fall_in_where_a_road_loses_a_lane_without_stopping_at_once()
    {
        NodeId from = At(100, 100), narrow = At(500, 100), to = At(900, 100);
        Road(from, narrow, 2);
        Road(narrow, to);
        for (int i = 0; i < 40; i++)
        {
            Send(from, to);
        }

        var speeds = _vehicles.ToDictionary(vehicle => vehicle, vehicle => vehicle.Velocity);
        Run(after: _ =>
        {
            foreach (Agent agent in _vehicles.Where(v => v.State == AgentState.Travelling))
            {
                Assert.True(speeds[agent] - agent.Velocity <= AgentOptions.DefaultDeceleration + 1e-6, $"{agent.Id} stopped hard");
                speeds[agent] = agent.Velocity;
            }
        });
    }

    [Fact]
    public void A_fast_vehicle_falls_in_behind_a_slow_one_it_sees_before_the_slow_one_would_look_that_far()
    {
        NodeId from = At(100, 100), narrow = At(500, 100), to = At(900, 100);
        Road(from, narrow, 2);
        Road(narrow, to);

        // The fast one sets off at different times, to come to where the lanes run together at different places.
        for (int delay = 20; delay <= 60; delay++)
        {
            _technique = new AgentTechnique();
            _vehicles.Clear();
            Agent slow = _technique.AddAgent(_world, AgentKind.Vehicle, from, 6);
            Agent fast = _technique.AddAgent(_world, AgentKind.Vehicle, from, 25);
            _vehicles.AddRange([slow, fast]);
            Assert.True(_technique.Send(_world, slow, to));

            double speed = 0;
            for (int tick = 0; tick < delay; tick++)
            {
                _technique.Step(_world, 1);
            }

            Assert.True(_technique.Send(_world, fast, to));
            _technique.Step(_world, 1);
            fast.Lane = 1;
            Run(after: _ =>
            {
                if (fast.State == AgentState.Travelling)
                {
                    Assert.True(speed - fast.Velocity <= AgentOptions.DefaultDeceleration + 1e-6, $"delay {delay}: stopped hard");
                    speed = fast.Velocity;
                }
            });
        }
    }

    [Fact]
    public void The_snapshot_says_which_lane_is_taken_next()
    {
        var simulation = new Simulation(_world);
        (_, NodeId west, _, NodeId north, NodeId south) = Crossroads(3);
        Agent left = simulation.AddAgent(AgentKind.Vehicle, west), right = simulation.AddAgent(AgentKind.Vehicle, west);
        simulation.SendAgent(left, north);
        simulation.SendAgent(right, south);
        simulation.Step();

        var snapshot = SnapshotBuilder.From(simulation);

        Assert.Equal([(0, 0), (2, 2)], snapshot.Agents.Select(a => (a.OnRoad!.Lane, a.OnRoad.Next!.Lane)));
    }

    [Fact]
    public void Results_are_the_same_every_time_and_whatever_order_vehicles_are_sent_in()
    {
        static List<string> Trace(bool reversed)
        {
            var world = new World(new LandGrid(100, 100, 10));
            var random = new Random(3);
            NodeId[] nodes = JunctionFuzzTests.RandomRoads(world, random, 70, 3);
            var technique = new AgentTechnique();
            var vehicles = Enumerable.Range(0, 150)
                .Select(_ => (
                    Agent: technique.AddAgent(world, AgentKind.Vehicle, nodes[random.Next(nodes.Length)]),
                    To: nodes[random.Next(nodes.Length)]))
                .ToList();
            foreach (var (agent, to) in reversed ? Enumerable.Reverse(vehicles) : vehicles)
            {
                technique.Send(world, agent, to);
            }

            var trace = new List<string>();
            for (int tick = 0; tick < 300; tick++)
            {
                technique.Step(world, 1);
                trace.AddRange(vehicles.Select(v => FormattableString.Invariant(
                    $"{tick} {v.Agent.Id.Value} {v.Agent.State} {v.Agent.Position.X:R} {v.Agent.Position.Y:R} {v.Agent.Lane}")));
            }

            trace.Add($"{technique.LaneChanges} {technique.WrongLaneTurns}");
            Assert.True(technique.LaneChanges > 0);
            return trace;
        }

        List<string> first = Trace(reversed: false);
        Assert.Equal(first, Trace(reversed: false));
        Assert.Equal(first, Trace(reversed: true));
    }

    [Fact]
    public void Through_lanes_carry_straight_on_past_a_left_turn_pocket()
    {
        // Two lanes, widening to three before a crossroads whose other arms have two.
        NodeId west = At(300, 1000), widening = At(800, 1000), centre = At(1000, 1000);
        NodeId east = At(1400, 1000), north = At(1000, 1400), south = At(1000, 600);
        SegmentId narrow = Road(west, widening, 2), pocket = Road(widening, centre, 3), exit = Road(centre, east, 2);
        Road(north, centre, 2);
        Road(south, centre, 2);
        Agent[] through = [Send(west, east), Send(west, east)];
        Agent left = Send(west, north);
        var lanes = _vehicles.ToDictionary(vehicle => vehicle, _ => new List<(SegmentId, int)>());

        Run(after: _ =>
        {
            foreach (Agent agent in _vehicles.Where(v => v.State == AgentState.Travelling))
            {
                (SegmentId, int) now = (agent.Route!.Steps[agent.StepIndex].Segment, agent.Lane);
                if (!lanes[agent].Contains(now))
                {
                    lanes[agent].Add(now);
                }
            }
        });

        Assert.All(through, agent =>
        {
            int lane = lanes[agent][0].Item2;
            Assert.Equal([(narrow, lane), (pocket, lane + 1), (exit, lane)], lanes[agent]);
        });
        Assert.Equal([0, 1], through.Select(agent => lanes[agent][0].Item2).Order());
        Assert.Equal([(narrow, 0), (pocket, 0)], lanes[left].Take(2));
        Assert.Equal(0, _technique.WrongLaneTurns);
    }

    [Fact]
    public void Lanes_gained_without_a_left_turn_pocket_are_on_the_kerb_side()
    {
        NodeId west = At(300, 1000), widening = At(800, 1000), centre = At(1000, 1000);
        SegmentId narrow = Road(west, widening, 2), wide = Road(widening, centre, 3);
        NodeId east = At(1400, 1000), north = At(1000, 1400);
        Road(centre, east, 3);
        Road(north, centre);
        _world.Roads.SetTurnArrows(new JunctionArm(wide, false), [TurnArrows.Left | TurnArrows.Through, TurnArrows.Through, TurnArrows.Through]);
        Agent[] agents = [Send(west, east), Send(west, east)];
        var taken = new Dictionary<Agent, (int Narrow, int Wide)>();

        Run(after: _ =>
        {
            foreach (Agent agent in agents.Where(a => a.State == AgentState.Travelling))
            {
                bool before = agent.Route!.Steps[agent.StepIndex].Segment == narrow;
                (int Narrow, int Wide) lanes = taken.GetValueOrDefault(agent);
                taken[agent] = before ? (agent.Lane, lanes.Wide) : (lanes.Narrow, agent.Lane);
            }
        });

        Assert.All(taken.Values, lanes => Assert.Equal(lanes.Narrow, lanes.Wide));
    }
}
