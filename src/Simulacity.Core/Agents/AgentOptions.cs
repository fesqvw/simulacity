namespace Simulacity.Core.Agents;

/// <summary>
/// Settings for how vehicles keep apart from each other (decision 0021). The defaults suit a car.
/// </summary>
public sealed class AgentOptions
{
    /// <summary>The default length of a vehicle, in metres.</summary>
    public const double DefaultVehicleLength = 4.5;

    /// <summary>The default gap kept between a vehicle's front and the back of the one ahead, in metres.</summary>
    public const double DefaultMinimumGap = 2;

    /// <summary>The default time a vehicle stands still in traffic before it looks for another way, in seconds.</summary>
    public const double DefaultRerouteAfterSeconds = 30;

    /// <summary>The default time a vehicle stands still in traffic before it gives up, in seconds.</summary>
    public const double DefaultGiveUpAfterSeconds = 120;

    /// <summary>The default distance from a junction's node within which a vehicle is in the junction, in metres.</summary>
    public const double DefaultJunctionRadius = 4;

    /// <summary>The default time a vehicle gives way at a junction before it goes before those with priority, in seconds.</summary>
    public const double DefaultJunctionPatienceSeconds = 10;

    /// <summary>
    /// A vehicle closer than this to a junction's node, measured along the road, is in the junction, and waiting
    /// vehicles stop this far short of it (decision 0031). Above zero.
    /// </summary>
    public double JunctionRadius { get; init; } = DefaultJunctionRadius;

    /// <summary>
    /// How long a vehicle is kept out of a junction by others before it goes before them whatever its
    /// priority, longest waiting first, so that a side road isn't shut out for good (decision 0031). Zero or
    /// more; <see cref="double.PositiveInfinity"/> never does.
    /// </summary>
    public double JunctionPatienceSeconds { get; init; } = DefaultJunctionPatienceSeconds;

    /// <summary>
    /// How long a vehicle held up by traffic on the road ahead stands still before it looks for a way
    /// round, and again after each further such time (decision 0028). Above zero;
    /// <see cref="double.PositiveInfinity"/> never does.
    /// </summary>
    public double RerouteAfterSeconds { get; init; } = DefaultRerouteAfterSeconds;

    /// <summary>
    /// How long a vehicle stands still in traffic before it may give up its trip and leave the road
    /// (decision 0028, <see cref="Agent.GaveUp"/>). Above zero; <see cref="double.PositiveInfinity"/> never does.
    /// </summary>
    public double GiveUpAfterSeconds { get; init; } = DefaultGiveUpAfterSeconds;

    /// <summary>
    /// How long a vehicle is, in metres. Agents are points on the road, so this is only used to work
    /// out <see cref="MinimumSpacing"/>. Above zero.
    /// </summary>
    public double VehicleLength { get; init; } = DefaultVehicleLength;

    /// <summary>The empty road kept between a vehicle's front and the back of the vehicle ahead, in metres. Zero or more.</summary>
    public double MinimumGap { get; init; } = DefaultMinimumGap;

    /// <summary>
    /// The least distance, measured along the road from one vehicle's position to the next one's, that a
    /// vehicle keeps behind the vehicle ahead: <see cref="VehicleLength"/> plus <see cref="MinimumGap"/>.
    /// </summary>
    public double MinimumSpacing => VehicleLength + MinimumGap;

    /// <summary>Checks the settings.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A setting is out of range.</exception>
    public void Validate()
    {
        if (!double.IsFinite(VehicleLength) || VehicleLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(VehicleLength), "The vehicle length must be a finite number of metres above zero.");
        }

        if (!double.IsFinite(MinimumGap) || MinimumGap < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumGap), "The gap must be a finite number of metres, zero or more.");
        }

        if (!double.IsFinite(JunctionRadius) || JunctionRadius <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(JunctionRadius), "The radius must be a finite number of metres above zero.");
        }

        if (!(JunctionPatienceSeconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(JunctionPatienceSeconds), "The time must be a number of seconds, zero or more.");
        }

        if (!(RerouteAfterSeconds > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(RerouteAfterSeconds), "The time must be a number of seconds above zero.");
        }

        if (!(GiveUpAfterSeconds > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(GiveUpAfterSeconds), "The time must be a number of seconds above zero.");
        }
    }
}
