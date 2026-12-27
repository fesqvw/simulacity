using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// Triangles in view coordinates, ready to hand to an engine. A triangle's vertices go counter-clockwise
/// seen from its front (right-hand rule). Godot wants them the other way round; its converter swaps them.
/// </summary>
public sealed class MeshData
{
    public List<Vector3> Positions { get; } = [];

    public List<Vector3> Normals { get; } = [];

    /// <summary>One sRGB colour with alpha per vertex.</summary>
    public List<Vector4> Colours { get; } = [];

    public List<int> Indices { get; } = [];

    public bool IsEmpty => Indices.Count == 0;

    public int AddVertex(Vector3 position, Vector3 normal, Vector4 colour)
    {
        Positions.Add(position);
        Normals.Add(normal);
        Colours.Add(colour);
        return Positions.Count - 1;
    }

    public void AddTriangle(int a, int b, int c)
    {
        Indices.Add(a);
        Indices.Add(b);
        Indices.Add(c);
    }

    /// <summary>A flat triangle with its own vertices and the normal of its face.</summary>
    public void AddFlatTriangle(Vector3 a, Vector3 b, Vector3 c, Vector4 colour)
    {
        Vector3 cross = Vector3.Cross(b - a, c - a);
        if (cross.LengthSquared() <= 0)
        {
            return;
        }

        Vector3 normal = Vector3.Normalize(cross);
        AddTriangle(AddVertex(a, normal, colour), AddVertex(b, normal, colour), AddVertex(c, normal, colour));
    }

    /// <summary>A flat four-sided face, its corners going counter-clockwise seen from the front.</summary>
    public void AddFlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector4 colour)
    {
        AddFlatTriangle(a, b, c, colour);
        AddFlatTriangle(a, c, d, colour);
    }
}
