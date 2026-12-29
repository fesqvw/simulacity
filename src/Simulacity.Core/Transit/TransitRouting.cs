using Simulacity.Core.Agents;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Transit;

/// <summary>The way a vehicle goes from one stop to the next.</summary>
/// <param name="Route">The whole segments it goes along, from the one with the first stop to the one with the second.</param>
/// <param name="Metres">How far it is from stop to stop.</param>
/// <param name="Seconds">How long that takes with nothing in the way.</param>
public sealed record LineLeg(Route Route, double Metres, double Seconds);

/// <summary>A line as it can be run on the roads there are now.</summary>
/// <param name="Suspended">Why no vehicles run on it, or <see langword="null"/> if they do.</param>
/// <param name="Legs">The legs of each pattern; none while suspended.</param>
public sealed record LineCheck(string? Suspended, IReadOnlyList<IReadOnlyList<LineLeg>> Legs)
{
    /// <summary>The length of all its patterns, in metres.</summary>
    public double Metres => Legs.Sum(pattern => pattern.Sum(leg => leg.Metres));

    /// <summary>How long a vehicle would take round all its patterns with nothing in the way, waits at stops included.</summary>
    public double RoundTripSeconds => Legs.Sum(pattern => pattern.Sum(leg => leg.Seconds + TransitSystem.DwellSeconds));
}

internal static class TransitRouting
{
    private static readonly RouteCost BusCost =
        RouteCost.TravelTime(Agent.DefaultBusTopSpeed, Agent.DefaultSpeedOf(AgentKind.Bus));

    private static readonly RouteCost TramCost =
        RouteCost.TravelTime(Agent.DefaultTramTopSpeed, Agent.DefaultSpeedOf(AgentKind.Tram)).For(TravelModes.Tram);

    /// <summary>The quickest way from a stop to another, or <see langword="null"/> if there is none.</summary>
    public static LineLeg? Leg(RoadNetwork roads, Stop from, Stop to)
    {
        if (PointRouting.Directed(
                roads, from.At, from.Forward, to.At, to.Forward, from.Mode == TransitMode.Tram ? TramCost : BusCost, out double start) is not { } route)
        {
            return null;
        }

        double last = route.Steps[^1].Length;
        double there = Math.Clamp(to.Forward ? to.At.Offset : last - to.At.Offset, 0, last);
        double metres = Math.Max(0, route.TotalLength - start - (last - there));
        double seconds = route.TotalLength > 0 ? route.TravelSeconds!.Value * metres / route.TotalLength : 0;
        return new LineLeg(route, metres, seconds);
    }
}
