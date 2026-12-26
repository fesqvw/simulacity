namespace Simulacity.Core.Agents;

/// <summary>
/// The arithmetic of braking when time passes in whole steps (decision 0032). A vehicle goes at one speed for
/// each step and may lose at most <c>deceleration * step</c> of it between two, so these are exact: a vehicle
/// that keeps to <see cref="MaxSpeed"/> never has to brake harder than that.
/// </summary>
internal static class Driving
{
    /// <summary>
    /// How far a vehicle goes if it travels this step at <paramref name="speed"/> and then brakes as hard as
    /// it may until it stands, in metres.
    /// </summary>
    public static double StoppingDistance(double speed, double deceleration, double step)
    {
        if (speed <= 0)
        {
            return 0;
        }

        double drop = deceleration * step;
        if (!(speed > drop))
        {
            return speed * step;
        }

        double whole = Math.Floor(speed / drop);
        return step * (((whole + 1) * speed) - (drop * whole * (whole + 1) / 2));
    }

    /// <summary>How much further than this step's travel it takes to stand, having travelled at a speed.</summary>
    public static double BrakingDistance(double speed, double deceleration, double step) =>
        StoppingDistance(speed - (deceleration * step), deceleration, step);

    /// <summary>
    /// The fastest a vehicle may go this step if it must be down to <paramref name="target"/> within
    /// <paramref name="distance"/> metres. With a <paramref name="headway"/> (only for a target of zero) it
    /// also leaves what it would travel in that many seconds at the speed it picks.
    /// </summary>
    public static double MaxSpeed(double distance, double target, double headway, double deceleration, double step)
    {
        if (step <= 0)
        {
            return 0;
        }

        if (distance <= 0)
        {
            return target;
        }

        if (double.IsPositiveInfinity(deceleration))
        {
            return Math.Max(target, distance / (step + headway));
        }

        // The number of whole steps of braking that fit, then the speed that uses the distance up exactly.
        double unit = deceleration * step * step;
        double linear = (unit / 2) + (target * step) + (deceleration * step * headway);
        double whole = Math.Floor((Math.Sqrt((linear * linear) + (2 * unit * distance)) - linear) / unit);
        double speed = (distance + (unit * whole * (whole + 1) / 2)) / (((whole + 1) * step) + headway);
        return Math.Max(target, speed);
    }
}
