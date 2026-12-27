using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Multi-lane roads in the 3D renderer (decision 0037).</summary>
public class RendererLaneTests
{
    private static readonly LandSnapshot Land = new(20, 20, 10, new LandKind[400], new double[21 * 21]);

    private static readonly Position Centre = new(100, 100, 0), East = new(180, 100, 0), West = new(20, 100, 0),
        North = new(100, 180, 0);

    // A road from each end to the centre node, with the lanes towards the centre and away from it.
    private static RoadsSnapshot Roads(params (Position End, int In, int Out)[] arms) => new(
        [new RoadNodeSnapshot(1, Centre), .. arms.Select((a, i) => new RoadNodeSnapshot(i + 2, a.End))],
        [.. arms.Select((a, i) => new RoadSegmentSnapshot(
            i + 1, i + 2, 1, [a.End, Centre], [new RoadStretchSnapshot(RoadLevelKind.Ground, [a.End, Centre])])
        {
            LanesForward = a.In,
            LanesBackward = a.Out,
        })]);

    [Theory]
    [InlineData(0, 1.625)]
    [InlineData(1, 4.875)]
    [InlineData(7, 24.375)]
    public void Lane_centres_go_out_from_the_middle_line(int lane, double offset) =>
        Assert.Equal(offset, RoadDimensions.LaneCentre(lane));

    [Fact]
    public void A_side_of_a_road_is_as_wide_as_its_lanes()
    {
        Assert.Equal(RoadDimensions.HalfWidth, RoadDimensions.HalfWidthFor(1));
        Assert.Equal(RoadDimensions.OuterHalfWidth, RoadDimensions.OuterHalfWidthFor(1));
        Assert.Equal((12 * 3.25) + RoadDimensions.ShoulderWidth, RoadDimensions.HalfWidthFor(12));
    }

    [Fact]
    public void A_junction_keeps_wide_roads_clear_of_each_other()
    {
        var layout = new RoadLayout(Roads((East, 3, 3), (West, 3, 3), (North, 1, 1)));

        // The side road stops clear of the wide road, and the wide road only needs room for the narrow one.
        Assert.InRange(layout.Setback(3, false), RoadDimensions.HalfWidthFor(3), RoadDimensions.HalfWidthFor(3) + 1);
        Assert.InRange(layout.Setback(1, false), RoadDimensions.HalfWidth, RoadDimensions.HalfWidth + 1);
    }

    [Fact]
    public void A_change_of_width_is_a_gradual_slant()
    {
        var layout = new RoadLayout(Roads((West, 1, 1), (East, 3, 3)));

        double change = RoadDimensions.HalfWidthFor(3) - RoadDimensions.HalfWidth;
        Assert.True(layout.Setback(1, false) >= 2 * change);
        Assert.Equal(layout.Setback(1, false), layout.Setback(2, false));
        RoadJunction junction = layout.Junctions.Single(j => j.Node == 1);
        Assert.All(junction.Edges, edge => Assert.Equal(2, edge.Count));
    }

    [Fact]
    public void Each_incoming_lane_has_a_stop_line_and_lamps_over_it()
    {
        RoadsSnapshot plain = Roads((East, 3, 1), (West, 1, 1), (North, 1, 1));
        var light = new SignalArmSnapshot(1, false, true) { LaneGreens = [false, true, true] };
        RoadsSnapshot roads = plain with { Nodes = [plain.Nodes[0] with { Signals = [light] }, .. plain.Nodes.Skip(1)] };

        SignalPlacement signal = Assert.Single(
            RoadFurniture.Signals(new RoadLayout(roads), roads, new TerrainSurface(Land)));

        // Traffic comes in heading west, so lane 0 is just north of the middle line and the others further north.
        Assert.Equal(3, signal.Lanes.Count);
        for (int lane = 0; lane < 3; lane++)
        {
            Assert.Equal(100 + RoadDimensions.LaneCentre(lane), signal.Lanes[lane].Head.Y, 6);
            Assert.All(signal.Lanes[lane].StopLine, p => Assert.InRange(p.Y - 100, lane * 3.25, (lane + 1) * 3.25));
        }

        Assert.True(signal.Foot.Y > 100 + RoadDimensions.OuterHalfWidthFor(3));
        Assert.False(RoadFurniture.IsGreen(light, 0));
        Assert.True(RoadFurniture.IsGreen(light, 2));
        Assert.True(RoadFurniture.IsGreen(new SignalArmSnapshot(1, false, true), 2));
    }

    [Fact]
    public void Scenery_keeps_off_every_lane_of_a_wide_road()
    {
        // Eight lanes south of an eastbound road, one north of it.
        var roads = new RoadProximity(new RoadsSnapshot(
            [],
            [new RoadSegmentSnapshot(1, 1, 2, [West, East], []) { LanesForward = 8 }]));

        for (double right = 0; right <= 7.5 * 3.25; right += 0.5)
        {
            Assert.True(roads.IsNear(60, 100 - right, 2));
        }

        Assert.True(roads.IsNear(60, 100 - (8 * 3.25) - 3, 7));
        Assert.False(roads.IsNear(60, 110, 7));
    }

    [Fact]
    public void Wide_roads_are_drawn_as_wide_as_their_lanes_with_arrows_before_a_junction()
    {
        var surface = new TerrainSurface(Land);
        var frame = new MapFrame(Land);
        RoadsSnapshot roads = Roads((East, 3, 2), (West, 1, 1), (North, 1, 1));
        RoadSegmentSnapshot wide = roads.Segments[0] with
        {
            ArrowsForward = [TurnArrowsSnapshot.Left, TurnArrowsSnapshot.Through, TurnArrowsSnapshot.Right],
        };
        var layout = new RoadLayout(roads with { Segments = [wide, .. roads.Segments.Skip(1)] });
        var bare = new RoadLayout(roads);

        MeshData drawn = RoadMeshBuilder.BuildRoads(layout, surface, frame).Surface;

        // The road runs west into the node: its incoming lanes are north of the middle line.
        Position[] points = [.. drawn.Positions.Select(frame.ToSimulation).Where(p => p.X > 150)];
        Assert.Equal(100 + RoadDimensions.OuterHalfWidthFor(3), points.Max(p => p.Y), 3);
        Assert.Equal(100 - RoadDimensions.OuterHalfWidthFor(2), points.Min(p => p.Y), 3);
        Assert.True(drawn.Positions.Count > RoadMeshBuilder.BuildRoads(bare, surface, frame).Surface.Positions.Count);
    }
}
