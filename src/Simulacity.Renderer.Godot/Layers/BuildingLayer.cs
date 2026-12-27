using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Buildings, from <c>Current.Buildings</c>, standing on <c>update.Terrain</c>. Rebuild when
/// <c>update.BuildingsChanged</c>.
/// </summary>
public partial class BuildingLayer : RenderLayer
{
    public override void Apply(SnapshotUpdate update)
    {
        // Not drawn yet.
    }
}
