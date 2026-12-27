using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>The ground's colours by height, from green lowland to grey peaks, as in the console (decision 0015).</summary>
public static class HeightPalette
{
    /// <summary>The least height range the colours span, so a gentle rise doesn't turn into a mountain.</summary>
    public const double MinimumRange = 40;

    public static Vector4 Lowland { get; } = Rgb(0x5a, 0x8f, 0x45);

    public static Vector4 Water { get; } = Rgb(0x2f, 0x6f, 0xb0);

    public static Vector4 Earth { get; } = Rgb(0x6b, 0x52, 0x3a);

    private static readonly Vector4[] Stops =
    [
        Lowland, Rgb(0x7f, 0xa3, 0x4c), Rgb(0xab, 0xa5, 0x55), Rgb(0xa8, 0x83, 0x4e), Rgb(0x8d, 0x6b, 0x55), Rgb(0xc4, 0xc0, 0xba),
    ];

    /// <summary>The colour at a height, on a map whose ground goes from <paramref name="lowest"/> to <paramref name="highest"/>.</summary>
    public static Vector4 At(double height, double lowest, double highest)
    {
        double range = Math.Max(highest - lowest, MinimumRange);
        double place = Math.Clamp((height - lowest) / range, 0, 1) * (Stops.Length - 1);
        int stop = Math.Min((int)place, Stops.Length - 2);
        return Vector4.Lerp(Stops[stop], Stops[stop + 1], (float)(place - stop));
    }

    private static Vector4 Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1);
}
