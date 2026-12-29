using Simulacity.Core;
using Simulacity.Core.Agents;

namespace Simulacity.Tests;

/// <summary>
/// Vehicles that reach any speed or stop at once, don't slow for turns and keep no headway, for tests of who goes where and in what
/// order, with round numbers. How they speed up, brake and follow is tested in DrivingTests (decision 0032),
/// and slowing for turns and arrivals in CorneringTests (decision 0036).
/// </summary>
internal static class Instant
{
    public static AgentOptions Options { get; } = With();

    public static AgentTechnique Technique() => new(Options);

    public static Simulation Simulation(World world) => new(world, Technique());

    public static AgentOptions With(
        double vehicleLength = AgentOptions.DefaultVehicleLength,
        double minimumGap = AgentOptions.DefaultMinimumGap,
        double junctionPatience = AgentOptions.DefaultJunctionPatienceSeconds,
        double reroute = AgentOptions.DefaultRerouteAfterSeconds,
        double giveUp = AgentOptions.DefaultGiveUpAfterSeconds) => new()
        {
            Acceleration = double.PositiveInfinity,
            Deceleration = double.PositiveInfinity,
            TramAcceleration = double.PositiveInfinity,
            TramDeceleration = double.PositiveInfinity,
            LateralAcceleration = double.PositiveInfinity,
            TimeHeadway = 0,
            VehicleLength = vehicleLength,
            MinimumGap = minimumGap,
            JunctionPatienceSeconds = junctionPatience,
            RerouteAfterSeconds = reroute,
            GiveUpAfterSeconds = giveUp,
        };
}
