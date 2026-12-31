using System.Numerics;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Renderer.Geometry;
using Simulacity.Simulator;

namespace Simulacity.Tests;

/// <summary>Every mesh the 3D renderer builds is one an engine can take, and tunnel mouths are open.</summary>
public class RendererMeshTests
{
    [Theory]
    [InlineData("starter.txt")]
    [InlineData("city.txt")]
    public async Task Every_mesh_of_a_whole_map_is_well_formed(string map)
    {
        var publisher = new RecordingPublisher();
        var interpreter = new CommandInterpreter(new Simulation(new World(new LandGrid(1, 1, 10))), publisher);
        string path = Path.Combine(AppContext.BaseDirectory, "maps", map);
        ScriptResult result = await interpreter.RunScriptAsync(await File.ReadAllLinesAsync(path), map);
        Assert.True(result.Succeeded, result.Message);
        await interpreter.PublishAsync();
        SimulationSnapshot snapshot = publisher.Published[^1];
        var frame = new MapFrame(snapshot.Land);
        var layout = new RoadLayout(snapshot.Roads);
        var ground = new TerrainSurface(snapshot.Land);
        TerrainSurface surface = ground.WithCuts(TunnelCuts.Find(snapshot.Roads, snapshot.Buildings, ground));
        Assert.Equal(map == "starter.txt", surface.Cuts.Count > 0); // The city has no road tunnels.

        TerrainMeshes terrain = TerrainMeshBuilder.Build(surface, frame, heightColours: false);
        RoadMeshes roads = RoadMeshBuilder.BuildRoads(layout, surface, frame);
        RoadMeshes junctions = RoadMeshBuilder.BuildJunctions(layout, surface, frame);
        var stops = new MeshData();
        foreach (StopSnapshot stop in snapshot.Transit.Stops)
        {
            TransitGeometry.AddStop(stops, frame, surface, stop, [0]);
        }

        Assert.All(
            new[] { terrain.Ground, roads.Surface, roads.Structures, junctions.Surface, stops },
            mesh => Assert.False(mesh.IsEmpty));
        Assert.All(
            new[]
            {
                terrain.Ground, roads.Surface, roads.Structures, roads.Trace, roads.Underground, junctions.Surface,
                junctions.Structures, stops,
            },
            AssertWellFormed);
    }

    [Fact]
    public void Each_agent_model_is_well_formed_and_the_size_it_says()
    {
        (MeshData Mesh, float Length, float Width)[] models =
        [
            (AgentModels.CarPaint(), AgentModels.VehicleLength, AgentModels.VehicleWidth),
            (AgentModels.CarTrim(), AgentModels.VehicleLength, AgentModels.VehicleWidth),
            (AgentModels.CarLamps(), AgentModels.VehicleLength, AgentModels.VehicleWidth),
            (AgentModels.BusPaint(), AgentModels.BusLength, AgentModels.BusWidth),
            (AgentModels.BusTrim(), AgentModels.BusLength, AgentModels.BusWidth),
            (AgentModels.BusLamps(), AgentModels.BusLength, AgentModels.BusWidth),
            (AgentModels.TramPaint(), AgentModels.TramSectionLength, AgentModels.TramWidth),
            (AgentModels.TramTrim(), AgentModels.TramSectionLength, AgentModels.TramWidth),
            (AgentModels.TramLamps(), AgentModels.TramSectionLength, AgentModels.TramWidth),
            (AgentModels.TrainPaint(), 1, AgentModels.TrainWidth),
            (AgentModels.TrainTrim(), 1, AgentModels.TrainWidth),
            (AgentModels.PersonBody(), 0.4f, 0.6f),
            (AgentModels.PersonHead(), 0.4f, 0.6f),
        ];

        Assert.All(models, model =>
        {
            Assert.False(model.Mesh.IsEmpty);
            AssertWellFormed(model.Mesh);

            // A vehicle reaches back from its front bumper at the origin, and keeps to its width.
            Assert.All(model.Mesh.Positions, p =>
            {
                Assert.InRange(p.X, -model.Length - 0.06f, 0.2f);
                Assert.InRange(Math.Abs(p.Z), 0, (model.Width / 2) + 0.06f);
                Assert.InRange(p.Y, 0, 4.5f);
            });
        });
    }

