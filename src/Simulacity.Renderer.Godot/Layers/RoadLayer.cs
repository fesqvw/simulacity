using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Road surfaces, markings, bridges and tunnels, from <c>Current.Roads</c>. Rebuild when
/// <c>update.RoadsChanged</c>; on <c>OptionsChanged</c>, show or hide speed limits.
/// </summary>
public partial class RoadLayer : RenderLayer
{
    public override void Apply(SnapshotUpdate update)
    {
        // Not drawn yet.
    }
}
