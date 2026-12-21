using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Decision 0016: a road that crosses or touches itself, and nodes in the same place.</summary>
public class RoadSelfCrossingTests
{
    private readonly RoadNetwork _roads = new();

    private NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private static PolylineShape Through(params (double X, double Y, double Z)[] points) =>
        new(points.Select(point => new Point3(point.X, point.Y, point.Z)));

    private static PolylineShape Through(params (double X, double Y)[] points) =>
        new(points.Select(point => new Point3(point.X, point.Y, 0)));

    private void AssertNoLoopSegments() =>
        Assert.All(_roads.Segments, segment => Assert.NotEqual(segment.Start, segment.End));

    [Fact]
    public void A_figure_of_eight_is_split_at_its_crossing_and_its_loop_is_cut_halfway()
    {
        NodeId start = Node(0, 0), end = Node(0, 100);

        // (0,0) to (100,100) crosses (100,0) to (0,100) at (50,50).
        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 100), (100, 0)));

        Assert.Equal(2, addition.NewNodes.Count);
        RoadNode crossing = addition.NewNodes[0], halfway = addition.NewNodes[1];
        Assert.Equal(new Point3(50, 50, 0), crossing.Position);
        Assert.Equal(new Point3(100, 50, 0), halfway.Position);

        Assert.Equal(
            [(start, crossing.Id), (crossing.Id, halfway.Id), (halfway.Id, crossing.Id), (crossing.Id, end)],
            addition.Segments.Select(segment => (segment.Start, segment.End)));
        Assert.Empty(addition.Splits);
        Assert.Equal(4, _roads.SegmentsAt(crossing.Id).Count);
        AssertNoLoopSegments();

        // The pieces add up to the whole road.
        double whole = (Math.Sqrt(2) * 100 * 2) + 100;
        Assert.Equal(whole, addition.Segments.Sum(segment => _roads.LengthOf(segment.Id)), precision: 6);
    }

    [Fact]
    public void A_road_that_passes_over_itself_is_not_split()
    {
        NodeId start = Node(0, 0, 0), end = Node(0, 100, 6);

        // The second diagonal is 6 m above the first one where they cross.
        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 100, 0), (100, 0, 6)));

        Assert.Single(addition.Segments);
        Assert.Empty(addition.NewNodes);
    }

    [Fact]
    public void A_road_that_crosses_itself_within_the_height_tolerance_meets_halfway()
    {
        NodeId start = Node(0, 0, 0), end = Node(0, 100, 0.5);

        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 100, 0), (100, 0, 0.5)));

        Assert.Equal(0.25, addition.NewNodes[0].Position.Z, precision: 9);
        Assert.Equal(4, addition.Segments.Count);
    }

    [Fact]
    public void A_road_that_touches_one_of_its_own_bends_is_split_there()
    {
        NodeId start = Node(0, 100), end = Node(0, 0);

        // The road comes back to (50, 50), where it had a bend before.
        RoadAddition addition = _roads.AddRoad(start, end, Through((50, 50), (100, 100), (100, 0), (50, 50)));

        Assert.Equal(2, addition.NewNodes.Count);
        Assert.Equal(new Point3(50, 50, 0), addition.NewNodes[0].Position);
        Assert.Equal(4, addition.Segments.Count);
        Assert.Equal(4, _roads.SegmentsAt(addition.NewNodes[0].Id).Count);
        AssertNoLoopSegments();
    }

    [Fact]
    public void A_road_that_ends_on_itself_makes_a_loop_at_its_end_node()
    {
        NodeId start = Node(0, 0), end = Node(50, 0);

        // Ends at (50, 0), which lies on its own first stretch.
        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 0), (100, 100), (50, 100)));

        RoadNode halfway = Assert.Single(addition.NewNodes);
        Assert.Equal(
            [(start, end), (end, halfway.Id), (halfway.Id, end)],
            addition.Segments.Select(segment => (segment.Start, segment.End)));
        Assert.Equal(50, _roads.LengthOf(addition.Segments[0].Id), precision: 9);
        Assert.Equal(3, _roads.SegmentsAt(end).Count);
        AssertNoLoopSegments();
    }

    [Fact]
    public void A_road_that_passes_through_its_own_start_makes_a_loop_at_the_start_node()
    {
        NodeId start = Node(0, 0), end = Node(-50, -50);

        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 0), (100, 100), (0, 0)));

        RoadNode halfway = Assert.Single(addition.NewNodes);
        Assert.Equal(
            [(start, halfway.Id), (halfway.Id, start), (start, end)],
            addition.Segments.Select(segment => (segment.Start, segment.End)));
        Assert.Equal(3, _roads.SegmentsAt(start).Count);
        AssertNoLoopSegments();
    }

    [Fact]
    public void A_self_crossing_at_the_crossing_with_another_road_shares_one_node()
    {
        NodeId south = Node(50, 0), north = Node(50, 100);
        SegmentId other = Assert.Single(_roads.AddRoad(south, north).Segments).Id;
        NodeId start = Node(0, 0), end = Node(0, 100);

        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 100), (100, 0)));

        RoadNode crossing = addition.NewNodes[0];
        Assert.Equal(2, addition.NewNodes.Count);
        Assert.Equal(other, Assert.Single(addition.Splits).Removed);
        Assert.Equal(6, _roads.SegmentsAt(crossing.Id).Count);
        Assert.Equal(1, _roads.Nodes.Count(node => Math.Abs(node.Position.X - 50) < 1e-6 && Math.Abs(node.Position.Y - 50) < 1e-6));
        AssertNoLoopSegments();
    }

    [Fact]
    public void A_road_that_would_run_back_along_itself_is_refused_and_changes_nothing()
    {
        NodeId start = Node(0, 0), end = Node(60, 40);
        int nodes = _roads.Nodes.Count;

        ArgumentException error = Assert.Throws<ArgumentException>(
            () => _roads.AddRoad(start, end, Through((100, 0), (50, 0))));

        Assert.Contains("itself", error.Message, StringComparison.Ordinal);
        Assert.Empty(_roads.Segments);
        Assert.Equal(nodes, _roads.Nodes.Count);
    }

    [Fact]
    public void A_road_whose_two_ends_are_at_the_same_place_is_refused()
    {
        NodeId start = Node(0, 0), end = Node(0, 0);
        int nodes = _roads.Nodes.Count;

        Assert.Throws<ArgumentException>(
            () => _roads.AddRoad(start, end, Through((100, 0), (100, 100), (0, 100))));

        Assert.Empty(_roads.Segments);
        Assert.Equal(nodes, _roads.Nodes.Count);
    }

    [Fact]
    public void A_road_that_ends_at_another_node_in_the_same_place_is_refused_and_changes_nothing()
    {
        NodeId south = Node(50, 0), deadEnd = Node(50, 50);
        _roads.AddRoad(south, deadEnd);
        NodeId west = Node(0, 50), duplicate = Node(50, 50);
        int nodes = _roads.Nodes.Count;

        ArgumentException error = Assert.Throws<ArgumentException>(() => _roads.AddRoad(west, duplicate));

        Assert.Contains(deadEnd.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains(duplicate.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Single(_roads.Segments);
        Assert.Equal(nodes, _roads.Nodes.Count);
    }

    [Fact]
    public void A_refusal_for_nodes_in_the_same_place_happens_before_any_junction_is_added()
    {
        _roads.AddRoad(Node(20, 0), Node(20, 100));
        NodeId south = Node(60, 0), deadEnd = Node(60, 50);
        _roads.AddRoad(south, deadEnd);
        NodeId west = Node(0, 50), duplicate = Node(60, 50);
        int nodes = _roads.Nodes.Count;

        // It would cross the first road at (20, 50), then end on the duplicate of a node.
        Assert.Throws<ArgumentException>(() => _roads.AddRoad(west, duplicate));

        Assert.Equal(2, _roads.Segments.Count);
        Assert.Equal(nodes, _roads.Nodes.Count);
    }

    [Fact]
    public void Using_the_existing_node_instead_joins_the_roads()
    {
        NodeId south = Node(50, 0), deadEnd = Node(50, 50);
        _roads.AddRoad(south, deadEnd);
        NodeId west = Node(0, 50);

        Assert.True(_roads.TryFindNode(new Point3(50, 50, 0), out RoadNode? existing));
        RoadAddition addition = _roads.AddRoad(west, existing.Id);

        Assert.Single(addition.Segments);
        Assert.Equal(2, _roads.SegmentsAt(deadEnd).Count);
    }

    [Fact]
    public void A_road_starting_at_another_node_in_the_same_place_is_refused()
    {
        NodeId west = Node(0, 50), east = Node(100, 50);
        _roads.AddRoad(west, east);
        NodeId onRoad = Node(50, 50), spare = Node(50, 50);
        _roads.AddRoad(Node(50, 0), onRoad);

        // `spare` sits on the junction node `onRoad`, so a road from it would have to join both.
        Assert.Throws<ArgumentException>(() => _roads.AddRoad(spare, Node(50, 100)));
    }

    [Fact]
    public void Nodes_in_the_same_place_at_different_heights_are_not_a_clash()
    {
        NodeId south = Node(50, 0), deadEnd = Node(50, 50);
        _roads.AddRoad(south, deadEnd);
        NodeId west = Node(0, 50), above = Node(50, 50, 6);

        RoadAddition addition = _roads.AddRoad(west, above);

        Assert.Single(addition.Segments);
        Assert.Single(_roads.SegmentsAt(deadEnd));
    }
}
