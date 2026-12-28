using System.Numerics;
using Simulacity.Contracts;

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
                        x + 0.5, y + 0.5, surface.GroundAt((x + 0.5) * size, (y + 0.5) * size), Vector3.Normalize(sum));
                    mesh.AddTriangle(sw, se, centre);
                    mesh.AddTriangle(se, ne, centre);
                    mesh.AddTriangle(ne, nw, centre);
                    mesh.AddTriangle(nw, sw, centre);
                }
            }
        }

        CutAway(ground, surface, frame);
        return new TerrainMeshes(ground, water, BuildSkirt(surface, frame));
    }

    // Takes the ground out of the cuttings in front of tunnel portals. Behind a portal it is put back, raised
    // where needed to cover the tunnel.
    private static void CutAway(MeshData ground, TerrainSurface surface, MapFrame frame)
    {
        foreach (TunnelCut cut in surface.Cuts)
        {
            (Position[] left, Position[] right, _) = TunnelStructures.Edges(cut);
            Vector3 Plan(Position p) => frame.ToView(p.X, p.Y, 0);
            for (int i = 1; i < cut.Samples.Count; i++)
            {
                // Right, right, left, left: round the piece one way, seen from above.
                Vector3[] hole = [Plan(right[i - 1]), Plan(right[i]), Plan(left[i]), Plan(left[i - 1])];
                Func<Vector3, float>? roof = null;
                if (i > cut.PortalIndex)
                {
                    // The cover slopes with the road.
                    Vector3 from = Plan(cut.Samples[i - 1]), along = Plan(cut.Samples[i]) - from;
                    float low = (float)cut.RoofAt(i - 1), high = (float)cut.RoofAt(i);
                    roof = p => float.Lerp(
                        low, high,
                        Math.Clamp(
                            Vector3.Dot(p with { Y = 0 } - from, along) / Math.Max(along.LengthSquared(), 1e-9f), 0, 1));
                }

                Subtract(ground, hole, roof);
            }
        }
    }

    private readonly record struct Corner3(Vector3 Position, Vector3 Normal, Vector4 Colour);

    // Cuts a convex shape in plan out of a mesh. With a roof, what was cut out is put back no lower than it.
    private static void Subtract(MeshData mesh, Vector3[] hole, Func<Vector3, float>? roof)
    {
        float west = hole.Min(p => p.X), east = hole.Max(p => p.X), north = hole.Min(p => p.Z), south = hole.Max(p => p.Z);
        int[] indices = [.. mesh.Indices];
        mesh.Indices.Clear();
        for (int t = 0; t < indices.Length; t += 3)
        {
            int i = indices[t], j = indices[t + 1], k = indices[t + 2];
            Vector3 p = mesh.Positions[i], q = mesh.Positions[j], r = mesh.Positions[k];
            if (Math.Max(p.X, Math.Max(q.X, r.X)) <= west || Math.Min(p.X, Math.Min(q.X, r.X)) >= east
                || Math.Max(p.Z, Math.Max(q.Z, r.Z)) <= north || Math.Min(p.Z, Math.Min(q.Z, r.Z)) >= south)
            {
                mesh.AddTriangle(i, j, k);
                continue;
            }

            List<Corner3> inside =
            [
                new(p, mesh.Normals[i], mesh.Colours[i]), new(q, mesh.Normals[j], mesh.Colours[j]),
                new(r, mesh.Normals[k], mesh.Colours[k]),
            ];
            for (int e = 0; e < hole.Length && inside.Count > 2; e++)
            {
                Vector3 from = hole[e], to = hole[(e + 1) % hole.Length];

                // Positive on the hole's side of the edge. View z runs south, so left in plan is this way round.
                float Side(Vector3 v) => ((to.Z - from.Z) * (v.X - from.X)) - ((to.X - from.X) * (v.Z - from.Z));
                Emit(mesh, Clip(inside, v => -Side(v)), null);
                inside = Clip(inside, Side);
            }

            if (roof is not null)
            {
                Emit(mesh, inside, roof);
            }
        }

        static void Emit(MeshData mesh, List<Corner3> polygon, Func<Vector3, float>? raise)
        {
            if (polygon.Count < 3)
            {
                return;
            }

            int[] added = [.. polygon.Select(c => mesh.AddVertex(
                raise is null ? c.Position : c.Position with { Y = Math.Max(c.Position.Y, raise(c.Position)) },
                c.Normal, c.Colour))];
            for (int n = 2; n < added.Length; n++)
            {
                mesh.AddTriangle(added[0], added[n - 1], added[n]);
            }
        }

        static List<Corner3> Clip(List<Corner3> polygon, Func<Vector3, float> side)
        {
            var result = new List<Corner3>(polygon.Count + 1);
            for (int n = 0; n < polygon.Count; n++)
            {
                Corner3 a = polygon[n], b = polygon[(n + 1) % polygon.Count];
                float da = side(a.Position), db = side(b.Position);
                if (da >= 0)
                {
                    result.Add(a);
                }

                if ((da > 0 && db < 0) || (da < 0 && db > 0))
                {
                    float s = da / (da - db);
                    result.Add(new Corner3(
                        Vector3.Lerp(a.Position, b.Position, s), Vector3.Lerp(a.Normal, b.Normal, s),
                        Vector4.Lerp(a.Colour, b.Colour, s)));
                }
            }

            return result;
        }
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
