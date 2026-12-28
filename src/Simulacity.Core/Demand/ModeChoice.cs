using Simulacity.Core.Agents;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Demand;

/// <summary>How a commuter gets to work and back (decision 0049): whichever way is quicker.</summary>
public static class ModeChoice
{
    /// <summary>
    /// Chooses between the car, at its free-flow driving time and <see cref="CommuterOptions.CarOverheadSeconds"/>,
    /// and walking at 1.4 m/s. The quicker wins, and the car on a tie. Someone with a car walks no farther than
    /// <see cref="CommuterOptions.MaxWalkDistance"/>; someone who can't drive walks however far it is.
    /// </summary>
    /// <param name="driveSeconds">How long the drive takes, or infinity if there is no way by car.</param>
    /// <param name="walkDistance">How far the walk is in metres, or infinity if there is no way on foot.</param>
    /// <param name="hasCar">Whether this commuter has a car.</param>
    /// <param name="options">The settings.</param>
    /// <returns><see cref="TravelModes.Foot"/>, <see cref="TravelModes.Car"/>, or none if there is no way.</returns>
    public static TravelModes Choose(double driveSeconds, double walkDistance, bool hasCar, CommuterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        bool drive = (options.Modes & TravelModes.Car) != 0 && hasCar && double.IsFinite(driveSeconds);
        bool walk = (options.Modes & TravelModes.Foot) != 0 && double.IsFinite(walkDistance)
            && (!drive || walkDistance <= options.MaxWalkDistance);
        if (walk && (!drive || walkDistance / Agent.DefaultPersonSpeed < driveSeconds + options.CarOverheadSeconds))
        {
            return TravelModes.Foot;
        }

        return drive ? TravelModes.Car : TravelModes.None;
    }
}
