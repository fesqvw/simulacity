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

    private readonly double _unlimitedSpeed; // On a segment with no limit; at most the free-flow speed.

    private readonly TravelModes _mode; // None for a car.

    private readonly RoadQueues? _queues; // Those to allow for, if any.

    private RouteCost(double freeFlowSpeed, double unlimitedSpeed, TravelModes mode = TravelModes.None, RoadQueues? queues = null)
    {
        _queues = queues;
        _mode = mode;
        _freeFlowSpeed = freeFlowSpeed;
        _unlimitedSpeed = Math.Min(freeFlowSpeed, unlimitedSpeed);
    }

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
    public static RouteCost TravelTime(double freeFlowSpeed) => TravelTime(freeFlowSpeed, freeFlowSpeed);

    /// <summary>
    /// Minimise the travel time for something that goes at <paramref name="freeFlowSpeed"/> at most, and on a
    /// segment with no limit no faster than <paramref name="unlimitedSpeed"/> (decision 0044).
    /// </summary>
    /// <param name="freeFlowSpeed">The top speed, in metres per second.</param>
    /// <param name="unlimitedSpeed">The speed where there is no limit, in metres per second.</param>
    /// <exception cref="ArgumentOutOfRangeException">A speed isn't a finite number above zero.</exception>
    public static RouteCost TravelTime(double freeFlowSpeed, double unlimitedSpeed)
    {
        SpeedLimits.RequireSpeed(freeFlowSpeed, nameof(freeFlowSpeed));
        SpeedLimits.RequireSpeed(unlimitedSpeed, nameof(unlimitedSpeed));
        return new RouteCost(freeFlowSpeed, unlimitedSpeed);
    }

    /// <summary>Who the route is for, which says where it may go: a car unless said otherwise.</summary>
    public TravelModes Mode => _mode == TravelModes.None ? TravelModes.Car : _mode;

    /// <summary>
    /// Whether whoever the route is for may go along a segment from its start to its end, or the other way. People on
    /// foot go both ways along a one-way road; vehicles only where it has a lane (decision 0067).
    /// </summary>
    internal bool MayGo(RoadSegment segment, bool forward) => Mode == TravelModes.Foot || segment.CanDrive(forward);

    /// <summary>The same cost for another kind of vehicle, such as <see cref="TravelModes.Tram"/>.</summary>
    public RouteCost For(TravelModes mode) =>
        new(_freeFlowSpeed, _unlimitedSpeed, mode == TravelModes.Car ? TravelModes.None : mode, _queues);

    /// <summary>The same travel-time cost, allowing for the delay from queues (decision 0069).</summary>
    internal RouteCost Around(RoadQueues? queues) => new(_freeFlowSpeed, _unlimitedSpeed, _mode, queues);

    /// <summary>The delay from queues on a road going one way, in seconds; none for a cost by length.</summary>
    internal double DelayOn(RoadSegment segment, bool forward) =>
        IsTravelTime && _queues is not null ? _queues.DelayOn(segment, forward) : 0;

    /// <summary>Whether this minimises travel time rather than length.</summary>
    public bool IsTravelTime => _freeFlowSpeed > 0;

    /// <summary>The free-flow speed in metres per second for a travel-time cost; 0 for <see cref="Length"/>.</summary>
    public double FreeFlowSpeed => _freeFlowSpeed;

    /// <summary>The cost of a segment of the given length and speed limit, in metres or seconds.</summary>
    public double Of(double length, double? speedLimit) =>
        !IsTravelTime
            ? length
            : length / (speedLimit is { } limit ? Math.Min(_freeFlowSpeed, limit) : _unlimitedSpeed);

    /// <inheritdoc />
    public bool Equals(RouteCost other) =>
        _freeFlowSpeed == other._freeFlowSpeed && _unlimitedSpeed == other._unlimitedSpeed && _mode == other._mode;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RouteCost other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_freeFlowSpeed, _unlimitedSpeed, _mode);

    /// <summary>Whether two costs are the same.</summary>
    public static bool operator ==(RouteCost left, RouteCost right) => left.Equals(right);

    /// <summary>Whether two costs differ.</summary>
    public static bool operator !=(RouteCost left, RouteCost right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => IsTravelTime ? $"travel time at {_freeFlowSpeed} m/s" : "length";
}
