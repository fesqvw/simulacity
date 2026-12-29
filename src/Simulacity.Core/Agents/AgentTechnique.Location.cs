using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

/// <summary>A segment an agent is on or goes on to.</summary>
/// <param name="Segment">The segment.</param>
/// <param name="Forward">Whether it is travelled from its start node to its end node.</param>
/// <param name="Length">Its length, in metres.</param>
/// <param name="EndDistance">How far along it, the way travelled, the trip ends; null if it goes on to the far end.</param>
public readonly record struct RoadLeg(SegmentId Segment, bool Forward, double Length, double? EndDistance);

/// <summary>Where an agent is along the roads as they are now.</summary>
/// <param name="On">The segment it is on.</param>
/// <param name="Distance">How far along it, the way travelled, in metres.</param>
/// <param name="Next">The segment it goes on to, or null if there is none or it has been removed.</param>
/// <param name="IsLast">Whether its trip ends on the segment it is on.</param>
public readonly record struct AgentRoadPlace(RoadLeg On, double Distance, RoadLeg? Next, bool IsLast)
{
    /// <summary>The segment it came by, or null if it set off on the one it is on or that has been removed.</summary>
    public RoadLeg? Previous { get; init; }

    /// <summary>The lane it was in on <see cref="Previous"/>.</summary>
    public int PreviousLane { get; init; }
}

// Where agents are, for showing them. Routes are only repaired on the next step, so until then one can name a road
// that has since been split or removed. Nothing here changes anything.
public sealed partial class AgentTechnique
{
    /// <summary>
    /// Where a travelling agent's route has it on the roads as they are now: on the pieces of any road that has been
    /// split since the route was found. Null if it has no route, or the road it was on has been removed.
    /// </summary>
    public static AgentRoadPlace? PlaceOnRoads(RoadNetwork roads, Agent agent)
    {
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(agent);

        if (agent is not { State: AgentState.Travelling, Route: { } route } || agent.StepIndex >= route.Steps.Count)
        {
            return null;
        }

        int index = agent.StepIndex;
        List<(SegmentId Id, double Length)> pieces = PiecesAlong(roads, route.Steps[index]);
        double distance = Math.Min(agent.DistanceOnStep, route.Steps[index].Length);
        double? end = agent.EndsShort(index) ? agent.EndOf(index) : null;
        int on = 0;
        while (on < pieces.Count - 1 && distance > pieces[on].Length)
        {
            distance -= pieces[on].Length;
            end -= pieces[on].Length;
            on++;
        }

        if (on >= pieces.Count || !roads.ContainsSegment(pieces[on].Id))
        {
            return null;
        }

        bool forward = route.Steps[index].Forward;
        var here = new RoadLeg(pieces[on].Id, forward, pieces[on].Length, end <= pieces[on].Length ? end : null);
        bool endsHere = here.EndDistance is not null || (on == pieces.Count - 1 && index == route.Steps.Count - 1);
        RoadLeg? next = null;
        if (!endsHere)
        {
            if (on + 1 < pieces.Count)
            {
                next = Leg(pieces[on + 1], forward, end - pieces[on].Length);
            }
            else if (PiecesAlong(roads, route.Steps[index + 1]) is [var first, ..])
            {
                next = Leg(first, route.Steps[index + 1].Forward, agent.EndsShort(index + 1) ? agent.EndOf(index + 1) : null);
            }
        }

        RoadLeg? previous = null;
        int previousLane = agent.Lane;
        if (on > 0)
        {
            previous = Leg(pieces[on - 1], forward, null);
        }
        else if (agent.CameBy is var (came, lane) && came.To == route.Steps[index].From
            && PiecesAlong(roads, came) is [.., var last])
        {
            previous = Leg(last, came.Forward, null);
            previousLane = lane;
        }

        return new AgentRoadPlace(here, Math.Min(distance, here.Length), next, endsHere)
        {
            Previous = previous,
            PreviousLane = previousLane,
        };

        RoadLeg? Leg((SegmentId Id, double Length) piece, bool way, double? endsAt) =>
            roads.ContainsSegment(piece.Id)
                ? new RoadLeg(piece.Id, way, piece.Length, endsAt <= piece.Length ? endsAt : null)
                : null;
    }

    // The segments a step is now made of, in the order travelled: itself, or what it was split into.
    private static List<(SegmentId Id, double Length)> PiecesAlong(RoadNetwork roads, RouteStep step)
    {
        if (roads.ContainsSegment(step.Segment))
        {
            return [(step.Segment, step.Length)];
        }

        List<(SegmentId, double)> pieces = [.. (roads.PiecesOf(step.Segment) ?? []).Select(piece => (piece.Id, piece.Length))];
        if (!step.Forward)
        {
            pieces.Reverse();
        }

        return pieces;
    }
}
