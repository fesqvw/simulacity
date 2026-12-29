namespace Simulacity.Core.Agents;

/// <summary>
/// Settings for how vehicles keep apart from each other (decision 0021). The defaults suit a car.
/// </summary>
public sealed class AgentOptions
{
    /// <summary>The default length of a vehicle, in metres.</summary>
    public const double DefaultVehicleLength = 4.5;

    /// <summary>The default length of a bus, in metres.</summary>
    public const double DefaultBusLength = 12;

    /// <summary>The default length of a tram, in metres.</summary>
    public const double DefaultTramLength = 30;

    /// <summary>How long a train is, in metres.</summary>
    public const double DefaultTrainLength = 60;

    /// <summary>How long a metro train is, in metres.</summary>
    public const double DefaultMetroLength = 90;

    /// <summary>The default rate at which a tram picks up speed, in metres per second squared.</summary>
    public const double DefaultTramAcceleration = 1.2;

    /// <summary>The default rate at which a tram brakes, in metres per second squared.</summary>
    public const double DefaultTramDeceleration = 1.4;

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

    /// <summary>The default rate at which a vehicle picks up speed, in metres per second squared.</summary>
    public const double DefaultAcceleration = 2.5;

    /// <summary>The default rate at which a vehicle brakes, in metres per second squared.</summary>
    public const double DefaultDeceleration = 3.5;

    /// <summary>The default time a vehicle keeps between itself and the one ahead, in seconds.</summary>
    public const double DefaultTimeHeadway = 1.5;

    /// <summary>The default sideways acceleration a driver accepts in a turn, in metres per second squared.</summary>
    public const double DefaultLateralAcceleration = 2.5;

    /// <summary>
    /// The delay that <see cref="QueueDelaySeconds"/> has where it is switched on, in seconds (decision 0069).
    /// </summary>
    public const double DefaultQueueDelaySeconds = 20;

    /// <summary>
    /// The delay a vehicle expects, choosing its way, for each one queueing on a lane of a road, in seconds: a new
    /// trip goes round queues, and so does one under way when it looks again (decision 0069). Zero, the default,
    /// takes no notice of queues. The simulator uses <see cref="DefaultQueueDelaySeconds"/>. Zero or more.
    /// </summary>
    public double QueueDelaySeconds { get; init; }

    /// <summary>
    /// The most a vehicle's speed goes up in a second, in metres per second squared (decision 0032). Above
    /// zero; <see cref="double.PositiveInfinity"/> reaches any speed at once.
    /// </summary>
    public double Acceleration { get; init; } = DefaultAcceleration;

    /// <summary>
    /// The hardest a vehicle brakes, in metres per second squared, and what it plans its stops with (decision
    /// 0032). Above zero; <see cref="double.PositiveInfinity"/> stops at once.
    /// </summary>
    public double Deceleration { get; init; } = DefaultDeceleration;

    /// <summary>
    /// The sideways acceleration vehicles take turns and bends with, in metres per second squared, which sets how
    /// much they slow for them (decision 0036). Above zero; <see cref="double.PositiveInfinity"/> never slows.
    /// </summary>
    public double LateralAcceleration { get; init; } = DefaultLateralAcceleration;

    /// <summary>
    /// The time a vehicle keeps to the one ahead on top of <see cref="MinimumSpacing"/>, in seconds: at a
    /// steady speed it follows <c>MinimumSpacing + speed * TimeHeadway</c> behind (decision 0032). Zero or more.
    /// </summary>
    public double TimeHeadway { get; init; } = DefaultTimeHeadway;

    /// <summary>
    /// A vehicle closer than this to a junction's node, measured along the road, is in the junction, and waiting
    /// vehicles stop this far short of it (decision 0031). Where roads with several lanes meet, the junction reaches
    /// farther along its arms than this (decision 0040, <see cref="Roads.Junction.StopDistance"/>). Above zero.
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
    /// (decision 0028, <see cref="Agent.GaveUp"/>). One that has yet to get on to the road waits ten times as long
    /// (decision 0043). Above zero; <see cref="double.PositiveInfinity"/> never does.
    /// </summary>
    public double GiveUpAfterSeconds { get; init; } = DefaultGiveUpAfterSeconds;

    /// <summary>How long a car is, in metres (<see cref="Agent.Length"/>). Above zero.</summary>
    public double VehicleLength { get; init; } = DefaultVehicleLength;

    /// <summary>How long a bus is, in metres. No shorter than a car.</summary>
    public double BusLength { get; init; } = DefaultBusLength;

    /// <summary>How long a tram is, in metres. No shorter than a car.</summary>
    public double TramLength { get; init; } = DefaultTramLength;

    /// <summary><see cref="Acceleration"/> for a tram.</summary>
    public double TramAcceleration { get; init; } = DefaultTramAcceleration;

    /// <summary><see cref="Deceleration"/> for a tram.</summary>
    public double TramDeceleration { get; init; } = DefaultTramDeceleration;

    /// <summary>The empty road kept between a vehicle's front and the back of the vehicle ahead, in metres. Zero or more.</summary>
    public double MinimumGap { get; init; } = DefaultMinimumGap;

    /// <summary>
    /// The least distance, measured along the road from one vehicle's position to the next one's, that a
    /// vehicle keeps behind a car: <see cref="VehicleLength"/> plus <see cref="MinimumGap"/>. Behind a longer
    /// vehicle it keeps that one's length plus the gap.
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

        if (!double.IsFinite(BusLength) || BusLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(BusLength), "The bus length must be a finite number of metres above zero.");
        }

        if (!double.IsFinite(TramLength) || TramLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(TramLength), "The tram length must be a finite number of metres above zero.");
        }

        if (!(TramAcceleration > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(TramAcceleration), "The acceleration must be a number above zero.");
        }

        if (!(TramDeceleration > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(TramDeceleration), "The deceleration must be a number above zero.");
        }

        if (!double.IsFinite(MinimumGap) || MinimumGap < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumGap), "The gap must be a finite number of metres, zero or more.");
        }

        if (!(Acceleration > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(Acceleration), "The acceleration must be a number above zero.");
        }

        if (!(Deceleration > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(Deceleration), "The deceleration must be a number above zero.");
        }

        if (!(LateralAcceleration > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(LateralAcceleration), "The acceleration must be a number above zero.");
        }

        if (!double.IsFinite(TimeHeadway) || TimeHeadway < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(TimeHeadway), "The headway must be a finite number of seconds, zero or more.");
        }

        if (!double.IsFinite(JunctionRadius) || JunctionRadius <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(JunctionRadius), "The radius must be a finite number of metres above zero.");
        }

        if (!(JunctionPatienceSeconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(JunctionPatienceSeconds), "The time must be a number of seconds, zero or more.");
        }

        if (!double.IsFinite(QueueDelaySeconds) || QueueDelaySeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(QueueDelaySeconds), "The delay must be a finite number of seconds, zero or more.");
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
