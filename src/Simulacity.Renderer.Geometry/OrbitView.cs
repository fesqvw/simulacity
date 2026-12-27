using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// A camera circling a point: where it looks, from how far, from which compass side and how steeply. This is
/// the renderer's only state besides its view options (decision 0014).
/// </summary>
public sealed class OrbitView
{
    public const double MinPitch = 8 * Math.PI / 180;
    public const double MaxPitch = 89 * Math.PI / 180;
    public const double MinDistance = 15;
    public const double MaxDistance = 100_000;

    private double _distance = 500;
    private double _pitch = 50 * Math.PI / 180;

    /// <summary>The point looked at, in view coordinates.</summary>
    public Vector3 Target { get; set; }

    public double Distance
    {
        get => _distance;
        set => _distance = Math.Clamp(value, MinDistance, MaxDistance);
    }

    /// <summary>Zero with the camera south of the target looking north; positive turns the camera east.</summary>
    public double Yaw { get; set; }

    /// <summary>The camera's angle above the horizontal.</summary>
    public double Pitch
    {
        get => _pitch;
        set => _pitch = Math.Clamp(value, MinPitch, MaxPitch);
    }

    public Vector3 CameraPosition => Target + (Backward * (float)Distance);

    /// <summary>From the target towards the camera.</summary>
    private Vector3 Backward => new(
        (float)(Math.Sin(Yaw) * Math.Cos(Pitch)), (float)Math.Sin(Pitch), (float)(Math.Cos(Yaw) * Math.Cos(Pitch)));

    /// <summary>The camera's right, which is level.</summary>
    public Vector3 Right => new((float)Math.Cos(Yaw), 0, (float)-Math.Sin(Yaw));

    /// <summary>Away from the camera along the ground.</summary>
    public Vector3 Forward => new((float)-Math.Sin(Yaw), 0, (float)-Math.Cos(Yaw));

    /// <summary>Moves the target along the ground, relative to the camera.</summary>
    public void Pan(double right, double forward) => Target += (Right * (float)right) + (Forward * (float)forward);

    /// <summary>Looks down on a whole map of this size from a set angle, so that all of it is in view.</summary>
    /// <param name="width">The map's size from west to east.</param>
    /// <param name="depth">The map's size from south to north.</param>
    /// <param name="ground">The height to look at.</param>
    /// <param name="verticalFov">The camera's vertical field of view, in radians.</param>
    /// <param name="aspect">The window's width over its height.</param>
    public void Fit(double width, double depth, double ground, double verticalFov, double aspect)
    {
        Target = new Vector3(0, (float)ground, 0);
        Yaw = 0;
        Pitch = 50 * Math.PI / 180;

        double tanY = Math.Tan(verticalFov / 2);
        double tanX = tanY * aspect;
        Vector3 look = -Backward;
        Vector3 up = Vector3.Cross(Right, look);
        double distance = MinDistance;
        foreach ((double x, double z) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var corner = new Vector3((float)(x * width / 2), 0, (float)(z * depth / 2));
            double ahead = Vector3.Dot(corner, look);
            distance = Math.Max(distance, (Math.Abs(Vector3.Dot(corner, Right)) / tanX) - ahead);
            distance = Math.Max(distance, (Math.Abs(Vector3.Dot(corner, up)) / tanY) - ahead);
        }

        Distance = distance * 1.04;
    }
}
