using System.Diagnostics;
using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>
/// Variants of the review's road bugs: meeting heights and overlaps (decision 0025), roads through their
/// own ends, and roads far longer than the map.
/// </summary>
public class RoadMeetingFixTests
{
    private readonly RoadNetwork _roads = new();

    private NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private static PolylineShape Through(params (double X, double Y)[] points) =>
        new(points.Select(point => new Point3(point.X, point.Y, 0)));

    private static World RiverWorld()
    {
        var world = new World(new LandGrid(4, 1, 10));
        world.SetLand(2, 0, 3, 0, LandType.Water);
        return world;
    }

    private static NodeId Node(World world, double x, double y, double z) => world.Roads.AddNode(new Point3(x, y, z)).Id;

    [Fact]
    public void A_meeting_does_not_move_the_road_already_there()
    {
        _roads.AddRoad(Node(0, 0, 1.1), Node(40, 0, 1.1));

        RoadAddition addition = _roads.AddRoad(Node(20, -10, 0.3), Node(20, 10, 0.3));

        Assert.Equal(1.1, Assert.Single(addition.NewNodes).Position.Z, precision: 9);
        Assert.All(
            Assert.Single(addition.Splits).Pieces.SelectMany(piece => _roads.PolylineOf(piece.Id)),
            point => Assert.Equal(1.1, point.Z, precision: 9));
    }

    [Fact]
    public void A_t_junction_that_would_lower_a_bridge_into_water_is_refused_and_changes_nothing()
    {
        World world = RiverWorld();
        world.AddRoad(Node(world, 0, 5, 1.1), Node(world, 40, 5, 1.1));
        NodeId shore = Node(world, 20, 0, 0.3), onBridge = Node(world, 20, 5, 0.3);
        int nodes = world.Roads.Nodes.Count;

        Assert.Throws<ArgumentException>(() => world.AddRoad(shore, onBridge));

        Assert.Single(world.Roads.Segments);
        Assert.Equal(nodes, world.Roads.Nodes.Count);
    }

    [Fact]
    public void A_junction_that_would_bend_a_road_down_through_a_building_is_refused_and_changes_nothing()
    {
        var world = new World(new LandGrid(4, 4, 10));
        world.AddRoad(Node(world, 0, 5, 0), Node(world, 40, 5, 0));
        world.AddBuilding(BuildingType.Residential, 2, 2);
        // A bridge all the way across the building's cell, until meeting the road at y = 5 pulls its end down.
        NodeId north = Node(world, 25, 40, 1.1), south = Node(world, 25, 0, 0.95);

        ArgumentException error = Assert.Throws<ArgumentException>(() => world.AddRoad(north, south));

        Assert.Contains("Where the roads join", error.Message, StringComparison.Ordinal);
        Assert.Contains("building", error.Message, StringComparison.Ordinal);
        Assert.Single(world.Roads.Segments);
    }

    [Fact]
    public void A_junction_that_would_turn_a_pass_over_into_a_loose_crossing_is_refused_and_changes_nothing()
    {
        _roads.AddRoad(Node(0, 0), Node(100, 0));
        _roads.AddRoad(Node(0, 1, -0.7), Node(100, 1, -0.7));
        NodeId south = Node(50, -10, 0.5), north = Node(50, 10, 0.5);
        int nodes = _roads.Nodes.Count;

        // It passes 1.2 m over the second road, until the junction with the first pulls it down to 0.
        ArgumentException error = Assert.Throws<ArgumentException>(() => _roads.AddRoad(south, north));

        Assert.Contains("without a junction", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, _roads.Segments.Count);
        Assert.Equal(nodes, _roads.Nodes.Count);
    }

    [Fact]
    public void A_road_passing_through_its_own_end_on_another_road_uses_one_node()
    {
        _roads.AddRoad(Node(-10, 0), Node(10, 0));
        NodeId start = Node(-10, 10), end = Node(0, 0);

        _roads.AddRoad(start, end, Through((0, -10), (0, 10), (10, 10), (10, -10)));

        Assert.Single(_roads.Nodes, node => Math.Abs(node.Position.X) < 0.01 && Math.Abs(node.Position.Y) < 0.01);
        Assert.Equal(5, _roads.SegmentsAt(end).Count);
    }

    [Fact]
    public void A_road_passing_through_its_own_start_across_a_third_road_uses_one_node()
    {
        _roads.AddRoad(Node(-10, 0), Node(10, 0));
        NodeId start = Node(0, 0), end = Node(-10, 10);

        _roads.AddRoad(start, end, Through((0, 10), (10, 10), (-10, -10)));

        Assert.Single(_roads.Nodes, node => Math.Abs(node.Position.X) < 0.01 && Math.Abs(node.Position.Y) < 0.01);
        Assert.Equal(5, _roads.SegmentsAt(start).Count);
    }

    [Theory]
    [InlineData(0.005, 1e-9)]
    [InlineData(0, 0.005)]
    [InlineData(-0.009, 0.009)]
    public void A_road_beside_another_within_snap_distance_is_refused_without_a_shared_node(double fromY, double toY)
    {
        _roads.AddRoad(Node(0, 0), Node(100, 0));
        NodeId a = Node(20, fromY), b = Node(80, toY);

        Assert.Throws<ArgumentException>(() => _roads.AddRoad(a, b));
    }

    [Fact]
    public void A_road_of_short_pieces_alongside_another_is_refused()
    {
        _roads.AddRoad(Node(0, 0), Node(100, 0));
        NodeId a = Node(20, 0.001), b = Node(20.4, 0.001);

        Assert.Throws<ArgumentException>(() => _roads.AddRoad(a, b, Through((20.1, 0.002), (20.2, 0.001), (20.3, 0.002))));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(30)]
    [InlineData(90)]
    [InlineData(178)]
    public void Roads_that_fork_or_cross_at_an_angle_do_not_count_as_overlapping(double degrees)
    {
        double angle = degrees * Math.PI / 180;
        NodeId centre = Node(0, 0);
        _roads.AddRoad(centre, Node(100, 0));

        _roads.AddRoad(centre, Node(100 * Math.Cos(angle), 100 * Math.Sin(angle)));
        _roads.AddRoad(Node(50 - (20 * Math.Cos(angle)), -20 * Math.Sin(angle), 0), Node(50 + (20 * Math.Cos(angle)), 20 * Math.Sin(angle), 0));

        Assert.True(_roads.Segments.Count >= 4);
    }

    [Fact]
    public void A_very_long_road_costs_no_more_than_the_part_over_the_map()
    {
        var world = new World(new LandGrid(10, 10, 10));
        world.SetLand(5, 0, 5, 9, LandType.Water);
        var watch = Stopwatch.StartNew();

        Assert.Throws<ArgumentException>(
            () => world.AddRoad(Node(world, -1e8, 15, 0), Node(world, 1e8, 15, 0)));
        RoadSegment bridge = Assert.Single(world.AddRoad(Node(world, -1e8, 35, 5), Node(world, 1e8, 35, 5)).Segments);
        IReadOnlyList<RoadStretch> stretches = world.StretchesOf(bridge.Id);
        world.AddRoad(Node(world, 15, -1e8, 5), Node(world, 1e8, 1e8, 5));
        world.SetCornerElevation(0, 0, 1);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal([RoadLevel.Ground, RoadLevel.Bridge, RoadLevel.Ground], stretches.Select(stretch => stretch.Level));
        Assert.Equal(0, stretches[1].Points[0].X, precision: 1);
        Assert.Equal(100, stretches[1].Points[^1].X, precision: 1);
    }
}
