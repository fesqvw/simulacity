using Simulacity.Core.Agents;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Demand;

/// <summary>How a commuter gets to work and back (decisions 0049 and 0050): whichever way costs least.</summary>
public static class ModeChoice
{
    /// <summary>
    /// Chooses between the car, at its free-flow driving time and <see cref="CommuterOptions.CarOverheadSeconds"/>,
    /// walking at 1.4 m/s, and the bus, at what <see cref="Transit.JourneyPlanner"/> says it costs. The cheapest
    /// wins; on a tie the car, then walking. Someone with another way walks no farther than
    /// <see cref="CommuterOptions.MaxWalkDistance"/> rather than drive; someone who can't drive walks however far
    /// it is, if that is cheapest.
    /// </summary>
    /// <param name="driveSeconds">How long the drive takes, or infinity if there is no way by car.</param>
    /// <param name="walkDistance">How far the walk is in metres, or infinity if there is no way on foot.</param>
    /// <param name="hasCar">Whether this commuter has a car.</param>
    /// <param name="options">The settings.</param>
    /// <param name="busSeconds">What the way by bus costs, or infinity if there is none.</param>
    /// <returns>
    /// <see cref="TravelModes.Foot"/>, <see cref="TravelModes.Car"/>, <see cref="TravelModes.Bus"/>, or none if there
    /// is no way.
    /// </returns>
    public static TravelModes Choose(
        double driveSeconds, double walkDistance, bool hasCar, CommuterOptions options,
        double busSeconds = double.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(options);

        bool drive = (options.Modes & TravelModes.Car) != 0 && hasCar && double.IsFinite(driveSeconds);
        bool walk = (options.Modes & TravelModes.Foot) != 0 && double.IsFinite(walkDistance)
            && (!drive || walkDistance <= options.MaxWalkDistance);
        double car = drive ? driveSeconds + options.CarOverheadSeconds : double.PositiveInfinity;
        double foot = walk ? walkDistance / Agent.DefaultPersonSpeed : double.PositiveInfinity;
        double bus = (options.Modes & TravelModes.Bus) != 0 ? busSeconds : double.PositiveInfinity;

        if (bus < car && bus < foot)
        {
            return TravelModes.Bus;
        }

        if (foot < car)
        {
            return TravelModes.Foot;
        }

        return drive ? TravelModes.Car : TravelModes.None;
    }
}
