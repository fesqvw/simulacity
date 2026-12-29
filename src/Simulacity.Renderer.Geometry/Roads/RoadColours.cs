using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>The sRGB colours of roads and what carries them.</summary>
public static class RoadColours
{
    public static readonly Vector4 Asphalt = new(0.25f, 0.26f, 0.28f, 1);
    public static readonly Vector4 Kerb = new(0.63f, 0.62f, 0.59f, 1);
    public static readonly Vector4 Pavement = new(0.74f, 0.71f, 0.66f, 1);
    public static readonly Vector4 Footpath = new(0.76f, 0.66f, 0.48f, 1);
    public static readonly Vector4 Marking = new(0.93f, 0.93f, 0.89f, 1);
    public static readonly Vector4 Concrete = new(0.7f, 0.68f, 0.64f, 1);
    public static readonly Vector4 Pier = new(0.6f, 0.59f, 0.56f, 1);
    public static readonly Vector4 Rail = new(0.36f, 0.39f, 0.43f, 1);
    public static readonly Vector4 TunnelMouth = new(0.04f, 0.04f, 0.05f, 1);
    public static readonly Vector4 TunnelInside = new(0.3f, 0.28f, 0.25f, 1);
    public static readonly Vector4 Stone = new(0.52f, 0.49f, 0.44f, 1);
    public static readonly Vector4 Gutter = new(0.5f, 0.49f, 0.46f, 1);

    /// <summary>The band over the ground that shows where a tunnel runs, and its dashed edges.</summary>
    public static readonly Vector4 TunnelShade = new(0.1f, 0.09f, 0.12f, 0.22f);

    public static readonly Vector4 TunnelTrace = new(0.93f, 0.9f, 0.8f, 0.6f);
    /// <summary>The gravel bed of a tramway, and the paved strip the track lies in along a street.</summary>
    public static readonly Vector4 Ballast = new(0.47f, 0.40f, 0.32f, 1);
    public static readonly Vector4 TrackSlab = new(0.42f, 0.40f, 0.38f, 1);
    /// <summary>The bed of a railway, greyer than a tramway's.</summary>
    public static readonly Vector4 RailBallast = new(0.40f, 0.37f, 0.35f, 1);

    /// <summary>The floor of a railway tunnel, lighter than the ground so that it shows through it.</summary>
    public static readonly Vector4 TunnelBed = new(0.70f, 0.66f, 0.60f, 1);

    public static readonly Vector4 Sleeper = new(0.24f, 0.18f, 0.13f, 1);
    public static readonly Vector4 TramRail = new(0.80f, 0.83f, 0.87f, 1);

    public static readonly Vector4 Red = new(0.95f, 0.12f, 0.1f, 1);
    public static readonly Vector4 Green = new(0.1f, 0.85f, 0.3f, 1);
}
