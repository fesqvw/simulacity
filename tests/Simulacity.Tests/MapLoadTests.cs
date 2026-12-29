using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

public class MapLoadTests
{
    private static NodeData Node(double x, double y, double z = 0) => new(new Point3(x, y, z));

    private static SegmentData Road(int start, int end) => new(start, end, []);

    private static MapData Map(IReadOnlyList<NodeData> nodes, params SegmentData[] segments) =>
        new(LandData.Flat(20, 20, 10), nodes, segments);

    [Fact]
    public void Segments_meet_only_where_they_name_the_same_node()
    {
        MapData map = Map([Node(0, 50), Node(100, 50), Node(50, 0), Node(50, 100)], Road(0, 1), Road(2, 3));

        World world = World.Load(map, out IReadOnlyList<MapIssue> warnings);

        Assert.Equal(2, world.Roads.Segments.Count);
        Assert.Equal(4, world.Roads.Nodes.Count);
        MapIssue warning = Assert.Single(warnings);
        Assert.Equal(MapIssueKind.CrossingWithoutJunction, warning.Kind);
        Assert.Equal(new Point3(50, 50, 0), warning.Where);
    }

    [Fact]
    public void Roads_at_different_heights_and_at_shared_nodes_are_no_warning()
    {
        MapData map = Map(
            [Node(0, 50), Node(100, 50), Node(50, 0, 6), Node(50, 100, 6), Node(100, 100)],
            Road(0, 1), Road(2, 3), Road(1, 4));

        World.Load(map, out IReadOnlyList<MapIssue> warnings);

        Assert.Empty(warnings);
    }

    [Fact]
    public void Overlaps_and_nodes_in_one_place_are_warned_of()
    {
        MapData map = Map([Node(0, 50), Node(100, 50), Node(0, 50), Node(80, 50)], Road(0, 1), Road(2, 3));

        World.Load(map, out IReadOnlyList<MapIssue> warnings);

        Assert.Contains(warnings, issue => issue.Kind == MapIssueKind.Overlap);
        Assert.Contains(warnings, issue => issue.Kind == MapIssueKind.NodesTogether);
    }

    [Fact]
    public void Every_broken_rule_is_reported_and_nothing_loads()
    {
        var cells = new LandType[400];
        cells[(5 * 20) + 5] = LandType.Water;
        cells[(10 * 20) + 10] = LandType.Water;
        MapData map = new(
            new LandData(20, 20, 10, cells, new double[441]),
            [Node(0, 55), Node(100, 55), Node(0, 155), Node(100, 155), Node(100, 195)],
            [Road(0, 1), Road(2, 3), new SegmentData(3, 4, []) { Kind = RoadKind.Rail }])
        {
            Buildings = [new BuildingData(BuildingType.Residential, 10, 10), new BuildingData(BuildingType.Commercial, 3, 15)],
        };

        MapRuleException refused = Assert.Throws<MapRuleException>(() => World.Load(map, out _));

        Assert.Equal(
            [MapIssueKind.RoadInWater, MapIssueKind.RoadThroughBuilding, MapIssueKind.RailMeetsRoad, MapIssueKind.BuildingInWater],
            refused.Issues.Where(issue => issue.IsError).Select(issue => issue.Kind));
        Assert.Equal(1, refused.Issues.Single(i => i.Kind == MapIssueKind.RoadThroughBuilding).Building);
        Assert.Equal(refused.Issues.Count, World.Check(map).Count);
    }

    [Fact]
    public void Data_that_does_not_hang_together_is_refused()
    {
        Assert.Throws<ArgumentException>(() => World.Load(Map([Node(0, 0)], Road(0, 1)), out _));
        Assert.Throws<ArgumentException>(() => World.Load(Map([Node(0, 0), Node(1, 1)], Road(0, 0)), out _));
        Assert.Throws<ArgumentException>(() => World.Load(Map([Node(double.NaN, 0)]), out _));
        Assert.Throws<ArgumentException>(
            () => World.Load(new MapData(new LandData(2, 2, 10, new LandType[3], new double[9]), [], []), out _));
    }

    [Fact]
    public void A_loaded_map_can_be_edited_as_any_other()
    {
        World world = World.Load(Map([Node(0, 50), Node(100, 50)], Road(0, 1)), out _);

        world.SetLand(0, 10, 19, 12, LandType.Water);
        RoadNode south = world.Roads.AddNode(new Point3(50, 0, 0));
        RoadNode north = world.Roads.AddNode(new Point3(50, 90, 0));
        RoadAddition added = world.AddRoad(south.Id, north.Id);

        Assert.Equal(2, added.Segments.Count);
        Assert.Equal(4, world.Roads.Segments.Count);
    }
}
