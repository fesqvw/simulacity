using System.Numerics;
using Simulacity.Contracts;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>The geometry library of the 3D renderer (decision 0033).</summary>
public class RendererGeometryTests
{
    private static LandSnapshot Land(double[] corners, params LandKind[] cells) =>
        new(2, 1, 10, cells.Length > 0 ? cells : [LandKind.Ground, LandKind.Ground], corners);

    private static readonly double[] Flat = [0, 0, 0, 0, 0, 0];

    // Corner (1, 1) is raised, so both cells are warped.
    private static readonly double[] Warped = [0, 0, 0, 0, 8, 0];

    [Fact]
    public void Coordinates_are_y_up_with_north_at_minus_z_and_the_map_centred()
    {
        var frame = new MapFrame(Land(Flat));

        Assert.Equal(new Vector3(-10, 3, 5), frame.ToView(new Position(0, 0, 3)));
        Assert.Equal(new Vector3(10, 0, -5), frame.ToView(new Position(20, 10, 0)));
        Assert.Equal(new Position(4, 7, 2), frame.ToSimulation(frame.ToView(new Position(4, 7, 2))));
    }

    [Fact]
    public void The_drawn_ground_matches_the_simulations_at_corners_edges_and_middles_and_is_close_elsewhere()
    {
        var surface = new TerrainSurface(Land(Warped));
        var grid = new LandGrid(2, 1, 10);
        grid.SetCornerElevation(1, 1, 8);

        for (double x = 0; x <= 20; x += 2.5)
        {
            for (double y = 0; y <= 10; y += 2.5)
            {
                Assert.True(grid.TryGetGroundElevation(new Point3(x, y, 0), out double exact));
                bool onEdgeOrMiddle = x % 10 == 0 || y % 10 == 0 || (x % 10 == 5 && y == 5);
                Assert.Equal(exact, surface.HeightAt(x, y), onEdgeOrMiddle ? 1e-9 : 0.51);
            }
        }
    }

    [Fact]
    public void HeightAt_lies_on_the_triangles_that_are_drawn()
    {
        LandSnapshot land = Land([1, -2, 3, 4, 8, 0]);
        var surface = new TerrainSurface(land);
        var frame = new MapFrame(land);
        MeshData mesh = TerrainMeshBuilder.Build(surface, frame, heightColours: true).Ground;

        for (int k = 0; k < mesh.Indices.Count; k += 3)
        {
            Vector3 middle = (mesh.Positions[mesh.Indices[k]] + (mesh.Positions[mesh.Indices[k + 1]] * 2)
                + (mesh.Positions[mesh.Indices[k + 2]] * 3)) / 6;
            Position at = frame.ToSimulation(middle);
            Assert.Equal(at.Z, surface.HeightAt(at.X, at.Y), 1e-4);
        }
    }

    [Fact]
    public void Every_terrain_triangle_faces_up_or_out()
    {
        LandSnapshot land = Land([1, -2, 3, 4, 8, 0], LandKind.Ground, LandKind.Water);
        TerrainMeshes meshes = TerrainMeshBuilder.Build(new TerrainSurface(land), new MapFrame(land), heightColours: false);

        foreach (MeshData mesh in new[] { meshes.Ground, meshes.Water, meshes.Skirt })
        {
            Assert.False(mesh.IsEmpty);
            for (int k = 0; k < mesh.Indices.Count; k += 3)
            {
                Vector3 a = mesh.Positions[mesh.Indices[k]], b = mesh.Positions[mesh.Indices[k + 1]], c = mesh.Positions[mesh.Indices[k + 2]];
                Vector3 normal = Vector3.Cross(b - a, c - a);
                Vector3 outwards = mesh == meshes.Skirt ? ((a + b + c) / 3) with { Y = 0 } : Vector3.UnitY;
                Assert.True(Vector3.Dot(normal, outwards) > 0);
            }
        }
    }

    [Fact]
    public void A_path_is_sampled_by_3d_distance_from_either_end()
    {
        var path = new PolylinePath([new Position(0, 0, 0), new Position(3, 0, 4), new Position(3, 10, 4)]);

        Assert.Equal(15, path.Length);
        Assert.Equal(new Position(3, 5, 4), path.At(10).Position);
        Assert.Equal(Math.PI / 2, path.At(10).Heading);
        Assert.Equal(new Position(3, 8, 4), path.At(2, reverse: true).Position);
        Assert.Equal(-Math.PI / 2, path.At(2, reverse: true).Heading);
        Assert.Equal([new Position(1.5, 0, 2), new Position(3, 0, 4), new Position(3, 1, 4)], path.Slice(2.5, 6));
        Assert.Equal(new Position(3, 10, 4), path.At(99).Position);
    }

