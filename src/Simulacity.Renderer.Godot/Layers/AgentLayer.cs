using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView.Layers;

/// <summary>
/// People and vehicles, from <c>Current.Agents</c>: meant for MultiMesh, moved in <c>_Process</c> from
/// <c>update.Previous</c> to <c>update.Current</c> by <c>update.BlendAt(RenderContext.Now)</c>, along the road
/// each is on (<c>AgentSnapshot.OnRoad</c>).
/// </summary>
public partial class AgentLayer : RenderLayer
{
    public override void Apply(SnapshotUpdate update)
    {
        // Not drawn yet.
    }
}
