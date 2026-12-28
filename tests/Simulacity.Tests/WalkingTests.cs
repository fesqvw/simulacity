using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Walking;
using Simulacity.Transport.NamedPipes;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>People walk on pavements and footpaths (decision 0049).</summary>
public class WalkingTests : InterpreterTest
{
    public WalkingTests()
        : base(60, 60)
    {
    }

    private WalkNetwork Network => WalkNetwork.Build(World.Roads);

    private NodeId NodeAt(double x, double y) =>
        World.Roads.Nodes.Single(node => Math.Abs(node.Position.X - x) < 0.01 && Math.Abs(node.Position.Y - y) < 0.01).Id;

    [Fact]
    public async Task A_crossroads_has_four_corners_each_side_of_every_road_and_a_crossing_over_every_arm()
    {
        await RunAllAsync("road 0,100 200,100", "road 100,0 100,200");

        WalkNetwork network = Network;
        WalkNode[] corners = [.. network.NodesAt(NodeAt(100, 100))];

        Assert.Equal(4, corners.Length);
        Assert.All(corners, corner => Assert.Equal((5.2, 5.2), (Math.Round(Math.Abs(corner.Position.X - 100), 6), Math.Round(Math.Abs(corner.Position.Y - 100), 6))));
        Assert.Equal(4, network.Edges.Count(edge => edge.Kind == WalkEdgeKind.Crossing));
        Assert.All(network.Edges.Where(edge => edge.Kind == WalkEdgeKind.Crossing), edge => Assert.Equal(10.4, edge.Length, 6));
        Assert.Equal(8, network.Edges.Count(edge => edge.Kind == WalkEdgeKind.Pavement));
        AssertAllReachable(network);
    }

    [Fact]
    public async Task A_T_junction_a_wide_road_and_a_sharp_angle_are_all_joined_up()
    {
        await RunAllAsync("road 0,100 200,100 lanes=3", "road 100,100 100,200", "road 200,100 300,100", "road 200,100 300,140");

        WalkNetwork network = Network;

        AssertAllReachable(network);
        Assert.All(network.Nodes, node => Assert.True(
            World.Roads.Nodes.Min(road => road.Position.DistanceTo(node.Position)) <= 40.001));

        // Three lanes each way: the pavement is 3 x 3.25 + 1.95 from the middle.
        Assert.Contains(network.Nodes, node => Math.Abs(node.Position.Y - 111.7) < 0.001);
    }

    [Fact]
    public async Task The_two_sides_of_a_road_join_round_its_dead_ends_but_not_across_it()
    {
        await RunAllAsync("road 0,100 200,100");

        WalkNetwork network = Network;

        Assert.Equal(4, network.Edges.Count(edge => edge.Kind == WalkEdgeKind.Corner));
        Assert.DoesNotContain(network.Edges, edge => edge.Kind == WalkEdgeKind.Crossing);
        AssertAllReachable(network);
    }

    [Fact]
    public async Task A_footpath_that_meets_a_road_joins_its_pavement_and_crosses_it()
    {
        await RunAllAsync("road 0,100 200,100", "footpath 100,0 100,200");

        WalkNetwork network = Network;

        WalkEdge crossing = Assert.Single(network.Edges, edge => edge.Kind == WalkEdgeKind.Crossing);
        Assert.Equal(10.4, crossing.Length, 6);
        Assert.Equal(2, network.Edges.Count(edge => edge.Kind == WalkEdgeKind.Footpath));
        AssertAllReachable(network);
    }

    [Fact]
    public async Task A_road_without_pavements_cannot_be_walked()
    {
        await RunAllAsync("road 0,100 200,100 pavements=none", "agent person 0,100");

        CommandResult result = await _interpreter.ExecuteAsync("send a1 200,100");

        Assert.False(result.Succeeded);
        Assert.Equal("There is no way on foot for a1 to n2.", result.Output);
    }

    [Fact]
    public async Task A_person_takes_the_length_of_the_walk_over_its_speed()
    {
        await RunAllAsync("footpath 0,0 140,0", "agent person 0,0", "send a1 140,0");
        Agent person = Simulation.Agents[0];
        Assert.Equal(140, person.Walk!.TotalLength, 6);

        await RunAllAsync("step 99");
        Assert.Equal(AgentState.Travelling, person.State);
        await RunAllAsync("step 2");

        Assert.Equal(AgentState.Arrived, person.State);
        Assert.Equal(NodeAt(140, 0), person.Node);
        Assert.Equal(new Point3(140, 0, 0), person.Position);
    }