    [Fact]
    public void A_tunnel_mouth_is_a_headwall_with_an_open_arch_and_a_dark_tube_behind()
    {
        var land = new LandSnapshot(
            20, 10, 10, [.. Enumerable.Repeat(LandKind.Ground, 200)], [.. Enumerable.Repeat(0.0, 21 * 11)]);
        static Position At(double x, double z) => new(x, 55, z);
        var road = new RoadSegmentSnapshot(1, 1, 2, [At(10, 0), At(80, -8), At(120, -8), At(190, 0)],
        [
            new(RoadLevelKind.Ground, [At(10, 0), At(18.75, -1)]),
            new(RoadLevelKind.Tunnel, [At(18.75, -1), At(80, -8), At(120, -8), At(181.25, -1)]),
            new(RoadLevelKind.Ground, [At(181.25, -1), At(190, 0)]),
        ]);
        var roads = new RoadsSnapshot([new(1, At(10, 0)), new(2, At(190, 0))], [road]);
        var ground = new TerrainSurface(land);
        TerrainSurface surface = ground.WithCuts(TunnelCuts.Find(roads, [], ground));
        var frame = new MapFrame(land);

        RoadMeshes meshes = RoadMeshBuilder.BuildRoads(new RoadLayout(roads), surface, frame);

        TunnelCut west = surface.Cuts[0];
        Position portal = west.Samples[west.PortalIndex];
        Position[] built = [.. meshes.Structures.Positions.Select(frame.ToSimulation)];
        Assert.Contains(built, p => Math.Abs(p.X - portal.X) < 1 && p.Z >= west.RoofAt(west.PortalIndex) + 0.25);

        // Looking in along either lane, at the height of a car or a bus, nothing is in the way for 3 m past the
        // portal; farther in, the descending tube is what is seen.
        foreach (double y in new[] { 55 - 1.75, 55, 55 + 1.75 })
        {
            foreach (double height in new[] { 0.5, 1.5, 2.5 })
            {
                Vector3 from = frame.ToView(portal.X - 3, y, portal.Z + height);
                Vector3 to = frame.ToView(portal.X + 3, y, portal.Z + height);
                Assert.False(Blocked(meshes.Structures, from, to), $"y {y} height {height}");
            }
        }

        // The headwall is there beside the arch.
        Assert.True(Blocked(
            meshes.Structures,
            frame.ToView(portal.X - 3, portal.Y + west.Left, portal.Z + 1),
            frame.ToView(portal.X + 3, portal.Y + west.Left, portal.Z + 1)));
        Assert.Contains(meshes.Structures.Colours, colour => colour == RoadColours.TunnelMouth);
    }

    // Whether the line between two points passes through a triangle.
    private static bool Blocked(MeshData mesh, Vector3 from, Vector3 to)
    {
        Vector3 along = to - from;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            Vector3 a = mesh.Positions[mesh.Indices[i]];
            Vector3 ab = mesh.Positions[mesh.Indices[i + 1]] - a, ac = mesh.Positions[mesh.Indices[i + 2]] - a;
            Vector3 p = Vector3.Cross(along, ac);
            float det = Vector3.Dot(ab, p);
            if (Math.Abs(det) < 1e-6f)
            {
                continue;
            }

            Vector3 t = from - a, q = Vector3.Cross(t, ab);
            float u = Vector3.Dot(t, p) / det, v = Vector3.Dot(along, q) / det, at = Vector3.Dot(ac, q) / det;
            if (u >= 0 && v >= 0 && u + v <= 1 && at is >= 0 and <= 1)
            {
                return true;
            }
        }

        return false;
    }

    private static void AssertWellFormed(MeshData mesh)
    {
        Assert.Equal(mesh.Positions.Count, mesh.Normals.Count);
        Assert.Equal(mesh.Positions.Count, mesh.Colours.Count);
        Assert.Equal(0, mesh.Indices.Count % 3);
        Assert.All(mesh.Indices, i => Assert.InRange(i, 0, mesh.Positions.Count - 1));
        Assert.DoesNotContain(mesh.Positions, p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z));
        Assert.DoesNotContain(mesh.Normals, n => !(Math.Abs(n.Length() - 1) < 1e-3f));
    }
}
