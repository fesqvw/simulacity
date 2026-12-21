using Simulacity.Core.Roads;

namespace Simulacity.Core.Routing;

/// <summary>
/// What <see cref="Router.FindRoute(RoadNetwork, Simulacity.Core.Roads.NodeId, Simulacity.Core.Roads.NodeId, RouteCost)"/>
/// minimises (decision 0022): the length of the route, or the time it takes at a free-flow speed.
/// The default value is <see cref="Length"/>.
/// </summary>
public readonly struct RouteCost : IEquatable<RouteCost>
{
    private readonly double _freeFlowSpeed; // 0 for length.

    private RouteCost(double freeFlowSpeed) => _freeFlowSpeed = freeFlowSpeed;

    /// <summary>Minimise the distance travelled, in metres. Speed limits are ignored.</summary>
    public static RouteCost Length => default;

    /// <summary>
    /// Minimise the travel time, in seconds, for something that goes at <paramref name="freeFlowSpeed"/>
    /// where it can and at a segment's speed limit where that is lower. Time on a segment is its length
    /// divided by that speed. People on foot are not limited by road speed limits (decision 0022): to
    /// route them by time, give a speed no higher than the lowest limit, or use <see cref="Length"/>.
    /// </summary>
    /// <param name="freeFlowSpeed">The speed with no limit, in metres per second.</param>
    /// <exception cref="ArgumentOutOfRangeException">The speed isn't a finite number above zero.</exception>
    public static RouteCost TravelTime(double freeFlowSpeed)
    {
        SpeedLimits.RequireSpeed(freeFlowSpeed, nameof(freeFlowSpeed));
        return new RouteCost(freeFlowSpeed);
    }

    /// <summary>Whether this minimises travel time rather than length.</summary>
    public bool IsTravelTime => _freeFlowSpeed > 0;

    /// <summary>The free-flow speed in metres per second for a travel-time cost; 0 for <see cref="Length"/>.</summary>
    public double FreeFlowSpeed => _freeFlowSpeed;

    /// <summary>The cost of a segment of the given length and speed limit, in metres or seconds.</summary>
    public double Of(double length, double? speedLimit) =>
        !IsTravelTime
            ? length
            : length / (speedLimit is { } limit ? Math.Min(_freeFlowSpeed, limit) : _freeFlowSpeed);

    /// <inheritdoc />
    public bool Equals(RouteCost other) => _freeFlowSpeed == other._freeFlowSpeed;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RouteCost other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _freeFlowSpeed.GetHashCode();

    /// <summary>Whether two costs are the same.</summary>
    public static bool operator ==(RouteCost left, RouteCost right) => left.Equals(right);

    /// <summary>Whether two costs differ.</summary>
    public static bool operator !=(RouteCost left, RouteCost right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => IsTravelTime ? $"travel time at {_freeFlowSpeed} m/s" : "length";
}
