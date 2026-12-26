using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Joins at the edges of the snapping rules (decision 0011), found by probing the road graph.</summary>
public class RoadJoinEdgeTests
{
    [Fact]
    public void AShallowCrossingJustShortOfANodeDoesNotDoubleTheLastBitOfARoad()
    {
        var roads = new RoadNetwork();
        NodeId west = Add(roads, 0, 0);
        NodeId corner = Add(roads, 100, 0);
        roads.AddRoad(west, corner);
        roads.AddRoad(corner, Add(roads, 100, 50));

        // It crosses the first road 2 cm before the corner and passes within 1 cm of the corner itself.
        roads.AddRoad(Add(roads, 50, -19.992), Add(roads, 150, 20.008));

        var ends = roads.Segments
            .Select(segment => (Math.Min(segment.Start.Value, segment.End.Value), Math.Max(segment.Start.Value, segment.End.Value)))
            .ToList();
        Assert.Equal(ends.Distinct().Count(), ends.Count);
        Assert.Equal(3, roads.SegmentsAt(corner).Count);
    }

    [Fact]
    public void ACrossingWhereAnUnconnectedNodeStandsUsesThatNode()
    {
        var roads = new RoadNetwork();
        NodeId lone = Add(roads, 50, 0);
        roads.AddRoad(Add(roads, 0, 0), Add(roads, 100, 0));

        RoadAddition crossing = roads.AddRoad(Add(roads, 50, -50), Add(roads, 50, 50));

        Assert.Empty(crossing.NewNodes);
        Assert.Equal(4, roads.SegmentsAt(lone).Count);

        // So a road can still start at that place.
        roads.AddRoad(lone, Add(roads, 80, 40));
        Assert.Equal(5, roads.SegmentsAt(lone).Count);
    }

    [Fact]
    public void AnUnconnectedNodeFarAboveACrossingIsLeftAlone()
    {
        var roads = new RoadNetwork();
        NodeId above = roads.AddNode(new Point3(50, 0, 5)).Id;
        roads.AddRoad(Add(roads, 0, 0), Add(roads, 100, 0));

        RoadAddition crossing = roads.AddRoad(Add(roads, 50, -50), Add(roads, 50, 50));

        Assert.Single(crossing.NewNodes);
        Assert.Empty(roads.SegmentsAt(above));
    }

    private static NodeId Add(RoadNetwork roads, double x, double y) => roads.AddNode(new Point3(x, y, 0)).Id;
}
