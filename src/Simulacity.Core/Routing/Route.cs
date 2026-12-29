using Simulacity.Core.Roads;

namespace Simulacity.Core.Routing;

/// <summary>
/// One segment of a <see cref="Route"/>, and which way it is travelled.
/// </summary>
/// <param name="Segment">The segment.</param>
/// <param name="From">The node the step starts at: the segment's start if <see cref="Forward"/>, else its end.</param>
/// <param name="To">The node the step ends at.</param>
/// <param name="Length">The segment's length when the route was found, in metres.</param>
/// <param name="Forward">
/// Whether the step goes from the segment's start node to its end node (along its polyline), rather
/// than from its end to its start.
/// </param>
/// <param name="Seconds">
/// The time the step takes at the route's free-flow speed, within the segment's speed limit as it was when the
/// route was found (decision 0022), or <see langword="null"/> for a route found by length.
/// </param>
public readonly record struct RouteStep(SegmentId Segment, NodeId From, NodeId To, double Length, bool Forward, double? Seconds = null)
{
    /// <summary>
    /// Whether the segment still exists in the network, joining the same two nodes as when the route
    /// was found, and may still be driven along this way. Where it is never changes (decision 0011), so this is false
    /// only if it was removed or made one-way against the step (decision 0067).
    /// </summary>
    public bool IsValidIn(RoadNetwork roads)
    {
        ArgumentNullException.ThrowIfNull(roads);

        if (!roads.ContainsSegment(Segment))
        {
            return false;
        }

        RoadSegment segment = roads.GetSegment(Segment);
        return segment.CanDrive(Forward) && (Forward
            ? segment.Start == From && segment.End == To
            : segment.End == From && segment.Start == To);
    }
}

/// <summary>
/// A path through the road graph: an ordered list of segments, each with the direction it is
/// travelled in. A route only holds IDs and the length it had when it was found. It never caches
/// geometry, so it can't go stale silently: <see cref="IsValidIn"/> says whether it still can be
/// followed (decision 0017).
/// </summary>
public sealed class Route
{
    /// <summary>Creates a route from consecutive steps. The steps must join up: each starts where the previous ended.</summary>
    /// <exception cref="ArgumentException">The steps don't join up.</exception>
    public Route(NodeId start, IEnumerable<RouteStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        Steps = [.. steps];
        Start = start;
        End = start;
        double seconds = 0;
        bool timed = true;
        foreach (RouteStep step in Steps)
        {
            if (step.From != End)
            {
                throw new ArgumentException($"Step along {step.Segment} starts at {step.From}, but the route is at {End}.", nameof(steps));
            }

            End = step.To;
            TotalLength += step.Length;
            if (step.Seconds is { } stepSeconds)
            {
                seconds += stepSeconds;
            }
            else
            {
                timed = false;
            }
        }

        TravelSeconds = timed ? seconds : null;
    }

    /// <summary>The node the route starts at.</summary>
    public NodeId Start { get; }

    /// <summary>The node the route ends at. The same as <see cref="Start"/> for a route with no steps.</summary>
    public NodeId End { get; }

    /// <summary>The segments to travel, in order.</summary>
    public IReadOnlyList<RouteStep> Steps { get; }

    /// <summary>The sum of the steps' lengths, in metres.</summary>
    public double TotalLength { get; }

    /// <summary>
    /// The sum of the steps' travel times in seconds, when the route was found by travel time
    /// (<see cref="RouteCost.TravelTime"/>); <see langword="null"/> if any step has no time. A route with no
    /// steps takes no time. Like the lengths it is what the route cost when found: a speed limit that changes
    /// later doesn't make the route invalid (<see cref="IsValidIn"/>), only possibly no longer the quickest.
    /// </summary>
    public double? TravelSeconds { get; }

    /// <summary>
    /// Whether every step's segment still exists, joining the same nodes, from the given step on.
    /// </summary>
    public bool IsValidIn(RoadNetwork roads, int fromStep = 0) => FirstInvalidStep(roads, fromStep) < 0;

    /// <summary>The index of the first step, from <paramref name="fromStep"/> on, that can no longer be followed; -1 if all can.</summary>
    public int FirstInvalidStep(RoadNetwork roads, int fromStep = 0)
    {
        ArgumentNullException.ThrowIfNull(roads);

        for (int i = Math.Max(fromStep, 0); i < Steps.Count; i++)
        {
            if (!Steps[i].IsValidIn(roads))
            {
                return i;
            }
        }

        return -1;
    }
}
