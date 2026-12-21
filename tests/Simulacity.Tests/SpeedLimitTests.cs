using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Decision 0022: speed limits on road segments.</summary>
public class SpeedLimitTests
{
    private readonly RoadNetwork _roads = new();

    private NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private static PolylineShape Through(params (double X, double Y)[] points) =>
        new(points.Select(point => new Point3(point.X, point.Y, 0)));

    [Fact]
    public void A_new_segment_has_no_limit_and_the_existing_constructor_still_works()
    {
        NodeId a = Node(0, 0), b = Node(10, 0);

        RoadSegment added = _roads.AddSegment(a, b);
        RoadSegment road = Assert.Single(_roads.AddRoad(Node(0, 10), Node(10, 10)).Segments);
        var manual = new RoadSegment(new SegmentId(9), a, b, PolylineShape.Straight);

        Assert.Null(added.SpeedLimit);
        Assert.Null(road.SpeedLimit);
        Assert.Null(manual.SpeedLimit);
        Assert.Null(_roads.SpeedLimitOf(added.Id));
    }

    [Fact]
    public void A_limit_can_be_set_read_changed_and_cleared()
    {
        RoadSegment segment = _roads.AddSegment(Node(0, 0), Node(100, 0));

        RoadSegment set = _roads.SetSpeedLimit(segment.Id, 8.5);

        Assert.Equal(8.5, set.SpeedLimit);
        Assert.Equal(8.5, _roads.SpeedLimitOf(segment.Id));
        Assert.Equal(8.5, _roads.GetSegment(segment.Id).SpeedLimit);
        Assert.Equal(8.5, Assert.Single(_roads.Segments).SpeedLimit);

        _roads.SetSpeedLimit(segment.Id, 20);
        Assert.Equal(20, _roads.SpeedLimitOf(segment.Id));

        _roads.SetSpeedLimit(segment.Id, null);
        Assert.Null(_roads.SpeedLimitOf(segment.Id));
    }

