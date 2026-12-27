using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Decoration that the simulation doesn't know about, such as trees. Derive it only from the snapshot, so it is
/// the same every time. Rebuild when <c>update.RoadsChanged</c> or <c>update.BuildingsChanged</c>.
/// </summary>
public partial class SceneryLayer : RenderLayer
{
    public override void Apply(SnapshotUpdate update)
    {
        // Not drawn yet.
    }
}
