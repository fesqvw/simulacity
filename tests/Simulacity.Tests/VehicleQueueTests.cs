using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Tests;

/// <summary>Vehicles keep their spacing and queue, people don't (decision 0021).</summary>
[Collection(TimingCollection.Name)]
public class VehicleQueueTests
{
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;
    private const double Epsilon = 1e-6;

    // A street along y = 100 with nodes every 100 m: _n[0] at x = 0 up to _n[5] at x = 500.
    private readonly World _world = new(new LandGrid(60, 60, 10));
    private readonly AgentTechnique _technique = Instant.Technique();
    private readonly NodeId[] _n;
    private readonly SegmentId[] _s;

    public VehicleQueueTests()
    {
        _n = [.. Enumerable.Range(0, 6).Select(i => _world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
        _s = [.. Enumerable.Range(0, 5).Select(i => _world.AddRoad(_n[i], _n[i + 1]).Segments[0].Id)];
    }

    private void Step(int count = 1, double seconds = 1)
    {
        for (int i = 0; i < count; i++)
        {
            _technique.Step(_world, seconds);
        }
    }

    /// <summary>Adds a vehicle on the street, sends it, and puts it <paramref name="at"/> metres along its first segment.</summary>
    private Agent Vehicle(int from, int to, double speed = 14, double at = 0, AgentKind kind = AgentKind.Vehicle)
    {
        Agent agent = _technique.AddAgent(_world, kind, _n[from], speed);
        Assert.True(_technique.Send(_world, agent, _n[to]));
        Place(agent, at);
        return agent;
    }

    private void Place(Agent agent, double at)
    {
        if (agent.Kind == AgentKind.Vehicle)
        {
            agent.DistanceOnStep = at;
        }

        Step(1, 0);
    }

    private static double Gap(Agent leader, Agent follower)
    {
        Assert.Equal(leader.Route!.Steps[leader.StepIndex].Segment, follower.Route!.Steps[follower.StepIndex].Segment);
        return leader.DistanceOnStep - follower.DistanceOnStep;
    }

    // Where an agent is along the street, in metres (every route here runs west to east).
    private static double X(Agent agent) => agent.Position.X;

    [Fact]
    public void A_lone_vehicle_is_not_slowed()
    {
        Agent car = Vehicle(0, 3, speed: 10);

        Step(5);

        Assert.Equal(50, X(car), 6);
        Assert.Equal(10, car.CurrentSpeed, 6);
        Assert.False(car.IsBlocked);
    }

    // Vehicles leave the start of the street one behind another, and one waiting to pull out at _n[1] has no gap
    // until, having waited long enough, it claims its lane and they leave room for it.
    [Fact]
    public void One_that_has_waited_long_to_set_off_is_let_into_a_busy_street()
    {
        // With real braking: those that can stop at once never make anyone wait to pull out.
        var technique = new AgentTechnique();
        List<Agent> stream = [.. Enumerable.Range(0, 150).Select(_ => technique.AddAgent(_world, AgentKind.Vehicle, _n[0], 14))];
        Assert.All(stream, a => Assert.True(technique.Send(_world, a, _n[5])));
        for (int i = 0; i < 20; i++)
        {
            technique.Step(_world, 0.5);
        }

        Agent car = technique.AddAgent(_world, AgentKind.Vehicle, _n[1], 14);
        Assert.True(technique.Send(_world, car, _n[5]));
        technique.Step(_world, 0.5);
        Assert.True(car.IsWaitingToSetOff);

        // A few seconds past its patience. Left to the gaps in this stream it would wait about a minute.
        for (int i = 0; i < 40 && car.IsWaitingToSetOff; i++)
        {
            technique.Step(_world, 0.5);
        }

        Assert.False(car.IsWaitingToSetOff);
        Assert.Contains(stream, a => a.State == AgentState.Travelling && a.StepIndex == 0); // Still coming.
    }

    [Fact]
    public void A_follower_stops_the_minimum_spacing_behind_a_stopped_leader()
    {
        Agent leader = Vehicle(0, 3, speed: 0, at: 50);
        Agent follower = Vehicle(0, 3, speed: 14);

        Step(10);

        Assert.Equal(Spacing, Gap(leader, follower), 6);
        Assert.Equal(50 - Spacing, follower.DistanceOnStep, 6);
        Assert.Equal(AgentState.Travelling, follower.State);
        Assert.True(follower.IsBlocked);
        Assert.Equal(0, follower.CurrentSpeed);
        Assert.False(leader.IsBlocked);
    }

    [Fact]
    public void A_queue_forms_behind_a_slow_leader_and_moves_off_when_it_clears()
    {
        Agent slow = Vehicle(0, 2, speed: 2, at: 20);
        Agent second = Vehicle(0, 2, speed: 14);
        Agent third = Vehicle(0, 2, speed: 14, at: 0);

        // The fast ones catch up and match the slow leader's pace.
        Step(30);
        Assert.True(Gap(slow, second) >= Spacing - Epsilon);
        Assert.True(Gap(second, third) >= Spacing - Epsilon);
        Assert.True(second.IsBlocked);
        Assert.True(third.IsBlocked);
        Assert.Equal(2, second.CurrentSpeed, 6);
        Assert.Equal(2, third.CurrentSpeed, 6);

        // Once the slow leader has arrived the others are free and drive on at their own speed.
        Step(100);
        Assert.Equal(AgentState.Arrived, slow.State);
        Assert.Equal(AgentState.Arrived, second.State);
        Assert.Equal(AgentState.Arrived, third.State);
    }

    [Fact]
    public void Followers_speed_up_again_when_the_leader_is_removed()
    {
        Agent stuck = Vehicle(0, 3, speed: 0, at: 60);
        Agent follower = Vehicle(0, 3, speed: 14);
        Step(10);
        Assert.True(follower.IsBlocked);

        Assert.True(_technique.RemoveAgent(stuck));
        Step();

        Assert.False(follower.IsBlocked);
        Assert.Equal(14, follower.CurrentSpeed, 6);
        Assert.Equal(60 - Spacing + 14, follower.DistanceOnStep, 6);
    }

    [Fact]
    public void Vehicles_that_start_at_the_same_node_at_once_wait_for_room_then_follow()
    {
        Agent first = Vehicle(0, 2);
        Agent second = Vehicle(0, 2);
        Agent third = Vehicle(0, 2);
        Assert.All(new[] { first, second, third }, agent => Assert.Equal(AgentState.Travelling, agent.State));

        Step();

        // The lowest ID leads. The others only move as far as keeps their spacing.
        Assert.Equal(14, first.DistanceOnStep, 6);
        Assert.Equal(14 - Spacing, second.DistanceOnStep, 6);
        Assert.Equal(14 - (2 * Spacing), third.DistanceOnStep, 6);
        Assert.All(new[] { first, second, third }, agent => Assert.Equal(AgentState.Travelling, agent.State));

        Step(30);
        Assert.All(new[] { first, second, third }, agent => Assert.Equal(AgentState.Arrived, agent.State));
    }

    [Fact]
    public void A_vehicle_starting_where_a_vehicle_stands_just_ahead_waits_without_going_backwards()
    {
        Agent blocker = Vehicle(0, 2, speed: 0, at: 3);
        Agent late = Vehicle(0, 2, speed: 14);

        Step(3);

        Assert.Equal(0, late.DistanceOnStep);
        Assert.Equal(AgentState.Travelling, late.State);
        Assert.True(late.IsBlocked);
        Assert.Equal(3, blocker.DistanceOnStep);
    }

    [Fact]
    public void A_vehicle_stops_before_the_node_when_the_lane_it_is_about_to_enter_is_blocked()
    {
        Agent blocker = Vehicle(1, 3, speed: 0, at: 2);
        Agent follower = Vehicle(0, 3, speed: 14, at: 90);

        Step();

        // 10 m to the node, the blocker is 2 m past it, and 6.5 m must stay between them.
        Assert.Equal(0, follower.StepIndex);
        Assert.Equal(90 + (10 + 2 - Spacing), follower.DistanceOnStep, 6);
        Assert.True(follower.IsBlocked);
        Assert.Equal(Spacing, (100 - follower.DistanceOnStep) + blocker.DistanceOnStep, 6);

        // It stays put for as long as the lane ahead stays blocked.
        Step(5);
        Assert.Equal(0, follower.StepIndex);

        // Once the blocker drives off, the follower crosses the node and follows it.
        blocker.Speed = 14;
        Step(8);
        Assert.True(follower.StepIndex >= 1);
        Assert.True(X(blocker) - X(follower) >= Spacing - Epsilon);
    }

    [Fact]
    public void A_vehicle_looks_past_empty_lanes_to_the_next_vehicle_on_its_route()
    {
        // Four tiny segments in a row on a separate street: the vehicle ahead is two segments away.
        var world = new World(new LandGrid(60, 60, 10));
        NodeId[] nodes = [.. Enumerable.Range(0, 5).Select(i => world.Roads.AddNode(new Point3(i * 3, 300, 0)).Id)];
        for (int i = 0; i < 4; i++)
        {
            world.AddRoad(nodes[i], nodes[i + 1]);
        }

        var technique = Instant.Technique();
        Agent blocker = technique.AddAgent(world, AgentKind.Vehicle, nodes[2], 0);
        Assert.True(technique.Send(world, blocker, nodes[4]));
        blocker.DistanceOnStep = 1;
        Agent follower = technique.AddAgent(world, AgentKind.Vehicle, nodes[0], 14);
        Assert.True(technique.Send(world, follower, nodes[4]));

        technique.Step(world, 1);

        // The blocker is 3 + 3 + 1 = 7 m down the route, so the follower may only go 0.5 m.
        Assert.Equal(0.5, follower.DistanceOnStep, 6);
        Assert.Equal(0, follower.StepIndex);
        Assert.True(follower.IsBlocked);
    }

    [Fact]
    public void Vehicles_merging_into_a_lane_at_a_junction_go_through_one_after_the_other()
    {
        // Two streets, from the west and the north, meet at c and carry on east as one.
        var world = new World(new LandGrid(60, 60, 10));
        NodeId w = world.Roads.AddNode(new Point3(0, 400, 0)).Id;
        NodeId n = world.Roads.AddNode(new Point3(100, 500, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(100, 400, 0)).Id;
        NodeId e = world.Roads.AddNode(new Point3(200, 400, 0)).Id;
        world.AddRoad(w, c, pavements: Pavements.None);
        world.AddRoad(n, c, pavements: Pavements.None);
        world.AddRoad(c, e, pavements: Pavements.None);
        var technique = Instant.Technique();

        Agent fromNorth = technique.AddAgent(world, AgentKind.Vehicle, n, 14);
        Agent fromWest = technique.AddAgent(world, AgentKind.Vehicle, w, 14);
        Assert.True(technique.Send(world, fromNorth, e));
        Assert.True(technique.Send(world, fromWest, e));
        fromNorth.DistanceOnStep = 94;
        fromWest.DistanceOnStep = 95;

        technique.Step(world, 1);

        // The west vehicle was nearer the node (5 m against 6 m) so it went first, though its ID is higher.
        // The north vehicle's path meets it, so that one waits short of the junction until the next step.
        Assert.Equal(1, fromWest.StepIndex);
        Assert.Equal(9, fromWest.DistanceOnStep, 6);
        Assert.Equal(0, fromNorth.StepIndex);
        Assert.Equal(100 - AgentOptions.DefaultJunctionRadius, fromNorth.DistanceOnStep, 6);
        Assert.True(fromNorth.IsBlocked);
        Assert.False(fromWest.IsBlocked);

        technique.Step(world, 1);
        Assert.Equal(1, fromNorth.StepIndex);
    }

    [Fact]
    public void At_a_merge_the_road_that_carries_straight_on_goes_first()
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId w = world.Roads.AddNode(new Point3(0, 400, 0)).Id;
        NodeId n = world.Roads.AddNode(new Point3(100, 500, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(100, 400, 0)).Id;
        NodeId e = world.Roads.AddNode(new Point3(200, 400, 0)).Id;
        world.AddRoad(w, c, pavements: Pavements.None);
        world.AddRoad(n, c, pavements: Pavements.None);
        world.AddRoad(c, e, pavements: Pavements.None);
        var technique = Instant.Technique();

        Agent low = technique.AddAgent(world, AgentKind.Vehicle, n, 14);
        Agent high = technique.AddAgent(world, AgentKind.Vehicle, w, 14);
        Assert.True(technique.Send(world, low, e));
        Assert.True(technique.Send(world, high, e));
        low.DistanceOnStep = 95;
        high.DistanceOnStep = 95;

        technique.Step(world, 1);

        // The road from the west carries straight on, so it has priority over the side road from the north,
        // though the vehicle there has the lower ID.
        Assert.Equal(1, high.StepIndex);
        Assert.Equal(0, low.StepIndex);
        Assert.Equal(100 - AgentOptions.DefaultJunctionRadius, low.DistanceOnStep, 6);
    }

    [Fact]
    public void Vehicles_going_opposite_ways_on_the_same_road_never_interact()
    {
        Agent east = Vehicle(0, 5, speed: 10);
        Agent west = Vehicle(5, 0, speed: 10);

        for (int i = 0; i < 60; i++)
        {
            Step();
            Assert.False(east.IsBlocked);
            Assert.False(west.IsBlocked);
        }

        Assert.Equal(AgentState.Arrived, east.State);
        Assert.Equal(AgentState.Arrived, west.State);
    }

    [Fact]
    public void A_vehicle_does_not_queue_behind_a_vehicle_that_is_going_the_other_way_on_the_same_segment()
    {
        Agent oncoming = Vehicle(1, 0, speed: 0, at: 30);
        Agent car = Vehicle(0, 1, speed: 14);

        Step(8);

        Assert.Equal(AgentState.Arrived, car.State);
        Assert.False(car.IsBlocked);
        Assert.Equal(AgentState.Travelling, oncoming.State);
    }

    [Fact]
    public void People_do_not_block_vehicles_or_each_other()
    {
        // People are on the pavement (decision 0049), so how far they got is along their walk, not the road.
        Agent walker = Vehicle(0, 3, speed: 1.4, kind: AgentKind.Person);
        Agent other = Vehicle(0, 3, speed: 1.4, kind: AgentKind.Person);
        Agent car = Vehicle(0, 3, speed: 14);

        Step(5);

        Assert.Equal(70, X(car), 6);
        Assert.False(car.IsBlocked);
        Assert.Equal(7, walker.Progress, 6);
        Assert.Equal(walker.Position, other.Position);
        Assert.False(walker.IsBlocked);
        Assert.Equal(1.4, walker.CurrentSpeed, 6);
    }

    [Fact]
    public void A_stopped_vehicle_does_not_block_people_and_people_do_not_block_a_vehicle()
    {
        Agent still = Vehicle(0, 3, speed: 0, at: 30);
        Agent walker = Vehicle(0, 3, speed: 1.4, kind: AgentKind.Person);
        Agent car = Vehicle(0, 3, speed: 14, at: 20);

        Step(30);

        Assert.Equal(42, walker.Progress, 6);
        Assert.Equal(30 - Spacing, car.DistanceOnStep, 6);
        Assert.NotNull(still);
    }

    [Fact]
    public void Parked_and_idle_vehicles_do_not_block()
    {
        Agent parked = _technique.AddAgent(_world, AgentKind.Vehicle, _n[1]);
        Agent arrived = Vehicle(0, 2, speed: 14);
        Step(20);
        Assert.Equal(AgentState.Arrived, arrived.State);

        Agent car = Vehicle(0, 2, speed: 14);
        Step();

        Assert.False(car.IsBlocked);
        Assert.Equal(AgentState.Idle, parked.State);
        Assert.Equal(14, car.DistanceOnStep, 6);
        Step(20);
        Assert.Equal(AgentState.Arrived, car.State);
        Assert.Equal(_n[2], car.Node);
    }

    [Fact]
    public void Idle_and_arrived_agents_report_no_speed()
    {
        Agent car = Vehicle(0, 1, speed: 20);
        Step();
        Assert.Equal(20, car.CurrentSpeed, 6);

        Step(10);

        Assert.Equal(AgentState.Arrived, car.State);
        Assert.Equal(0, car.CurrentSpeed);
        Assert.False(car.IsBlocked);
    }

    [Fact]
    public void The_distance_travelled_when_arriving_counts_towards_current_speed()
    {
        Agent car = Vehicle(0, 1, speed: 20, at: 90);

        Step();

        Assert.Equal(AgentState.Arrived, car.State);
        Assert.Equal(10, car.CurrentSpeed, 6);
    }

    [Fact]
    public void Spacing_options_are_used_and_checked()
    {
        var technique = new AgentTechnique(Instant.With(vehicleLength: 10, minimumGap: 5));
        Agent leader = technique.AddAgent(_world, AgentKind.Vehicle, _n[0], 0);
        Assert.True(technique.Send(_world, leader, _n[3]));
        leader.DistanceOnStep = 50;
        Agent follower = technique.AddAgent(_world, AgentKind.Vehicle, _n[0], 14);
        Assert.True(technique.Send(_world, follower, _n[3]));

        technique.Step(_world, 1);
        technique.Step(_world, 1);
        technique.Step(_world, 1);

        Assert.Equal(15, technique.Options.MinimumSpacing);
        Assert.Equal(35, follower.DistanceOnStep, 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { VehicleLength = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { MinimumGap = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AgentTechnique(new AgentOptions { MinimumGap = double.NaN }));
    }

    [Fact]
    public void A_zero_length_step_changes_nothing_even_in_a_queue()
    {
        Agent leader = Vehicle(0, 3, speed: 0, at: 20);
        Agent follower = Vehicle(0, 3, speed: 14, at: 5);

        Step(3, seconds: 0);

        Assert.Equal(20, leader.DistanceOnStep);
        Assert.Equal(5, follower.DistanceOnStep);
        Assert.Equal(0, follower.CurrentSpeed);
        Assert.False(follower.IsBlocked);
    }

    [Fact]
    public void A_vehicle_in_a_queue_that_loses_its_segment_reroutes_and_nothing_throws()
    {
        // The street from n0 to n3, plus a detour n0 - d - n3 above it.
        NodeId detour = _world.Roads.AddNode(new Point3(150, 200, 0)).Id;
        _world.AddRoad(_n[0], detour);
        _world.AddRoad(detour, _n[3]);

        Agent leader = Vehicle(0, 3, speed: 0, at: 50);
        Agent follower = Vehicle(0, 3, speed: 14);
        Step(10);
        Assert.True(follower.IsBlocked);

        Assert.True(_world.Roads.RemoveSegment(_s[0]));
        leader.Speed = 8;
        Step(1);

        Assert.Equal(AgentState.Travelling, leader.State);
        Assert.Equal(AgentState.Travelling, follower.State);

        var checker = new SpacingChecker(Spacing);
        checker.Observe([leader, follower], _world.Roads);
        for (int i = 0; i < 80; i++)
        {
            Step();
            checker.Observe([leader, follower], _world.Roads);
        }

        Assert.Equal(AgentState.Arrived, leader.State);
        Assert.Equal(AgentState.Arrived, follower.State);
    }

    [Fact]
    public void Queued_vehicles_whose_way_is_cut_idle_instead_of_staying_stuck_in_the_lane_index()
    {
        Agent leader = Vehicle(0, 3, speed: 0, at: 150);
        Agent follower = Vehicle(0, 3, speed: 14, at: 100);
        Step(3);

        // Their route's later segment goes. They are on s1 now; nothing else leads to n3.
        Assert.True(_world.Roads.RemoveSegment(_s[2]));
        Step(2);
        leader.Speed = 10;
        Step(30);

        Assert.Equal(AgentState.Idle, leader.State);
        Assert.Equal(AgentState.Idle, follower.State);
        Assert.Equal(_n[2], leader.Node);
        Assert.Equal(_n[2], follower.Node);
    }

    [Fact]
    public void A_loop_packed_with_vehicles_all_heading_round_it_keeps_its_spacing_and_does_not_throw()
    {
        // A hexagon of six roads, 14 vehicles on each, every one bound two nodes round the same way, so
        // each lane's front vehicle is waiting for the tail of the next lane (a ring of dependencies).
        var world = new World(new LandGrid(60, 60, 10));
        NodeId[] nodes = [.. Enumerable.Range(0, 6).Select(i =>
            world.Roads.AddNode(new Point3(300 + (200 * Math.Cos(i * Math.PI / 3)), 300 + (200 * Math.Sin(i * Math.PI / 3)), 0)).Id)];
        for (int i = 0; i < 6; i++)
        {
            world.AddRoad(nodes[i], nodes[(i + 1) % 6]);
        }

        var technique = new AgentTechnique();
        var cars = new List<Agent>();
        for (int i = 0; i < 6; i++)
        {
            for (int k = 0; k < 14; k++)
            {
                Agent car = technique.AddAgent(world, AgentKind.Vehicle, nodes[i], 14);
                Assert.True(technique.Send(world, car, nodes[(i + 2) % 6]));
                Assert.Equal(nodes[(i + 1) % 6], car.Route!.Steps[0].To);
                car.DistanceOnStep = k * 7;
                cars.Add(car);
            }
        }

        technique.Step(world, 0);
        var checker = new SpacingChecker(Spacing);
        checker.Observe(cars, world.Roads);
        for (int tick = 0; tick < 150; tick++)
        {
            technique.Step(world, 1);
            checker.Observe(cars, world.Roads);
        }

        Assert.All(cars, car => Assert.True(car.State is AgentState.Travelling or AgentState.Arrived));
    }

    [Fact]
    public void The_same_agents_in_the_same_world_give_the_same_result_every_time()
    {
        List<string> first = RandomTraffic(seed: 11, vehicles: 80, ticks: 150);
        List<string> second = RandomTraffic(seed: 11, vehicles: 80, ticks: 150);

        Assert.Equal(first, second);
    }

    [Fact]
    public void The_result_does_not_depend_on_the_order_agents_are_added_in()
    {
        // Eight vehicles on the street at distinct places, so nothing is decided by ID. Whatever order they
        // are added in, each one ends up in the same place.
        double[] places = [0, 9, 18, 27, 40, 55, 70, 90];
        (double Place, double Speed)[] cars = [.. places.Select((place, i) => (place, 4.0 + (i * 1.7 % 11)))];

        List<string> Run(int[] order)
        {
            var world = new World(new LandGrid(60, 60, 10));
            NodeId[] nodes = [.. Enumerable.Range(0, 4).Select(i => world.Roads.AddNode(new Point3(i * 100, 100, 0)).Id)];
            for (int i = 0; i < 3; i++)
            {
                world.AddRoad(nodes[i], nodes[i + 1]);
            }

            var technique = new AgentTechnique();
            var made = new Dictionary<int, Agent>();
            foreach (int index in order)
            {
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, nodes[0], cars[index].Speed);
                Assert.True(technique.Send(world, agent, nodes[3]));
                agent.DistanceOnStep = cars[index].Place;
                made[index] = agent;
            }

            technique.Step(world, 0);
            var log = new List<string>();
            for (int tick = 0; tick < 40; tick++)
            {
                technique.Step(world, 1);
                log.Add(string.Join(' ', Enumerable.Range(0, cars.Length).Select(i =>
                    $"{made[i].State}:{made[i].Progress:F9}")));
            }

            return log;
        }

        List<string> forward = Run([0, 1, 2, 3, 4, 5, 6, 7]);
        Assert.Equal(forward, Run([7, 6, 5, 4, 3, 2, 1, 0]));
        Assert.Equal(forward, Run([3, 5, 0, 7, 2, 6, 1, 4]));
        Assert.Contains(forward, line => line.Contains("Travelling"));
    }

    [Fact]
    public void Many_random_vehicles_on_a_road_network_never_get_closer_than_the_spacing()
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId[] nodes = Grid(world, 5, 100);
        var random = new Random(2026);
        var technique = new AgentTechnique();
        var vehicles = new List<Agent>();
        for (int i = 0; i < 150; i++)
        {
            Agent vehicle = technique.AddAgent(world, AgentKind.Vehicle, nodes[random.Next(nodes.Length)], 4 + (random.NextDouble() * 14));
            technique.Send(world, vehicle, nodes[random.Next(nodes.Length)]);
            vehicles.Add(vehicle);
        }

        var checker = new SpacingChecker(Spacing);
        checker.Observe(vehicles, world.Roads);
        int blockedTicks = 0;
        for (int tick = 0; tick < 500; tick++)
        {
            technique.Step(world, 1);
            checker.Observe(vehicles, world.Roads);
            blockedTicks += vehicles.Count(vehicle => vehicle.IsBlocked);
            foreach (Agent vehicle in vehicles)
            {
                if (vehicle.State is AgentState.Arrived or AgentState.Idle)
                {
                    technique.Send(world, vehicle, nodes[random.Next(nodes.Length)]);
                }
            }
        }

        // The test would be pointless if nobody ever had to queue.
        Assert.True(blockedTicks > 500, $"Only {blockedTicks} blocked vehicle-ticks.");
        Assert.True(vehicles.Count(vehicle => vehicle.State == AgentState.Travelling) > 20);
    }

    [Fact]
    public void Thousands_of_vehicles_step_quickly_and_keep_their_spacing()
    {
        // A 12 by 12 grid of streets, with ~5000 vehicles on it.
        var world = new World(new LandGrid(130, 130, 10));
        NodeId[] nodes = Grid(world, 12, 100);
        var random = new Random(5);
        var technique = new AgentTechnique();
        var vehicles = new List<Agent>();
        for (int i = 0; i < 5000; i++)
        {
            Agent vehicle = technique.AddAgent(world, AgentKind.Vehicle, nodes[random.Next(nodes.Length)], 6 + (random.NextDouble() * 10));
            if (technique.Send(world, vehicle, nodes[random.Next(nodes.Length)]) && vehicle.State == AgentState.Travelling)
            {
                vehicle.DistanceOnStep = random.NextDouble() * 20;
            }

            vehicles.Add(vehicle);
        }

        technique.Step(world, 0);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int tick = 0; tick < 20; tick++)
        {
            technique.Step(world, 1);
        }

        watch.Stop();

        // 20 ticks of 5000 vehicles: a quadratic neighbour scan would be tens of millions of pair checks
        // per tick. This only has to be nowhere near that slow, not fast on any particular machine.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"20 steps took {watch.Elapsed}.");
        Assert.True(vehicles.Count(vehicle => vehicle.IsBlocked) > 0);
        Assert.True(vehicles.Count(vehicle => vehicle.State == AgentState.Travelling) > 1000);

        // The spacing holds for the next 20 steps too (what started too close may not get closer).
        var checker = new SpacingChecker(Spacing);
        checker.Observe(vehicles, world.Roads);
        for (int tick = 0; tick < 20; tick++)
        {
            technique.Step(world, 1);
            checker.Observe(vehicles, world.Roads);
        }
    }

    /// <summary>
    /// Lays a square grid of <paramref name="size"/> streets each way, <paramref name="block"/> metres apart.
    /// The nodes come back in ID order, south to north within west to east.
    /// </summary>
    private static NodeId[] Grid(World world, int size, double block)
    {
        NodeId[] nodes = [.. Enumerable.Range(0, size * size).Select(
            k => world.Roads.AddNode(new Point3(50 + (k / size * block), 50 + (k % size * block), 0)).Id)];
        for (int i = 0; i < size; i++)
        {
            for (int j = 0; j < size; j++)
            {
                if (i + 1 < size)
                {
                    world.AddRoad(nodes[(i * size) + j], nodes[((i + 1) * size) + j]);
                }

                if (j + 1 < size)
                {
                    world.AddRoad(nodes[(i * size) + j], nodes[(i * size) + j + 1]);
                }
            }
        }

        return nodes;
    }

    /// <summary>Runs a random busy network, and logs every agent's state each tick.</summary>
    private static List<string> RandomTraffic(int seed, int vehicles, int ticks)
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId[] nodes = Grid(world, 4, 150);

        var random = new Random(seed);
        var technique = new AgentTechnique();
        for (int i = 0; i < vehicles; i++)
        {
            Agent agent = technique.AddAgent(world, AgentKind.Vehicle, nodes[random.Next(nodes.Length)], 5 + random.Next(12));
            technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
        }

        var log = new List<string>();
        for (int tick = 0; tick < ticks; tick++)
        {
            technique.Step(world, 1);
            foreach (Agent agent in technique.Agents.Where(agent => agent.State != AgentState.Travelling))
            {
                technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
            }

            log.Add(string.Join(';', technique.Agents.Select(agent =>
                $"{agent.Id}:{agent.State}:{agent.Position.X:R},{agent.Position.Y:R}:{agent.CurrentSpeed:R}:{agent.IsBlocked}")));
        }

        return log;
    }

    /// <summary>
    /// Checks, after each step, that two vehicles in the same lane are never closer than the spacing.
    /// The exception is vehicles that started closer: they may not get closer than they were.
    /// </summary>
    internal sealed class SpacingChecker(double spacing)
    {
        private Dictionary<(int Leader, int Follower), double> _previous = [];
        private HashSet<int> _travelling = [];
        private Dictionary<int, (RouteStep Step, int Lane, double Past)> _tails = [];
        private Dictionary<int, (RouteStep Step, int Lane, double Distance)> _was = [];

        public void Observe(IEnumerable<Agent> agents, RoadNetwork roads)
        {
            List<Agent> travelling =
            [
                .. agents.Where(agent => agent.IsVehicle && agent.State == AgentState.Travelling && TrafficChecks.IsOnTheRoad(roads, agent)),
            ];
            var current = new Dictionary<(int, int), double>();
            foreach (var lane in travelling.GroupBy(agent =>
            {
                RouteStep step = agent.Route!.Steps[agent.StepIndex];
                return (step.Segment.Value, step.Forward, agent.Lane);
            }))
            {
                List<Agent> ordered = [.. lane.OrderByDescending(agent => agent.DistanceOnStep).ThenBy(agent => agent.Id.Value)];
                for (int i = 0; i < ordered.Count; i++)
                {
                    for (int j = i + 1; j < ordered.Count; j++)
                    {
                        Agent leader = ordered[i], follower = ordered[j];
                        double gap = leader.DistanceOnStep - follower.DistanceOnStep;
                        var key = (leader.Id.Value, follower.Id.Value);
                        current[key] = gap;
                        double spacing = SpacingBehind(leader);
                        if (gap >= spacing - Epsilon)
                        {
                            continue;
                        }

                        bool fresh = !_travelling.Contains(leader.Id.Value) || !_travelling.Contains(follower.Id.Value);
                        bool notClosing = _previous.TryGetValue(key, out double before) && gap >= Math.Min(spacing, before) - Epsilon;
                        Assert.True(fresh || notClosing, $"{leader.Id} and {follower.Id} are {gap:F3} m apart (before: {(_previous.TryGetValue(key, out double p) ? p.ToString("F3") : "not in the lane")}).");
                    }
                }
            }

            // Behind a long vehicle whose front has gone on to another road, its back is kept clear of too.
            var tails = new Dictionary<int, (RouteStep Step, int Lane, double Past)>();
            foreach (Agent bus in travelling.Where(agent => agent.Kind is AgentKind.Bus or AgentKind.Tram))
            {
                RouteStep now = bus.Route!.Steps[bus.StepIndex];
                (RouteStep Step, int Lane, double Past)? tail = null;
                if (_was.TryGetValue(bus.Id.Value, out var was) && was.Step.Segment != now.Segment && bus.Velocity > 0)
                {
                    tail = (was.Step, was.Lane, bus.DistanceOnStep);
                }
                else if (_tails.TryGetValue(bus.Id.Value, out var kept))
                {
                    tail = (kept.Step, kept.Lane, kept.Past + (bus.DistanceOnStep - was.Distance));
                }

                if (tail is not { } left || left.Past >= SpacingBehind(bus))
                {
                    continue;
                }

                tails[bus.Id.Value] = left;
                foreach (Agent follower in travelling.Where(agent => agent != bus && agent.Velocity > 0 && agent.Lane == left.Lane
                    && agent.Route!.Steps[agent.StepIndex] is var step && step.Segment == left.Step.Segment && step.Forward == left.Step.Forward))
                {
                    double gap = left.Step.Length - follower.DistanceOnStep + left.Past;
                    var key = (-bus.Id.Value, follower.Id.Value);
                    current[key] = gap;
                    Assert.True(
                        gap >= SpacingBehind(bus) - Epsilon || !_travelling.Contains(follower.Id.Value)
                        || (_previous.TryGetValue(key, out double before) ? gap >= before - Epsilon : gap >= bus.Length - Epsilon),
                        $"{follower.Id} is {gap:F3} m behind the front of {bus.Id}, which has turned off.");
                }
            }

            _tails = tails;
            _was = travelling.ToDictionary(
                agent => agent.Id.Value, agent => (agent.Route!.Steps[agent.StepIndex], agent.Lane, agent.DistanceOnStep));
            _previous = current;
            _travelling = [.. travelling.Select(agent => agent.Id.Value)];
        }

        private double SpacingBehind(Agent leader) =>
            leader.Kind is AgentKind.Bus or AgentKind.Tram ? leader.Length + AgentOptions.DefaultMinimumGap : spacing;
    }
}
