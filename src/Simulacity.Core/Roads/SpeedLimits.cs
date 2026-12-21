namespace Simulacity.Core.Roads;

/// <summary>
/// Helpers for speeds on roads (decision 0022). Speeds are metres per second inside the simulation;
/// people think in kilometres per hour, so the front ends convert at the edge.
/// </summary>
public static class SpeedLimits
{
    private const double MetresPerSecondPerKmh = 1 / 3.6;

    /// <summary>Converts kilometres per hour to metres per second.</summary>
    public static double FromKilometresPerHour(double kilometresPerHour) => kilometresPerHour * MetresPerSecondPerKmh;

    /// <summary>Converts metres per second to kilometres per hour.</summary>
    public static double ToKilometresPerHour(double metresPerSecond) => metresPerSecond / MetresPerSecondPerKmh;

    /// <summary>Throws unless a speed is a finite number above zero.</summary>
    internal static void RequireSpeed(double metresPerSecond, string parameterName)
    {
        if (!double.IsFinite(metresPerSecond) || metresPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName, metresPerSecond, "A speed must be a finite number above zero, in metres per second.");
        }
    }
}
