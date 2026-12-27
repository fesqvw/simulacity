using System.Numerics;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Buildings in the 3D renderer: where they stand and their meshes.</summary>
public class RendererBuildingTests
{
    // Four by four cells of 10 m, rising 1 m for every metre or so eastwards if sloped.
    private static LandSnapshot Land(double slope = 0) => new(
        4, 4, 10, new LandKind[16], [.. Enumerable.Range(0, 25).Select(k => (k % 5) * 10 * slope)]);

    private static RoadsSnapshot Roads(RoadLevelKind level, params (double X1, double Y1, double X2, double Y2, double Z)[] roads) =>
        new([], [.. roads.Select((r, i) =>
        {
            Position[] points = [new(r.X1, r.Y1, r.Z), new(r.X2, r.Y2, r.Z)];
            return new RoadSegmentSnapshot(i, 0, 1, points, [new RoadStretchSnapshot(level, points)]);
        })]);

    private static BuildingSite Place(RoadsSnapshot roads, double slope = 0) => BuildingPlacement.Place(
        new BuildingSnapshot(1, BuildingKind.Residential, 1, 1), new TerrainSurface(Land(slope)), new RoadProximity(roads));

    private static readonly RoadsSnapshot NoRoads = new([], []);

    [Fact]
    public void A_building_with_no_road_near_fills_its_cell_but_for_a_margin()
    {
        Assert.Equal(new PlanRect(10.8, 10.8, 19.2, 19.2), Place(NoRoads).Footprint);
    }

    [Fact]
    public void A_building_keeps_clear_of_roads_along_its_cells_edges_and_faces_one()
    {
        RoadsSnapshot roads = Roads(RoadLevelKind.Ground, (0, 20, 40, 20, 0), (20, 0, 20, 40, 0));

        BuildingSite site = Place(roads);

        Assert.Equal(20 - BuildingPlacement.RoadClearance, site.Footprint.North, 1e-6);
        Assert.Equal(20 - BuildingPlacement.RoadClearance, site.Footprint.East, 1e-6);
        Assert.Equal(10.8, site.Footprint.West, 1e-6);
        Assert.Equal(10.8, site.Footprint.South, 1e-6);
        Assert.True(site.Front is Side.North or Side.East);
    }

    [Theory]
    [InlineData(0, 8, 40, 22)]
    [InlineData(5, 0, 35, 40)]
    [InlineData(0, 30, 30, 0)]
    public void A_building_keeps_off_a_road_at_any_angle(double x1, double y1, double x2, double y2)
    {
        RoadsSnapshot roads = Roads(RoadLevelKind.Ground, (x1, y1, x2, y2, 0));
        var near = new RoadProximity(roads);
        BuildingSite site = Place(roads);

        // Any road that doesn't run through the cell leaves room; one that does still leaves a small building.
        Assert.True(site.Footprint.Width >= 3 - 1e-9 && site.Footprint.Depth >= 3 - 1e-9);
        if (!near.Within(new PlanRect(11, 11, 19, 19), 0).Any())
        {
            Assert.Empty(near.Within(site.Footprint, 2.4));
        }
    }

    [Fact]
    public void A_building_on_a_slope_has_a_level_floor_above_the_ground_and_a_foundation_below_it()
    {
        BuildingSite site = Place(NoRoads, slope: 0.3);

        Assert.True(site.Floor >= 0.3 * site.Footprint.East);
        Assert.True(site.Foot < 0.3 * site.Footprint.West);
    }

    [Fact]
    public void A_bridge_over_a_building_limits_its_height()
    {
        BuildingSite site = Place(Roads(RoadLevelKind.Bridge, (0, 15, 40, 15, 8)));

        Assert.Equal(new PlanRect(10.8, 10.8, 19.2, 19.2), site.Footprint);
        Assert.InRange(site.Floor + site.HeadRoom, 3, 7.01);

        var land = Land();
        BuildingMeshes meshes = BuildingMeshBuilder.Build(
            [.. Enum.GetValues<BuildingKind>().Select(k => new BuildingSnapshot((int)k, k, 1, 1))],
            new TerrainSurface(land),
            new MapFrame(land),
            new RoadProximity(Roads(RoadLevelKind.Bridge, (0, 15, 40, 15, 8))));
        Assert.All(meshes.Solid.Positions, p => Assert.True(p.Y < 8));
    }

    [Theory]
    [InlineData(BuildingKind.Residential)]
    [InlineData(BuildingKind.Commercial)]
    [InlineData(BuildingKind.Industrial)]
    public void Building_meshes_are_the_same_every_time_and_stay_over_their_cell(BuildingKind kind)
    {
        var land = Land();
        var frame = new MapFrame(land);
        BuildingMeshes Build() => BuildingMeshBuilder.Build(
            [new BuildingSnapshot(1, kind, 1, 2)], new TerrainSurface(land), frame, new RoadProximity(NoRoads));

        BuildingMeshes meshes = Build();

        Assert.False(meshes.Solid.IsEmpty);
        Assert.False(meshes.Glass.IsEmpty);
        Assert.Equal(meshes.Solid.Positions, Build().Solid.Positions);
        Assert.All(meshes.Solid.Positions.Concat(meshes.Glass.Positions), p =>
        {
            Position at = frame.ToSimulation(p);
            Assert.InRange(at.X, 10, 20);
            Assert.InRange(at.Y, 20, 30);
        });
    }

    [Fact]
    public void Every_wall_faces_outwards_whichever_way_a_building_is_turned()
    {
        var land = Land();
        var frame = new MapFrame(land);
        foreach ((double x1, double y1, double x2, double y2) in new[]
            { (0d, 10d, 40d, 10d), (20d, 0d, 20d, 40d), (0d, 20d, 40d, 20d), (10d, 0d, 10d, 40d) })
        {
            BuildingMeshes meshes = BuildingMeshBuilder.Build(
                [new BuildingSnapshot(1, BuildingKind.Commercial, 1, 1)],
                new TerrainSurface(land),
                frame,
                new RoadProximity(Roads(RoadLevelKind.Ground, (x1, y1, x2, y2, 0))));

            // Glass is only on outside walls, so each pane faces away from the building's middle.
            Vector3 centre = meshes.Glass.Positions.Aggregate(Vector3.Zero, (a, b) => a + b) / meshes.Glass.Positions.Count;
            for (int i = 0; i < meshes.Glass.Positions.Count; i++)
            {
                Vector3 outwards = (meshes.Glass.Positions[i] - centre) with { Y = 0 };
                Assert.True(Vector3.Dot(meshes.Glass.Normals[i], outwards) > 0);
            }
        }
    }
}
