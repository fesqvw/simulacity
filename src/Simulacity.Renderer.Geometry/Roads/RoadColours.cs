using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>The sRGB colours of roads and what carries them.</summary>
public static class RoadColours
{
    public static readonly Vector4 Asphalt = new(0.25f, 0.26f, 0.28f, 1);
    public static readonly Vector4 Kerb = new(0.63f, 0.62f, 0.59f, 1);
    public static readonly Vector4 Marking = new(0.93f, 0.93f, 0.89f, 1);
    public static readonly Vector4 Concrete = new(0.7f, 0.68f, 0.64f, 1);
    public static readonly Vector4 Pier = new(0.6f, 0.59f, 0.56f, 1);
    public static readonly Vector4 Rail = new(0.36f, 0.39f, 0.43f, 1);
    public static readonly Vector4 TunnelMouth = new(0.04f, 0.04f, 0.05f, 1);
    public static readonly Vector4 TunnelTrace = new(0.24f, 0.2f, 0.17f, 1);
    public static readonly Vector4 Red = new(0.95f, 0.12f, 0.1f, 1);
    public static readonly Vector4 Green = new(0.1f, 0.85f, 0.3f, 1);
}
