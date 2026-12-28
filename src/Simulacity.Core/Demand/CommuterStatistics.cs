namespace Simulacity.Core.Demand;

/// <summary>A summary of the commuting in a city (decision 0020), as of the last time the plan was worked out.</summary>
/// <param name="Residents">All residents of all homes.</param>
/// <param name="Employed">Residents who have a job.</param>
/// <param name="Unemployed">Residents with no job.</param>
/// <param name="UnconnectedResidents">Residents of homes with no access node, who are among the unemployed.</param>
/// <param name="Jobs">All jobs.</param>
/// <param name="Vacancies">Jobs nobody has.</param>
/// <param name="Commuters">How many commuter groups there are (each stands for up to <see cref="CommuterOptions.ResidentsPerAgent"/> residents).</param>
/// <param name="AtHome">Commuter groups at home.</param>
/// <param name="AtWork">Commuter groups at work.</param>
/// <param name="Travelling">Commuter groups on the road, in either direction. This is how many agents are active.</param>
/// <param name="Day">The day number, counted from 0.</param>
/// <param name="TimeOfDayHours">The time of day on a 24-hour clock, as hours with a fraction (7.5 is half past seven).</param>
public sealed record CommuterStatistics(
    int Residents,
    int Employed,
    int Unemployed,
    int UnconnectedResidents,
    int Jobs,
    int Vacancies,
    int Commuters,
    int AtHome,
    int AtWork,
    int Travelling,
    long Day,
    double TimeOfDayHours)
{
    /// <summary>The number of agents on the road: the same as <see cref="Travelling"/>.</summary>
    public int AgentsActive => Travelling;

    /// <summary>How many commuter groups go on foot.</summary>
    public int Walk { get; init; }

    /// <summary>How many commuter groups go by car.</summary>
    public int Drive { get; init; }

    /// <summary>How many commuter groups go by bus.</summary>
    public int Ride { get; init; }
}
