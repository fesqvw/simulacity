using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>The ground, the water and the walls around the map's edge.</summary>
public partial class TerrainLayer : RenderLayer
{
    private readonly Material _ground = Meshes.VertexColoured();
    private readonly Material _water = Meshes.VertexColoured(roughness: 0.2f);
    private readonly MeshInstance3D _groundMesh = new() { Name = "Ground" };
    private readonly MeshInstance3D _waterMesh = new() { Name = "Water" };
    private readonly MeshInstance3D _skirtMesh = new() { Name = "Skirt" };

    protected override void OnInitialized()
    {
        AddChild(_groundMesh);
        AddChild(_waterMesh);
        AddChild(_skirtMesh);
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (update.TerrainChanged)
        {
            Build(update);
        }
    }

    public override void OptionsChanged()
    {
        if (Context.Latest is { } update)
        {
            Build(update);
        }
    }

    private void Build(SnapshotUpdate update)
    {
        TerrainMeshes meshes = TerrainMeshBuilder.Build(update.Terrain, update.Frame, Context.Options.HeightColours);
        Meshes.Fill(_groundMesh, meshes.Ground, _ground);
        Meshes.Fill(_waterMesh, meshes.Water, _water);
        Meshes.Fill(_skirtMesh, meshes.Skirt, _ground);
    }
}
