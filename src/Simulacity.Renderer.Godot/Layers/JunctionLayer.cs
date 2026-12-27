using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// Junction surfaces and traffic signals, from <c>Current.Roads.Nodes</c> and the segments that meet there.
/// Rebuild surfaces when <c>update.RoadsChanged</c>; read signal lights from every snapshot.
/// </summary>
public partial class JunctionLayer : RenderLayer
{
    public override void Apply(SnapshotUpdate update)
    {
        // Not drawn yet.
    }
}
