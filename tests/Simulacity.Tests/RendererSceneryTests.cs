using System.Numerics;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Trees, shores and daylight in the 3D renderer.</summary>
public class RendererSceneryTests
{
    // Forty by forty cells of 10 m, flat, with a strip of water down the middle.
    private static readonly LandSnapshot Land = new(
        40, 40, 10,
        [.. Enumerable.Range(0, 1600).Select(k => k % 40 is 20 or 21 ? LandKind.Water : LandKind.Ground)],
        new double[41 * 41]);

    private static readonly RoadsSnapshot Roads = new(
        [], [new RoadSegmentSnapshot(1, 0, 1, [new(0, 100, 0), new(400, 100, 0)], [])]);

    [Fact]
    public void Trees_stand_only_on_unused_ground_and_are_the_same_every_time()
    {
        var surface = new TerrainSurface(Land);
        var roads = new RoadProximity(Roads);
        BuildingSnapshot[] buildings =
            [.. Enumerable.Range(0, 100).Select(k => new BuildingSnapshot(k, BuildingKind.Residential, k % 10, (k / 10) + 20))];

        IReadOnlyList<PlacedTree> trees = TreePlacement.Place(surface, roads, buildings);

        Assert.InRange(trees.Count, 20, 800);
        Assert.Equal(trees, TreePlacement.Place(surface, roads, buildings));
        Assert.All(trees, t =>
        {
            (int x, int y) = surface.CellAt(t.Position.X, t.Position.Y);
            Assert.False(surface.IsWater(x, y));
            Assert.True(Math.Abs(t.Position.Y - 100) >= TreePlacement.RoadClearance);
            Assert.False(t.Position.X < 100 && t.Position.Y is > 200 and < 300);
        });
    }

    [Theory]
    [InlineData(TreeKind.Broadleaf)]
    [InlineData(TreeKind.Conifer)]
    public void A_tree_is_a_metre_tall_on_the_origin(TreeKind kind)
    {
        MeshData mesh = TreeMeshBuilder.Build(kind);

        Assert.Equal(0, mesh.Positions.Min(p => p.Y));
        Assert.Equal(1, mesh.Positions.Max(p => p.Y));
    }

    [Fact]
    public void Sand_lines_the_water_on_dry_land_facing_up_and_leaves_room_for_roads()
    {
        var frame = new MapFrame(Land);

        MeshData sand = ShoreBuilder.Build(new TerrainSurface(Land), frame, new RoadProximity(Roads));

        Assert.False(sand.IsEmpty);
        Assert.All(sand.Normals, n => Assert.True(n.Y > 0.9f));
        Assert.All(sand.Positions, p =>
        {
            Position at = frame.ToSimulation(p);
            Assert.True(at.X is >= 197 and <= 200.001 or >= 219.999 and <= 223);
            Assert.True(Math.Abs(at.Y - 100) > 1);
        });
    }

    [Fact]
    public void The_sun_goes_from_east_through_south_to_west_and_stays_high_enough_to_see_by()
    {
        Vector3 morning = Daylight.At(7).TowardsSun, noon = Daylight.At(12).TowardsSun, evening = Daylight.At(18).TowardsSun;

        Assert.True(morning.X > 0.5f);
        Assert.True(noon.Z > 0); // South is +z in view coordinates.
        Assert.True(evening.X < -0.5f);
        for (double hour = 0; hour < 24; hour += 0.25)
        {
            Daylight light = Daylight.At(hour);
            Assert.Equal(1, light.TowardsSun.Length(), 1e-5);
            Assert.True(light.TowardsSun.Y > 0.4f);
            Assert.True(light.SunEnergy > 0.2f);
        }

        Assert.True(Daylight.At(6).SunEnergy > 1);
        Assert.True(Daylight.At(0).SunEnergy < 0.5f);
    }
}
