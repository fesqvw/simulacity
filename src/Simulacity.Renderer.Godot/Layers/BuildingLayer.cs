using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Buildings, each kind with its own shape, batched into one mesh for walls and roofs and one for glass. They
/// stand back from roads, so they're rebuilt when roads change too.
/// </summary>
public partial class BuildingLayer : RenderLayer
{
    private readonly Material _solid = Meshes.VertexColoured(roughness: 0.85f);
    private readonly Material _glass = Meshes.VertexColoured(roughness: 0.15f);
    private readonly MeshInstance3D _solidMesh = new() { Name = "Solid" };
    private readonly MeshInstance3D _glassMesh = new() { Name = "Glass" };

    protected override void OnInitialized()
    {
        AddChild(_solidMesh);
        AddChild(_glassMesh);
    }

    public override void Apply(SnapshotUpdate update)
    {
        if (!update.BuildingsChanged && !update.RoadsChanged)
        {
            return;
        }

        BuildingMeshes meshes = BuildingMeshBuilder.Build(
            update.Current.Buildings, update.Terrain, update.Frame, new RoadProximity(update.Current.Roads));
        Meshes.Fill(_solidMesh, meshes.Solid, _solid);
        Meshes.Fill(_glassMesh, meshes.Glass, _glass);
    }
}
