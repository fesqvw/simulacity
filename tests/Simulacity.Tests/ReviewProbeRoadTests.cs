using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>
/// Repros of bugs found by review of the road network, land and buildings. Each is skipped so the suite
/// stays green. Remove the Skip when the bug is fixed.
/// </summary>
public class ReviewProbeRoadTests
{
    [Theory(Skip = "BUG: overlap detection needs near-exact parallelism (RoadNetwork/PlanContact.Parallel, 1e-12 relative), so a road within the snap distance of another along its whole length is accepted unless exactly parallel.")]
    [InlineData(1e-9)]
    [InlineData(0.001)]
    [InlineData(0.009)]
    public void A_road_lying_within_snap_distance_along_another_is_refused(double endOffsetY)
    {
        var roads = new RoadNetwork();
        RoadNode a = roads.AddNode(new Point3(0, 0, 0)), b = roads.AddNode(new Point3(100, 0, 0)), d = roads.AddNode(new Point3(100, endOffsetY, 0));
        roads.AddRoad(a.Id, b.Id);

        // Expected: ArgumentException (runs along s1), as with endOffsetY = 0. Actual: accepted.
        Assert.Throws<ArgumentException>(() => roads.AddRoad(a.Id, d.Id));
    }

    [Fact(Skip = "BUG: RoadNetwork.NodeAt gives a meeting node the average height, which moves the ends of both roads' pieces by up to 0.5 m, so a bridge can drop to ground level over water.")]
    public void Meeting_a_road_at_the_shore_does_not_put_a_bridge_at_ground_level_over_water()
    {
        var land = new LandGrid(4, 1, 10);
        var world = new World(land);
        world.SetLand(2, 0, 3, 0, LandType.Water);
        RoadNode r1 = world.Roads.AddNode(new Point3(0, 5, 1.1)), r2 = world.Roads.AddNode(new Point3(40, 5, 1.1));
        world.AddRoad(r1.Id, r2.Id); // a bridge over the water
        RoadNode x1 = world.Roads.AddNode(new Point3(20, 0, 0.3)), x2 = world.Roads.AddNode(new Point3(20, 10, 0.3));
        world.AddRoad(x1.Id, x2.Id); // ground road along the shore, 0.8 m below the bridge: they meet at node z = 0.7

        foreach (RoadSegment segment in world.Roads.Segments)
        {
            Assert.False(RoadProfile.TryFindGroundLevelWater(land, world.Roads.PolylineOf(segment.Id), out Point3 where), $"{segment.Id} runs at ground level over water near {where}");
        }

        world.SetCornerElevation(0, 0, 0); // currently throws "Road s3 would then run at ground level through water"
    }

    [Fact(Skip = "BUG: same cause: a bridge over a building becomes a ground road through it when an unrelated road meets it on the building's edge.")]
    public void Meeting_a_road_on_a_buildings_edge_does_not_bring_a_bridge_down_through_it()
    {
        var land = new LandGrid(4, 1, 10);
        var world = new World(land);
        RoadNode r1 = world.Roads.AddNode(new Point3(0, 5, 1.1)), r2 = world.Roads.AddNode(new Point3(40, 5, 1.1));
        world.AddRoad(r1.Id, r2.Id);
        world.AddBuilding(BuildingType.Residential, 2, 0);
        RoadNode x1 = world.Roads.AddNode(new Point3(20, 0, 0.3)), x2 = world.Roads.AddNode(new Point3(20, 10, 0.3));
        world.AddRoad(x1.Id, x2.Id);

        Assert.False(BuildingRules.TryFindRoadThroughCell(land, world.Roads, 2, 0, out _));
    }

    [Fact(Skip = "BUG: a road that starts on the middle of another road and later passes through its own start gets two nodes in that place, so the roads aren't joined.")]
    public void A_road_passing_through_its_own_start_on_another_road_uses_one_node()
    {
        var roads = new RoadNetwork();
        RoadNode s1 = roads.AddNode(new Point3(-10, 0, 0)), s2 = roads.AddNode(new Point3(10, 0, 0));
        RoadNode start = roads.AddNode(new Point3(0, 0, 0)), end = roads.AddNode(new Point3(-10, 10, 0));
        roads.AddRoad(s1.Id, s2.Id);
        roads.AddRoad(start.Id, end.Id, new PolylineShape([new Point3(10, 10, 0), new Point3(10, -10, 0)]));

        // Actual: n3 (road start, joined to the first road) and n5 (where the road passes again) are both at (0, 0).
        Assert.Equal(1, roads.Nodes.Count(node => Math.Abs(node.Position.X) < 0.01 && Math.Abs(node.Position.Y) < 0.01));
    }
}
