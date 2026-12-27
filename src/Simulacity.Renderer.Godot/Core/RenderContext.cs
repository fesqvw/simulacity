using System.Diagnostics;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView;

/// <summary>What layers share: the camera, the view options and the latest snapshot.</summary>
public sealed class RenderContext(CameraRig camera, ViewOptions options)
{
    public CameraRig Camera { get; } = camera;

    public ViewOptions Options { get; } = options;

    /// <summary>The latest update, or null before the first snapshot.</summary>
    public SnapshotUpdate? Latest { get; set; }

    /// <summary>The time in seconds, on the clock of <see cref="SnapshotUpdate.ArrivedAt"/>.</summary>
    public static double Now => Clock?.Invoke() ?? ((double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);

    /// <summary>Set while replaying a recording, so that time passes a frame at a time.</summary>
    public static Func<double>? Clock { get; set; }
}