    [Fact]
    public void Setting_a_limit_keeps_the_segment_otherwise_as_it_was()
    {
        NodeId a = Node(0, 0), b = Node(100, 0);
        RoadSegment segment = _roads.AddSegment(a, b, new PolylineShape([new Point3(50, 50, 0)]));
        IReadOnlyList<Point3> polyline = _roads.PolylineOf(segment.Id);

        _roads.SetSpeedLimit(segment.Id, 10);

        RoadSegment now = _roads.GetSegment(segment.Id);
        Assert.Equal((segment.Id, a, b), (now.Id, now.Start, now.End));
        Assert.Same(segment.Shape, now.Shape);
        Assert.Equal(polyline, _roads.PolylineOf(segment.Id));
        Assert.Contains(segment.Id, _roads.SegmentsAt(a));
        Assert.Contains(segment.Id, _roads.SegmentsAt(b));
        Assert.Single(_roads.Segments);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void A_limit_that_is_not_finite_and_above_zero_is_refused_and_changes_nothing(double limit)
    {
        RoadSegment segment = _roads.AddSegment(Node(0, 0), Node(100, 0));
        _roads.SetSpeedLimit(segment.Id, 12);

        Assert.Throws<ArgumentOutOfRangeException>(() => _roads.SetSpeedLimit(segment.Id, limit));

        Assert.Equal(12, _roads.SpeedLimitOf(segment.Id));
    }

    [Fact]
    public void An_unknown_segment_is_a_key_not_found_error()
    {
        Assert.Throws<KeyNotFoundException>(() => _roads.SetSpeedLimit(new SegmentId(5), 10));
        Assert.Throws<KeyNotFoundException>(() => _roads.SetSpeedLimit(new SegmentId(5), null));
        Assert.Throws<KeyNotFoundException>(() => _roads.SpeedLimitOf(new SegmentId(5)));
        Assert.Throws<KeyNotFoundException>(() => _roads.SpeedOn(new SegmentId(5), 10));
    }

    [Fact]
    public void A_vehicle_goes_at_its_own_speed_unless_the_segment_limit_is_lower()
    {
        SegmentId free = _roads.AddSegment(Node(0, 0), Node(100, 0)).Id;
        SegmentId slow = _roads.AddSegment(Node(0, 10), Node(100, 10)).Id;
        SegmentId fast = _roads.AddSegment(Node(0, 20), Node(100, 20)).Id;
        _roads.SetSpeedLimit(slow, 5);
        _roads.SetSpeedLimit(fast, 30);

        Assert.Equal(14, _roads.SpeedOn(free, 14));
        Assert.Equal(5, _roads.SpeedOn(slow, 14));
        Assert.Equal(14, _roads.SpeedOn(fast, 14));
        Assert.Throws<ArgumentOutOfRangeException>(() => _roads.SpeedOn(free, 0));
    }

    [Fact]
    public void Splitting_a_segment_passes_its_limit_to_both_pieces_and_the_new_road_has_none()
    {
        NodeId west = Node(0, 50), east = Node(100, 50);
        SegmentId first = Assert.Single(_roads.AddRoad(west, east).Segments).Id;
        _roads.SetSpeedLimit(first, 8);

        RoadAddition addition = _roads.AddRoad(Node(40, 0), Node(40, 100));

        RoadSplit split = Assert.Single(addition.Splits);
        Assert.Equal(2, split.Pieces.Count);
        Assert.All(split.Pieces, piece => Assert.Equal(8, piece.SpeedLimit));
        Assert.All(split.Pieces, piece => Assert.Equal(8, _roads.SpeedLimitOf(piece.Id)));
        Assert.All(addition.Segments, segment => Assert.Null(segment.SpeedLimit));
    }

    [Fact]
    public void A_segment_split_into_pieces_by_a_road_crossing_it_twice_keeps_its_limit_on_every_piece()
    {
        NodeId west = Node(0, 50), east = Node(100, 50);
        SegmentId line = Assert.Single(_roads.AddRoad(west, east).Segments).Id;
        _roads.SetSpeedLimit(line, 6.25);

        // A road that goes up over the line, along and back down across it: two crossings, so three pieces.
        RoadAddition addition = _roads.AddRoad(Node(20, 0), Node(80, 0), Through((20, 100), (80, 100)));

        RoadSplit split = Assert.Single(addition.Splits);
        Assert.Equal(line, split.Removed);
        Assert.Equal(3, split.Pieces.Count);
        Assert.All(split.Pieces, piece => Assert.Equal(6.25, piece.SpeedLimit));
        Assert.All(addition.Segments, segment => Assert.Null(segment.SpeedLimit));
    }

    [Fact]
    public void A_limited_segment_crossed_by_a_road_that_also_crosses_itself_keeps_its_limit_on_every_piece()
    {
        NodeId west = Node(-20, 50), east = Node(120, 50);
        SegmentId line = Assert.Single(_roads.AddRoad(west, east).Segments).Id;
        _roads.SetSpeedLimit(line, 7);
        NodeId start = Node(0, 0), end = Node(0, 100);

        // A figure of eight (decision 0016), whose crossing is at (50, 50): on the line, which it also crosses at its loop.
        RoadAddition addition = _roads.AddRoad(start, end, Through((100, 100), (100, 0)));

        Assert.NotEmpty(addition.Splits);
        Assert.All(addition.Splits.SelectMany(split => split.Pieces), piece => Assert.Equal(7, piece.SpeedLimit));
        Assert.All(addition.Segments, segment => Assert.Null(segment.SpeedLimit));
        Assert.All(_roads.Segments, segment => Assert.NotEqual(segment.Start, segment.End));
        Assert.Equal(
            _roads.Segments.Count(segment => segment.SpeedLimit == 7),
            addition.Splits.Sum(split => split.Pieces.Count));
    }

    [Fact]
    public void A_road_that_crosses_itself_has_no_limit_on_its_own_pieces()
    {
        RoadAddition addition = _roads.AddRoad(Node(0, 0), Node(0, 100), Through((100, 100), (100, 0)));

        Assert.True(addition.Segments.Count > 1);
        Assert.All(addition.Segments, segment => Assert.Null(segment.SpeedLimit));
    }

    [Fact]
    public void Segments_without_the_spatial_index_pass_the_limit_on_too()
    {
        var roads = new RoadNetwork(useSpatialIndex: false);
        NodeId west = roads.AddNode(new Point3(0, 50, 0)).Id, east = roads.AddNode(new Point3(100, 50, 0)).Id;
        SegmentId first = Assert.Single(roads.AddRoad(west, east).Segments).Id;
        roads.SetSpeedLimit(first, 9);

        RoadAddition addition = roads.AddRoad(roads.AddNode(new Point3(40, 0, 0)).Id, roads.AddNode(new Point3(40, 100, 0)).Id);

        Assert.All(Assert.Single(addition.Splits).Pieces, piece => Assert.Equal(9, piece.SpeedLimit));
    }

    [Fact]
    public void Kilometres_per_hour_convert_to_and_from_metres_per_second()
    {
        Assert.Equal(10, SpeedLimits.FromKilometresPerHour(36), 12);
        Assert.Equal(50, SpeedLimits.ToKilometresPerHour(SpeedLimits.FromKilometresPerHour(50)), 9);
        Assert.Equal(30, SpeedLimits.ToKilometresPerHour(30 / 3.6), 9);
    }
}
