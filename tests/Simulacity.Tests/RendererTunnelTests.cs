using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

public class RendererTunnelTests
{
    // Flat land, 200 m by 100 m, and a road from west to east that dips 8 m down and comes up again.
    private static readonly LandSnapshot Land = new(
        20, 10, 10, [.. Enumerable.Repeat(LandKind.Ground, 200)], [.. Enumerable.Repeat(0.0, 21 * 11)]);

    private static RoadsSnapshot Dip()
    {
        static Position At(double x, double z) => new(x, 55, z);
        Position[] points = [At(10, 0), At(80, -8), At(120, -8), At(190, 0)];
        var road = new RoadSegmentSnapshot(1, 1, 2, points, [
            new(RoadLevelKind.Ground, [At(10, 0), At(18.75, -1)]),
            new(RoadLevelKind.Tunnel, [At(18.75, -1), At(80, -8), At(120, -8), At(181.25, -1)]),
            new(RoadLevelKind.Ground, [At(181.25, -1), At(190, 0)])]);
        return new RoadsSnapshot([new(1, At(10, 0)), new(2, At(190, 0))], [road]);
    }

    [Fact]
    public void A_cutting_leads_down_to_where_a_portal_fits()
    {
        var ground = new TerrainSurface(Land);

        IReadOnlyList<TunnelCut> cuts = TunnelCuts.Find(Dip(), [], ground);

        Assert.Equal(2, cuts.Count);
        Position portal = cuts[0].Samples[cuts[0].PortalIndex];
        Assert.True(portal.Z < -5, $"The portal is at {portal.Z}");
        TerrainSurface cut = ground.WithCuts(cuts);
        Assert.Equal(portal.Z, cut.HeightAt(portal.X, portal.Y), 2);
        Assert.Equal(0, cut.GroundAt(portal.X, portal.Y));
        Assert.Equal(0, cut.HeightAt(portal.X, portal.Y + 20));
    }

    [Fact]
    public void The_ground_is_taken_away_over_the_cutting_but_not_over_the_tunnel()
    {
        var ground = new TerrainSurface(Land);
        TerrainSurface cut = ground.WithCuts(TunnelCuts.Find(Dip(), [], ground));
        var frame = new MapFrame(Land);

        MeshData mesh = TerrainMeshBuilder.Build(cut, frame, false).Ground;

        // The area of level ground left, and the area that was there.
        double area = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            System.Numerics.Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]],
                c = mesh.Positions[mesh.Indices[i + 2]];
            area += System.Numerics.Vector3.Cross(b - a, c - a).Length() / 2;
        }

        double open = cut.Cuts.Sum(c => (c.Left + c.Right)
            * Math.Abs(c.Samples[c.PortalIndex].X - c.Samples[0].X));
        Assert.Equal((200 * 100) - open, area, 1.0);
    }

    [Fact]
    public void A_cutting_stops_short_of_a_building()
    {
        var ground = new TerrainSurface(Land);
        BuildingSnapshot inTheWay = new(1, BuildingKind.Residential, 3, 5);

        TunnelCut cut = TunnelCuts.Find(Dip(), [inTheWay], ground)[0];

        Assert.True(cut.Samples[cut.PortalIndex].X < 30);
    }
}
