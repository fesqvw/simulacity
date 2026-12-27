using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// One concern of the picture, such as roads or buildings. It adds its nodes as its own children, and draws
/// only from the snapshots it's given. Use <c>_Process</c> for animation.
/// </summary>
public abstract partial class RenderLayer : Node3D
{
    protected RenderContext Context { get; private set; } = null!;

    /// <summary>Called once, after the layer is in the scene tree.</summary>
    public void Initialize(RenderContext context)
    {
        Context = context;
        OnInitialized();
    }

    protected virtual void OnInitialized()
    {
    }

    /// <summary>
    /// Called on the main thread with each new snapshot. Rebuild meshes only when the update says that part
    /// changed.
    /// </summary>
    public virtual void Apply(SnapshotUpdate update)
    {
    }

    /// <summary>Called when the view options (<see cref="RenderContext.Options"/>) change.</summary>
    public virtual void OptionsChanged()
    {
    }

    /// <summary>Called when the connection to the simulator is made or lost. Keep showing what there is.</summary>
    public virtual void ConnectionChanged(bool connected)
    {
    }
}
