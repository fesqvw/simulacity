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
    }
}
