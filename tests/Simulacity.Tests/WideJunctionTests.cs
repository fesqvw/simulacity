using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Where vehicles stop at junctions of roads with several lanes (decision 0040).</summary>
public class WideJunctionTests
{
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    private readonly World _world = new(new LandGrid(100, 100, 10));
    private readonly NodeId _centre;

    public WideJunctionTests() => _centre = Node(500, 500);

    [Fact]
    public void A_junction_of_one_lane_roads_keeps_the_usual_stop_distance_at_any_angle()
    {
        Road(Node(300, 500), _centre, 1);
        Road(Node(700, 500), _centre, 1);
        Road(Node(640, 640), _centre, 1);

        Junction junction = Junction.At(_world.Roads, _centre)!;

        Assert.All(junction.Arms, arm => Assert.Equal(Radius, junction.StopDistance(arm, Radius)));
        Assert.All(Snapshot().Roads.Segments, segment => Assert.Equal((0, 0), (segment.StopAtStart, segment.StopAtEnd)));
    }

    [Theory]
    [InlineData(2, 2, 500, 700)]
    [InlineData(3, 1, 500, 700)]
    [InlineData(1, 4, 500, 700)]
    [InlineData(3, 2, 640, 640)]
    public void Stop_distances_reach_to_where_the_renderer_draws_the_junction(int across, int side, int x, int y)
    {
        SegmentId west = Road(Node(300, 500), _centre, across);
        SegmentId east = Road(Node(700, 500), _centre, across);
        SegmentId north = Road(Node(x, y), _centre, side);

        Junction junction = Junction.At(_world.Roads, _centre)!;
        var layout = new RoadLayout(Snapshot().Roads);

        foreach (SegmentId id in new[] { west, east, north })
        {
            double core = junction.StopDistance(new JunctionArm(id, AtStart: false), 0);
            Assert.Equal(layout.Setback(id.Value, atStart: false), core, 6);
            Assert.Equal(Math.Max(core, Radius), layout.StopLineAt(id.Value, atStart: false), 6);
        }
    }

    [Theory]
    [InlineData(1, Radius)]
    [InlineData(3, (3 * 3.25) + 0.5 + 0.5)] // The crossing road's half width and the rounded corner.
    public void Vehicles_wait_at_a_red_light_that_far_short_of_the_node(int lanes, double expected)
    {
        NodeId west = Node(300, 500), north = Node(500, 700);
        SegmentId approach = Road(west, _centre, 1);
        Road(_centre, Node(700, 500), 1);
        Road(north, _centre, lanes);
        Road(_centre, Node(500, 300), lanes);
        Junction junction = Junction.At(_world.Roads, _centre)!;
        var arm = new JunctionArm(approach, AtStart: false);
        TrafficSignal signal = Enumerable.Range(0, 100)
            .Select(offset => new TrafficSignal(45, OffsetSeconds: offset))
            .First(s => Enumerable.Range(0, 40).All(t => !junction.IsGreen(arm, s, t)));
        _world.Roads.SetSignal(_centre, signal);
        var simulation = new Simulation(_world);
        Agent agent = simulation.AddAgent(AgentKind.Vehicle, west);
        simulation.SendAgent(agent, north);

        for (int i = 0; i < 40; i++)
        {
            simulation.Step();
        }

        Assert.Equal(200 - expected, agent.DistanceOnStep, 6);
        Assert.Equal(0, agent.CurrentSpeed);
        Assert.Equal(lanes > 1 ? expected : 0, Snapshot().Roads.Segments.Single(s => s.Id == approach.Value).StopAtEnd, 6);
    }

    [Theory]
    [InlineData(30, 0)]
    [InlineData(45, 0)]
    [InlineData(55, 10)]
    [InlineData(200, 10.75)]
    public void A_road_to_another_junction_keeps_room_to_queue_on(double length, double expected)
    {
        NodeId other = Node(500 + length, 500);
        SegmentId link = Road(_centre, other, 1);
        Road(Node(500, 700), _centre, 3);
        Road(_centre, Node(500, 300), 3);
        Road(Node(500 + length, 700), other, 1);
        Road(other, Node(500 + length, 300), 1);

        Junction junction = Junction.At(_world.Roads, _centre)!;

        Assert.Equal(expected, junction.StopDistance(new JunctionArm(link, AtStart: true), 0), 6);
    }

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to, int lanes) =>
        Assert.Single(_world.AddRoad(from, to, null, lanes, lanes, pavements: Pavements.None).Segments).Id;

    private Contracts.SimulationSnapshot Snapshot() => SnapshotBuilder.From(new Simulation(_world));
}