    [Fact]
    public void Offsets_are_to_the_left_and_mitred()
    {
        IReadOnlyList<Position> left = Ribbons.Offset([new Position(0, 0, 1), new Position(10, 0, 1), new Position(10, 10, 1)], 2);

        Assert.Equal([new Position(0, 2, 1), new Position(8, 2, 1), new Position(8, 10, 1)], left);
    }

    [Fact]
    public void A_draped_road_follows_the_ground_and_its_ribbon_faces_up()
    {
        LandSnapshot land = Land(Warped);
        var surface = new TerrainSurface(land);
        IReadOnlyList<Position> draped = Ribbons.Drape([new Position(0, 5, 0), new Position(20, 5, 0)], surface, 0.1);

        Assert.True(draped.Count > 2);
        Assert.All(draped, p => Assert.Equal(surface.HeightAt(p.X, p.Y) + 0.1, p.Z, 1e-9));

        var mesh = new MeshData();
        Ribbons.Add(mesh, new MapFrame(land), draped, 4, Vector4.One);
        Assert.All(mesh.Normals, normal => Assert.True(normal.Y > 0));
    }

    [Fact]
    public void Fitting_puts_all_four_corners_of_the_map_in_view()
    {
        var view = new OrbitView();
        view.Fit(1600, 800, 0, Math.PI / 3, 16.0 / 9);

        var matrix = Matrix4x4.CreateLookAt(view.CameraPosition, view.Target, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 16f / 9, 1, 100_000);
        float widest = 0;
        foreach ((int x, int z) in new[] { (-800, -400), (800, -400), (-800, 400), (800, 400) })
        {
            Vector4 clip = Vector4.Transform(new Vector4(x, 0, z, 1), matrix);
            widest = Math.Max(widest, Math.Max(Math.Abs(clip.X / clip.W), Math.Abs(clip.Y / clip.W)));
        }

        Assert.InRange(widest, 0.8f, 1f);
    }

    private static SimulationSnapshot Snapshot(long tick, RevisionsSnapshot? revisions, double? playback = null) =>
        new(tick, Land(Flat), new RoadsSnapshot([], [])) { Revisions = revisions, PlaybackSpeed = playback };

    [Fact]
    public void The_tracker_says_what_changed_and_when_to_blend()
    {
        var tracker = new SnapshotTracker();
        var world = Guid.NewGuid();

        SnapshotUpdate first = tracker.Next(new ReceivedSnapshot(Snapshot(0, new(world, 1, 1, 1)), 0, 0));
        Assert.True(first is { TerrainChanged: true, RoadsChanged: true, BuildingsChanged: true, Previous: null });

        SnapshotUpdate frame = tracker.Next(new ReceivedSnapshot(Snapshot(4, new(world, 1, 2, 1), playback: 8), 10, 0));
        Assert.True(frame is { TerrainChanged: false, RoadsChanged: true, BuildingsChanged: false });
        Assert.Equal(0.5, frame.BlendSeconds);
        Assert.Equal(0.5, frame.BlendAt(10.25));
        Assert.Same(first.Terrain, frame.Terrain);

        SnapshotUpdate step = tracker.Next(new ReceivedSnapshot(Snapshot(9, new(world, 1, 2, 1)), 11, 0));
        Assert.Equal(0, step.BlendSeconds);
        Assert.Equal(1, step.BlendAt(11));

        SnapshotUpdate reconnected = tracker.Next(new ReceivedSnapshot(Snapshot(10, new(world, 1, 2, 1), 1), 12, 1));
        Assert.True(reconnected is { Previous: null, RoadsChanged: false, BlendSeconds: 0 });

        SnapshotUpdate restarted = tracker.Next(new ReceivedSnapshot(Snapshot(10, new(Guid.NewGuid(), 1, 2, 1), 1), 13, 1));
        Assert.True(restarted is { Previous: null, TerrainChanged: true, RoadsChanged: true, BuildingsChanged: true });
    }

    [Fact]
    public void The_inbox_keeps_only_the_newest_and_marks_breaks()
    {
        var inbox = new SnapshotInbox();
        Assert.False(inbox.TryTake(out _));

        inbox.SetConnected(true);
        inbox.Post(Snapshot(1, null), 1);
        inbox.Post(Snapshot(2, null), 2);
        Assert.True(inbox.TryTake(out ReceivedSnapshot received));
        Assert.Equal((2L, 0), (received.Snapshot.Tick, received.Connection));
        Assert.False(inbox.TryTake(out _));

        inbox.SetConnected(false);
        inbox.SetConnected(true);
        inbox.Post(Snapshot(3, null), 3);
        Assert.True(inbox.TryTake(out received));
        Assert.Equal(1, received.Connection);
    }
}
