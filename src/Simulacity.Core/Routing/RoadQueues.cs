using Simulacity.Core.Roads;

namespace Simulacity.Core.Routing;

/// <summary>
/// How many vehicles stand queueing on each way along each road, and the delay a route should expect from them
/// (decision 0069). Without it every vehicle takes the same quickest way however long the queue on it is.
/// </summary>
internal sealed class RoadQueues(double secondsPerVehicle)
{
    private readonly Dictionary<(SegmentId Segment, bool Forward), int> _standing = [];

    public bool IsEmpty => _standing.Count == 0;

    public void Clear() => _standing.Clear();

    /// <summary>Counts a vehicle queueing on a road, going one way.</summary>
    public void Add(SegmentId segment, bool forward) =>
        _standing[(segment, forward)] = _standing.GetValueOrDefault((segment, forward)) + 1;

    /// <summary>How long the queue on a road adds to going along it one way, in seconds.</summary>
    public double DelayOn(RoadSegment segment, bool forward) =>
        _standing.TryGetValue((segment.Id, forward), out int standing)
            ? standing * secondsPerVehicle / Math.Max(1, forward ? segment.LanesForward : segment.LanesBackward)
            : 0;
}
