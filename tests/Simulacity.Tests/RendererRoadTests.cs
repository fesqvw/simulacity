using System.Numerics;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>The roads of the 3D renderer: layout, draping, structures and furniture.</summary>
public class RendererRoadTests
{
    // 10 × 10 cells of 10 m, flat except for any raised corners.
    private static LandSnapshot Land(params (int I, int J, double Z)[] raised)
    {
        var corners = new double[11 * 11];
        foreach ((int i, int j, double z) in raised)
        {
            corners[(j * 11) + i] = z;
        }

        return new LandSnapshot(10, 10, 10, new LandKind[100], corners);
    }

    private static RoadSegmentSnapshot Segment(
        int id, int start, int end, (RoadLevelKind Level, Position[] Points)[] stretches) =>
        new(
            id, start, end,
            [.. stretches.SelectMany((s, i) => s.Points.Skip(i == 0 ? 0 : 1))],
            [.. stretches.Select(s => new RoadStretchSnapshot(s.Level, s.Points))]);

    private static RoadSegmentSnapshot Ground(int id, int start, int end, params Position[] points) =>
        Segment(id, start, end, [(RoadLevelKind.Ground, points)]);

    // Roads from a node at (50, 50) to each of the given points.
    private static RoadsSnapshot Star(params Position[] ends)
    {
        var centre = new Position(50, 50, 0);
        return new RoadsSnapshot(
            [new RoadNodeSnapshot(1, centre), .. ends.Select((p, i) => new RoadNodeSnapshot(i + 2, p))],
            [.. ends.Select((p, i) => Ground(i + 1, 1, i + 2, centre, p))]);
    }

    private static readonly Position East = new(90, 50, 0), North = new(50, 90, 0), West = new(10, 50, 0), South = new(50, 10, 0);

    [Fact]
    public void Traffic_drives_half_a_lane_right_of_the_centre()
    {
        Assert.Equal(3.25, RoadDimensions.LaneWidth);
        Assert.Equal(1.625, RoadDimensions.LaneCentreOffset);
    }

    [Fact]
    public void A_crossroads_sets_every_road_back_clear_of_the_others()
    {
        var layout = new RoadLayout(Star(East, North, West, South));

        for (int segment = 1; segment <= 4; segment++)
        {
            Assert.InRange(layout.Setback(segment, atStart: true), RoadDimensions.HalfWidth, RoadDimensions.HalfWidth + 1);
            Assert.Equal(0, layout.Setback(segment, atStart: false));
        }

        RoadJunction junction = layout.Junctions.Single(j => j.Node == 1);
        Assert.Equal(4, junction.Edges.Count);
        AssertStarShaped(junction);
    }

    [Fact]
    public void A_T_junction_has_a_straight_side_and_a_straight_road_has_no_setback()
    {
        var t = new RoadLayout(Star(East, West, South));
        AssertStarShaped(t.Junctions.Single(j => j.Node == 1));
        Assert.Contains(t.Junctions.Single(j => j.Node == 1).Edges, edge => edge.Count == 2);

        var straight = new RoadLayout(Star(East, West));
        Assert.Equal(0, straight.Setback(1, atStart: true));
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(90, 68)]
    [InlineData(20, 80)]
    public void Junction_outlines_go_counter_clockwise_round_the_node(double x, double y)
    {
        var layout = new RoadLayout(Star(East, new Position(x, y, 0)));

        foreach (RoadJunction junction in layout.Junctions)
        {
            AssertStarShaped(junction);
        }
    }

    private static void AssertStarShaped(RoadJunction junction)
    {
        Position c = junction.Position;
        for (int k = 0; k < junction.Boundary.Count; k++)
        {
            Position a = junction.Boundary[k], b = junction.Boundary[(k + 1) % junction.Boundary.Count];
            Assert.True(((a.X - c.X) * (b.Y - c.Y)) - ((a.Y - c.Y) * (b.X - c.X)) > -1e-6);
        }
    }

    [Fact]
    public void Draped_triangles_are_exactly_on_the_higher_of_the_ground_and_the_road()
    {
        LandSnapshot land = Land((5, 5, 8), (6, 6, -3), (4, 6, 5));
        var surface = new TerrainSurface(land);
        var frame = new MapFrame(land);
        var mesh = new MeshData();
        Position a = new(31, 41, 1), b = new(72, 44, 1), c = new(52, 71, 1);
        Draping.AddTriangle(mesh, frame, surface, a, c, b, 0.1, Vector4.One);

        Assert.False(mesh.IsEmpty);
        for (int k = 0; k < mesh.Indices.Count; k += 3)
        {
            Assert.True(mesh.Normals[mesh.Indices[k]].Y > 0);
            Vector3 p = mesh.Positions[mesh.Indices[k]], q = mesh.Positions[mesh.Indices[k + 1]], r = mesh.Positions[mesh.Indices[k + 2]];
            foreach (Vector3 point in new[] { p, q, r, (p + q + r) / 3, (p * 0.6f) + (q * 0.3f) + (r * 0.1f) })
            {
                Position at = frame.ToSimulation(point);
                Assert.Equal(Math.Max(1, surface.HeightAt(at.X, at.Y)) + 0.1, at.Z, 1e-3);
            }
        }
    }

