using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>Low-polygon trees 1 m tall with their foot at the origin, in view coordinates, to be scaled and repeated.</summary>
public static class TreeMeshBuilder
{
    private const int Sides = 7;
    private static readonly Vector4 Bark = new(0.36f, 0.26f, 0.18f, 1);
    private static readonly Vector4 Leaf = new(0.25f, 0.46f, 0.17f, 1);
    private static readonly Vector4 Needle = new(0.12f, 0.33f, 0.22f, 1);

    public static MeshData Build(TreeKind kind)
    {
        var mesh = new MeshData();
        Band(mesh, 0, 0.05f, 0.35f, 0.035f, Bark);
        if (kind == TreeKind.Conifer)
        {
            // Two cones, one above the other.
            Band(mesh, 0.18f, 0.27f, 0.68f, 0, Needle);
            Band(mesh, 0.45f, 0.20f, 1, 0, Needle);
            Band(mesh, 0.18f, 0, 0.181f, 0.27f, Needle);
            Band(mesh, 0.45f, 0, 0.451f, 0.20f, Needle);
        }
        else
        {
            // A rough ball.
            Band(mesh, 0.27f, 0, 0.40f, 0.25f, Leaf);
            Band(mesh, 0.40f, 0.25f, 0.66f, 0.34f, Leaf);
            Band(mesh, 0.66f, 0.34f, 0.88f, 0.23f, Leaf);
            Band(mesh, 0.88f, 0.23f, 1, 0, Leaf);
        }

        return mesh;
    }

    // The sides of a cut cone from one height and radius to another, facing outwards.
    private static void Band(MeshData mesh, float low, float lowRadius, float high, float highRadius, Vector4 colour)
    {
        static Vector3 P(int i, float height, float radius) =>
            new(radius * MathF.Cos(i * MathF.Tau / Sides), height, -radius * MathF.Sin(i * MathF.Tau / Sides));

        for (int i = 0; i < Sides; i++)
        {
            Vector3 a = P(i, low, lowRadius), b = P(i + 1, low, lowRadius), c = P(i + 1, high, highRadius), d = P(i, high, highRadius);
            mesh.AddFlatTriangle(a, b, c, colour);
            mesh.AddFlatTriangle(a, c, d, colour);
        }
    }
}
