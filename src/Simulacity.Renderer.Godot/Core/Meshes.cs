using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView;

/// <summary>Turns the geometry library's meshes into Godot's.</summary>
public static class Meshes
{
    public static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    public static Color ToGodot(System.Numerics.Vector4 c) => new(c.X, c.Y, c.Z, c.W);

    /// <summary>A material that takes its colour from the mesh's vertices.</summary>
    public static StandardMaterial3D VertexColoured(float roughness = 0.95f) => new()
    {
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        Roughness = roughness,
    };

    /// <summary>Makes a material of vertex colours see-through, or solid again.</summary>
    public static void Fade(StandardMaterial3D material, bool faded)
    {
        material.Transparency = faded ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled;
        material.AlbedoColor = new Color(1, 1, 1, faded ? 0.3f : 1);
    }

    /// <summary>A mesh instance for the data, or one with no mesh if it is empty.</summary>
    public static MeshInstance3D Instance(MeshData data, Material material)
    {
        var instance = new MeshInstance3D();
        Fill(instance, data, material);
        return instance;
    }

    /// <summary>Gives an instance a new mesh made from the data.</summary>
    public static void Fill(MeshInstance3D instance, MeshData data, Material material)
    {
        if (data.IsEmpty)
        {
            instance.Mesh = null;
            return;
        }

        int[] indices = [.. data.Indices];
        for (int i = 0; i < indices.Length; i += 3)
        {
            (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]); // Godot's front faces go clockwise.
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = data.Positions.Select(ToGodot).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = data.Normals.Select(ToGodot).ToArray();
        arrays[(int)Mesh.ArrayType.Color] = data.Colours.Select(ToGodot).ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        instance.Mesh = mesh;
    }
}
