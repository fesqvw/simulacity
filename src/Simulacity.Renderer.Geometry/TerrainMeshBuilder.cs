using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>The terrain as three meshes: dry ground, water cells, and the walls around the map's edge.</summary>
public sealed record TerrainMeshes(MeshData Ground, MeshData Water, MeshData Skirt);

public static class TerrainMeshBuilder
{
    /// <summary>How far below the lowest ground the walls around the edge reach, in metres.</summary>
    public const double SkirtDepth = 8;

    public static TerrainMeshes Build(TerrainSurface surface, MapFrame frame, bool heightColours)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(frame);

        var ground = new MeshData();
        var water = new MeshData();
        double size = surface.CellSize;
        for (int y = 0; y < surface.Height; y++)
        {
            for (int x = 0; x < surface.Width; x++)
            {
                bool wet = surface.IsWater(x, y);
                MeshData mesh = wet ? water : ground;

                // A faint chequer shows the cells, which gives a sense of scale.
                float shade = (x + y) % 2 == 0 ? 1f : 0.965f;

                int Vertex(double i, double j, double height, Vector3 normal)
                {
                    Vector4 colour = wet ? HeightPalette.Water
                        : heightColours ? HeightPalette.At(height, surface.Lowest, surface.Highest)
                        : HeightPalette.Lowland;
                    float lit = shade * (wet ? 1 : SlopeShade(normal));
                    return mesh.AddVertex(
                        frame.ToView(i * size, j * size, height), normal, new Vector4(colour.X * lit, colour.Y * lit, colour.Z * lit, 1));
                }

                int sw = Vertex(x, y, surface.Corner(x, y), NormalAt(surface, x, y));
                int se = Vertex(x + 1, y, surface.Corner(x + 1, y), NormalAt(surface, x + 1, y));
                int ne = Vertex(x + 1, y + 1, surface.Corner(x + 1, y + 1), NormalAt(surface, x + 1, y + 1));
                int nw = Vertex(x, y + 1, surface.Corner(x, y + 1), NormalAt(surface, x, y + 1));
                if (surface.IsPlanar(x, y))
                {
                    mesh.AddTriangle(sw, se, ne);
                    mesh.AddTriangle(sw, ne, nw);
                }
                else
                {
                    Vector3 sum = mesh.Normals[sw] + mesh.Normals[se] + mesh.Normals[ne] + mesh.Normals[nw];
                    int centre = Vertex(
                        x + 0.5, y + 0.5, surface.HeightAt((x + 0.5) * size, (y + 0.5) * size), Vector3.Normalize(sum));
                    mesh.AddTriangle(sw, se, centre);
                    mesh.AddTriangle(se, ne, centre);
                    mesh.AddTriangle(ne, nw, centre);
                    mesh.AddTriangle(nw, sw, centre);
                }
            }
        }

        return new TerrainMeshes(ground, water, BuildSkirt(surface, frame));
    }

    // Brightens slopes that face south and darkens those that face north (and, a little, all steep ground), so
    // hills can be made out even from above and in one colour. Level ground keeps its colour.
    private static float SlopeShade(Vector3 normal) =>
        Math.Clamp(1 + (0.75f * normal.Z) - (0.8f * (1 - normal.Y)), 0.72f, 1.18f);

    // The slope at a corner, from its neighbours, so the ground is shaded smoothly.
    private static Vector3 NormalAt(TerrainSurface surface, int i, int j)
    {
        int west = Math.Max(i - 1, 0), east = Math.Min(i + 1, surface.Width);
        int south = Math.Max(j - 1, 0), north = Math.Min(j + 1, surface.Height);
        double eastward = (surface.Corner(east, j) - surface.Corner(west, j)) / ((east - west) * surface.CellSize);
        double northward = (surface.Corner(i, north) - surface.Corner(i, south)) / ((north - south) * surface.CellSize);
        return Vector3.Normalize(new Vector3((float)-eastward, 1, (float)northward));
    }

    private static MeshData BuildSkirt(TerrainSurface surface, MapFrame frame)
    {
        var skirt = new MeshData();
        double bottom = surface.Lowest - SkirtDepth;
        double size = surface.CellSize;

        // Each wall runs so that, seen from outside, it goes from left to right.
        void Wall(int i1, int j1, int i2, int j2) =>
            skirt.AddFlatQuad(
                frame.ToView(i1 * size, j1 * size, bottom),
                frame.ToView(i2 * size, j2 * size, bottom),
                frame.ToView(i2 * size, j2 * size, surface.Corner(i2, j2)),
                frame.ToView(i1 * size, j1 * size, surface.Corner(i1, j1)),
                HeightPalette.Earth);

        for (int x = 0; x < surface.Width; x++)
        {
            Wall(x, 0, x + 1, 0);
            Wall(x + 1, surface.Height, x, surface.Height);
        }

        for (int y = 0; y < surface.Height; y++)
        {
            Wall(surface.Width, y, surface.Width, y + 1);
            Wall(0, y + 1, 0, y);
        }

        return skirt;
    }
}
