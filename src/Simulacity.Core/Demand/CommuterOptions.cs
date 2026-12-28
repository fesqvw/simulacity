using Simulacity.Core.Roads;

namespace Simulacity.Core.Demand;

/// <summary>
/// The settings for commuting (decision 0020): how residents are matched with jobs, how many agents
/// stand for them, and what a day looks like. The defaults are chosen to make a few thousand
/// <c>step</c>s show a whole working day on the starting map.
/// </summary>
public sealed record CommuterOptions
{
    /// <summary>
    /// How many residents one commuter agent stands for. A flow of 25 residents from one home to one
    /// workplace becomes three agents (10, 10 and 5 residents). Default 10, so a home of 20 residents
    /// sends two agents.
    /// </summary>
    public int ResidentsPerAgent { get; init; } = 10;

    /// <summary>
    /// How far a building's access node may be from the middle of its cell, in metres
    /// (see <see cref="World.AccessPointOf"/>). A building with no road this close takes no part.
    /// </summary>
    public double AccessDistance { get; init; } = 100;

    /// <summary>The longest commute considered, as a distance along the roads between the two access nodes, in metres.</summary>
    public double MaxCommuteDistance { get; init; } = 2000;

    /// <summary>
    /// How commuters may travel: on foot, by car and by bus (all of them by default), choosing for each the
    /// cheapest (see <see cref="ModeChoice"/>). The bus also needs <see cref="TravelModes.Foot"/>, to get to it.
    /// </summary>
    public TravelModes Modes { get; init; } = TravelModes.Foot | TravelModes.Car | TravelModes.Bus;

    /// <summary>What a car trip costs on top of the driving, in seconds: walking to the car, parking and the like.</summary>
    public double CarOverheadSeconds { get; init; } = 200;

    /// <summary>The longest walk anyone with a car takes, in metres. Without one they walk however far it is.</summary>
    public double MaxWalkDistance { get; init; } = 1200;

    /// <summary>
    /// The share of commuters that have a car, from 0 to 1. Which ones comes from their IDs. Where
    /// <see cref="Modes"/> has no other way than the car, all of them have one.
    /// </summary>
    public double CarOwnership { get; init; } = 0.7;

    /// <summary>The speed cars drive at on roads with no limit, in metres per second, or <see langword="null"/> for 50 km/h.</summary>
    public double? AgentSpeed { get; init; }

    /// <summary>
    /// How long a simulated day is, in ticks of <see cref="Simulation.TickSeconds"/>. Default 7200: a day is two
    /// hours, so one simulated hour is five minutes, or 300 ticks. At that a 500 m walk takes about 70 minutes of
    /// the city's clock.
    /// </summary>
    public double DayLengthSeconds { get; init; } = 7200;

    /// <summary>The hour of the day (0 up to 24) the clock shows when commuting is switched on. Default 6.75, a quarter to seven.</summary>
    public double StartHour { get; init; } = 6.75;

    /// <summary>The hour commuters start leaving home for work. Default 7.</summary>
    public double MorningDepartureHour { get; init; } = 7;

    /// <summary>The hour commuters start leaving work for home. Default 17.</summary>
    public double EveningDepartureHour { get; init; } = 17;

    /// <summary>
    /// How many hours a departure is spread over. Each commuter leaves at its own fixed moment from the
    /// start hour up to the start hour plus this. Default 1. Zero makes everyone leave together.
    /// </summary>
    public double DepartureSpreadHours { get; init; } = 1;

    /// <summary>One simulated hour, in seconds.</summary>
    internal double HourSeconds => DayLengthSeconds / 24;

    /// <summary>Checks that the settings make sense.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A setting is out of range or the times are not in order.</exception>
    public void Validate()
    {
        if (ResidentsPerAgent < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ResidentsPerAgent), ResidentsPerAgent, "An agent stands for at least one resident.");
        }

        RequireFinite(AccessDistance, nameof(AccessDistance), 0);
        RequireFinite(MaxCommuteDistance, nameof(MaxCommuteDistance), 0);
        RequireFinite(DayLengthSeconds, nameof(DayLengthSeconds), 24 * Simulation.TickSeconds);
        RequireFinite(StartHour, nameof(StartHour), 0);
        RequireFinite(MorningDepartureHour, nameof(MorningDepartureHour), 0);
        RequireFinite(EveningDepartureHour, nameof(EveningDepartureHour), 0);
        RequireFinite(DepartureSpreadHours, nameof(DepartureSpreadHours), 0);

        RequireFinite(CarOverheadSeconds, nameof(CarOverheadSeconds), 0);
        RequireFinite(MaxWalkDistance, nameof(MaxWalkDistance), 0);
        RequireFinite(CarOwnership, nameof(CarOwnership), 0);

        if (CarOwnership > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(CarOwnership), CarOwnership, "It is a share, from 0 to 1.");
        }

        if ((Modes & (TravelModes.Foot | TravelModes.Car)) == 0
            || (Modes & ~(TravelModes.Foot | TravelModes.Car | TravelModes.Bus)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Modes), Modes, "Commuters walk or drive, or both, and may take the bus.");
        }

        if (AgentSpeed is { } speed && (!double.IsFinite(speed) || speed <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(AgentSpeed), speed, "The speed must be a finite number of metres per second above zero.");
        }

        if (StartHour >= 24)
        {
            throw new ArgumentOutOfRangeException(nameof(StartHour), StartHour, "The start hour must be less than 24.");
        }

        if (MorningDepartureHour + DepartureSpreadHours > EveningDepartureHour || EveningDepartureHour + DepartureSpreadHours > 24)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EveningDepartureHour),
                "The morning departures must end before the evening ones start, and the evening ones before midnight.");
        }
    }

    private static void RequireFinite(double value, string name, double minimum)
    {
        if (!double.IsFinite(value) || value < minimum)
        {
            throw new ArgumentOutOfRangeException(name, value, $"The value must be a finite number of {minimum} or more.");
        }
    }
}