    [Fact]
    public async Task People_are_never_in_the_road_except_on_a_crossing()
    {
        for (int i = 100; i <= 300; i += 100)
        {
            await RunAllAsync($"road 50,{i} 350,{i}", $"road {i},50 {i},350");
        }

        string[] ends = ["50,100", "350,300", "100,50", "300,350", "350,100", "50,300"];
        for (int i = 0; i < ends.Length; i++)
        {
            await RunAllAsync($"agent person {ends[i]}", $"send a{i + 1} {ends[(i + 1) % ends.Length]}");
        }

        int crossingTicks = 0;
        for (int tick = 0; tick < 700; tick++)
        {
            Simulation.Step();
            foreach (Agent person in Simulation.Agents.Where(agent => agent.State == AgentState.Travelling))
            {
                if (person.Walk!.Steps[person.WalkStep].Edge.Kind == WalkEdgeKind.Crossing)
                {
                    crossingTicks++;
                    continue;
                }

                double nearest = World.Roads.Segments.Min(segment => DistanceToLine(person.Position, World.Roads.PolylineOf(segment.Id)));
                Assert.True(nearest > RoadSegment.LaneWidth + 0.5, $"a{person.Id.Value} at {person.Position} is {nearest} m from a road's middle.");
            }
        }

        Assert.True(crossingTicks > 0);
        Assert.All(Simulation.Agents, agent => Assert.Equal(AgentState.Arrived, agent.State));
    }

    [Fact]
    public async Task A_person_whose_road_is_taken_away_stops_where_it_is()
    {
        await RunAllAsync("road 0,100 200,100", "agent person 0,100", "send a1 200,100", "step 50");
        Agent person = Simulation.Agents[0];
        Point3 at = person.Position;

        await RunAllAsync("remove s1", "step");

        Assert.Equal(AgentState.Idle, person.State);
        Assert.Equal(at, person.Position);
    }

    [Fact]
    public async Task A_person_carries_on_when_the_road_it_walks_along_is_split()
    {
        await RunAllAsync("road 0,100 200,100", "agent person 0,100", "send a1 200,100", "step 20", "road 100,0 100,200", "step");
        Agent person = Simulation.Agents[0];
        Assert.Equal(AgentState.Travelling, person.State);

        await RunAllAsync("step 200");

        Assert.Equal(AgentState.Arrived, person.State);
        Assert.Equal(NodeAt(200, 100), person.Node);
    }

    [Fact]
    public async Task A_person_sent_beside_a_building_stands_on_the_pavement_of_its_side()
    {
        await RunAllAsync("road 0,100 200,100", "agent person 0,100");
        SegmentId road = World.Roads.Segments.Single().Id;
        Agent person = Simulation.Agents[0];

        Assert.True(((AgentTechnique)Simulation.Technique).Send(World, person, new RoadPoint(road, 100, OnLeft: false)));
        await RunAllAsync("step 200");

        Assert.Equal(AgentState.Arrived, person.State);
        Assert.Equal(100, person.Position.X, 6);
        Assert.Equal(94.8, person.Position.Y, 6);
    }

    [Fact]
    public async Task The_renderer_walks_people_round_the_corner_between_snapshots()
    {
        await RunAllAsync("road 0,100 100,100", "road 100,100 100,200", "agent person 0,100", "send a1 100,200", "step 62");
        SimulationSnapshot first = SnapshotBuilder.From(Simulation, playbackSpeed: 10);
        Simulation.Step();
        for (int i = 0; i < 9; i++)
        {
            Simulation.Step();
        }

        SimulationSnapshot second = SnapshotBuilder.From(Simulation, playbackSpeed: 10);
        WalkLocationSnapshot walk = first.Agents[0].OnWalk!;
        Assert.True(walk.Ahead.Count > 2, "The corner should be on the way ahead.");

        var animator = new AgentAnimator();
        var tracker = new SnapshotTracker();
        animator.Apply(tracker.Next(new ReceivedSnapshot(first, 0, 0)), 0);
        animator.Apply(tracker.Next(new ReceivedSnapshot(second, 1, 0)), 1);
        for (double now = 1; now <= 2.5; now += 0.05)
        {
            AgentPose pose = Assert.Single(animator.Step(now));
            double off = walk.Ahead.Skip(1).Select((point, i) => DistanceToLine(
                new Point3(pose.Front.X, pose.Front.Y, 0),
                [new Point3(walk.Ahead[i].X, walk.Ahead[i].Y, 0), new Point3(point.X, point.Y, 0)])).Min();
            Assert.True(off < 0.01, $"{off} m off its way at {now}");
        }
    }

    private static double DistanceToLine(Point3 from, IReadOnlyList<Point3> line)
    {
        double best = double.PositiveInfinity;
        for (int i = 1; i < line.Count; i++)
        {
            double dx = line[i].X - line[i - 1].X, dy = line[i].Y - line[i - 1].Y;
            double squared = (dx * dx) + (dy * dy);
            double t = squared > 0 ? Math.Clamp((((from.X - line[i - 1].X) * dx) + ((from.Y - line[i - 1].Y) * dy)) / squared, 0, 1) : 0;
            double ex = line[i - 1].X + (dx * t) - from.X, ey = line[i - 1].Y + (dy * t) - from.Y;
            best = Math.Min(best, Math.Sqrt((ex * ex) + (ey * ey)));
        }

        return best;
    }

    private static void AssertAllReachable(WalkNetwork network)
    {
        var seen = new HashSet<int> { network.Edges[0].From };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out int node))
        {
            foreach (WalkEdge edge in network.EdgesAt(node))
            {
                int next = edge.From == node ? edge.To : edge.From;
                if (seen.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        Assert.Equal(network.Nodes.Count(node => network.EdgesAt(node.Id).Count > 0), seen.Count);
    }
}