    [Fact]
    public void Tunnels_get_a_portal_at_each_end_facing_in()
    {
        RoadsSnapshot roads = new(
            [new RoadNodeSnapshot(1, new Position(0, 50, 0)), new RoadNodeSnapshot(2, new Position(100, 50, 0))],
            [Segment(1, 1, 2, [
                (RoadLevelKind.Ground, [new Position(0, 50, 0), new Position(30, 50, -1)]),
                (RoadLevelKind.Tunnel, [new Position(30, 50, -1), new Position(70, 50, -1)]),
                (RoadLevelKind.Ground, [new Position(70, 50, -1), new Position(100, 50, 0)])])]);

        IReadOnlyList<TunnelPortal> portals = new RoadLayout(roads).Portals;

        Assert.Equal(2, portals.Count);
        Assert.Equal((30, 0.0), (portals[0].Position.X, portals[0].Heading));
        Assert.Equal((70, Math.PI), (portals[1].Position.X, portals[1].Heading));
    }

    // A bridge from west to east 8 m up, with or without a road on the ground running under its middle.
    private static RoadsSnapshot Bridge(bool roadBelow)
    {
        var west = new Position(0, 50, 8);
        var east = new Position(100, 50, 8);
        RoadSegmentSnapshot deck = Segment(1, 1, 2, [(RoadLevelKind.Bridge, [west, east])]);
        return new RoadsSnapshot(
            [new(1, west), new(2, east), new(3, new Position(50, 0, 0)), new(4, new Position(50, 100, 0))],
            roadBelow ? [deck, Ground(2, 3, 4, new Position(50, 0, 0), new Position(50, 100, 0))] : [deck]);
    }

    [Fact]
    public void Bridges_stand_on_piers_that_keep_off_the_road_below()
    {
        LandSnapshot land = Land();
        var frame = new MapFrame(land);

        foreach (bool roadBelow in new[] { false, true })
        {
            var layout = new RoadLayout(Bridge(roadBelow));
            MeshData structures = RoadMeshBuilder.BuildRoads(layout, new TerrainSurface(land), frame).Structures;
            Position[] low = [.. structures.Positions.Select(frame.ToSimulation).Where(p => p.Z < 0)];

            Assert.NotEmpty(low); // The piers' feet.
            if (roadBelow)
            {
                Assert.All(low, p => Assert.True(Math.Abs(p.X - 50) > RoadDimensions.OuterHalfWidth));
            }
        }
    }

    [Fact]
    public void Road_meshes_face_up_and_stay_above_the_ground()
    {
        LandSnapshot land = Land((3, 5, 4), (7, 5, 6));
        var surface = new TerrainSurface(land);
        var frame = new MapFrame(land);
        var layout = new RoadLayout(Star(East, North, West, South));

        foreach (RoadMeshes meshes in new[]
        {
            RoadMeshBuilder.BuildRoads(layout, surface, frame), RoadMeshBuilder.BuildJunctions(layout, surface, frame),
        })
        {
            Assert.False(meshes.Surface.IsEmpty);
            Assert.All(meshes.Surface.Normals, normal => Assert.True(normal.Y > 0));
            Assert.All(meshes.Surface.Positions.Select(frame.ToSimulation), p =>
                Assert.True(p.Z >= surface.HeightAt(p.X, p.Y) + RoadDimensions.SurfaceLift - 1e-3));
        }
    }

    [Fact]
    public void Signals_stand_on_the_right_of_the_traffic_coming_in()
    {
        RoadsSnapshot plain = Star(East, North, West, South);
        RoadsSnapshot roads = plain with
        {
            Nodes = [plain.Nodes[0] with { Signals = [new SignalArmSnapshot(1, true, true)] }, .. plain.Nodes.Skip(1)],
        };

        SignalPlacement signal = Assert.Single(
            RoadFurniture.Signals(new RoadLayout(roads), roads, new TerrainSurface(Land())));

        // The road goes east from the node, so its traffic comes in heading west, with north on its right.
        Assert.Equal(0, signal.Facing);
        Assert.True(signal.Foot.Y > 50 + RoadDimensions.OuterHalfWidth);
        Assert.InRange(signal.Foot.X - 50, RoadDimensions.StopDistance, RoadDimensions.StopDistance + 1);
        Assert.All(Assert.Single(signal.Lanes).StopLine, p => Assert.InRange(p.Y - 50, 0, RoadDimensions.LaneWidth + 1e-9));
    }

    [Fact]
    public void Speed_signs_show_kilometres_per_hour_on_roads_with_a_limit()
    {
        RoadsSnapshot plain = Star(East, North);
        RoadsSnapshot roads = plain with { Segments = [plain.Segments[0] with { SpeedLimit = 30 / 3.6 }, plain.Segments[1]] };

        SpeedSign sign = Assert.Single(RoadFurniture.SpeedSigns(new RoadLayout(roads), new TerrainSurface(Land())));

        Assert.Equal(30, sign.KilometresPerHour);
    }
}
