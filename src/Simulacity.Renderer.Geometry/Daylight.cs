using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>The light at a time of day.</summary>
/// <param name="TowardsSun">The direction of the sun (the moon at night), in view coordinates.</param>
/// <param name="Sun">Its colour.</param>
/// <param name="SunEnergy">Its strength.</param>
/// <param name="Sky">The colour of the sky near the horizon.</param>
/// <param name="Zenith">The colour of the sky overhead.</param>
/// <param name="SkyEnergy">How strongly the sky lights the shade.</param>
public readonly record struct Daylight(
    Vector3 TowardsSun, Vector3 Sun, float SunEnergy, Vector3 Sky, Vector3 Zenith, float SkyEnergy)
{
    /// <summary>The light when the city has no clock: a clear afternoon.</summary>
    public static Daylight Default { get; } = Day(Direction(225, 40), 0);

    /// <summary>
    /// The light at an hour from 0 to 24. The sun goes from the east by the south to the west, and is never so
    /// low that shadows hide the city; nights are moonlit and stay readable.
    /// </summary>
    public static Daylight At(double hour)
    {
        hour = ((hour % 24) + 24) % 24;

        // Fully day from 6, when the city's clock starts, to 18.5; fully night from 20.5 to 4.5.
        double day = hour < 12 ? Smooth((hour - 4.5) / 1.5) : Smooth((20.5 - hour) / 2);
        double through = Math.Clamp((hour - 6) / 13, 0, 1);
        double elevation = 28 + (26 * Math.Sin(Math.PI * through));
        double compass = 100 + (170 * through);

        // Low sun is warm, though not so much that the ground loses its colour.
        double warm = 0.8 * (1 - Smooth((elevation - 28) / 18));
        Daylight lit = Day(Direction(compass, elevation), (float)warm);
        var night = new Daylight(
            Direction(220, 48), new(0.55f, 0.66f, 1.0f), 0.35f, new(0.16f, 0.21f, 0.34f), new(0.04f, 0.06f, 0.14f), 0.75f);
        float t = (float)day;

        // The sun and moon change places halfway, when both are faint.
        float fade = Math.Abs((2 * t) - 1);
        return new Daylight(
            t >= 0.5f ? lit.TowardsSun : night.TowardsSun,
            t >= 0.5f ? lit.Sun : night.Sun,
            float.Lerp(0.25f, t >= 0.5f ? lit.SunEnergy : night.SunEnergy, fade),
            Vector3.Lerp(night.Sky, lit.Sky, t),
            Vector3.Lerp(night.Zenith, lit.Zenith, t),
            float.Lerp(night.SkyEnergy, lit.SkyEnergy, t));
    }

    private static Daylight Day(Vector3 towards, float warm) => new(
        towards,
        Vector3.Lerp(new(1.0f, 0.95f, 0.86f), new(1.0f, 0.72f, 0.48f), warm),
        1.25f,
        Vector3.Lerp(new(0.70f, 0.80f, 0.90f), new(0.80f, 0.77f, 0.78f), warm),
        new(0.30f, 0.50f, 0.80f),
        0.75f);

    // A compass bearing (0 north, 90 east) and a height above the horizon, both in degrees.
    private static Vector3 Direction(double compass, double elevation)
    {
        double c = double.DegreesToRadians(compass), e = double.DegreesToRadians(elevation);
        return new Vector3((float)(Math.Sin(c) * Math.Cos(e)), (float)Math.Sin(e), (float)(-Math.Cos(c) * Math.Cos(e)));
    }

    private static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }
}
