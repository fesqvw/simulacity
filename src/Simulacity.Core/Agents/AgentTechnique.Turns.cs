using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// The shorter way a vehicle goes round a right turn (decision 0048). Distances are measured along the middle of the
// road, but a vehicle is in its lane beside it, so two that are far enough apart along the road can be on top of
// each other with one before the turn and one past it. The one behind keeps that much farther back.
public sealed partial class AgentTechnique
{
    /// <summary>
    /// A shortcut no longer than this, in metres, is left to the gap between vehicles: on roads with one lane each
    /// way, turning at right angles, it is 3.25 m, and nothing changes.
    /// </summary>
    private const double ShortcutLeft = 4;

    /// <summary>The sharpest right turn whose shortening is counted in full, in radians.</summary>
    private const double SharpestCut = 3 * Math.PI / 4;

    /// <summary>
    /// How much shorter than the middle of the road the way in the lanes is through a junction, in metres: that of
    /// a right turn between two straight lanes. 0 for anything else.
    /// </summary>
    private static double Shortcut(Junction junction, Movement movement)
    {
        if (movement.In is not { } from || movement.Out is not { } to || from == to
            || junction.TurnOf(from, to) != TurnArrows.Right)
        {
            return 0;
        }

        double angle = Math.Abs(Math.IEEERemainder(junction.BearingOf(to) - junction.BearingOf(from) - Math.PI, 2 * Math.PI));
        double offsets = RoadSegment.LaneWidth * (movement.InLane + movement.OutLane + 1);
        return offsets * Math.Tan(Math.Min(angle, SharpestCut) / 2);
    }

    private sealed partial class Traffic
    {
        /// <summary>
        /// How much farther back than usual to follow one that is beyond a junction: the shortcut there, less what
        /// is left to the gap. Nothing where a road is too short to spare the room.
        /// </summary>
        private double ExtraRoom(Junction junction, Movement movement) =>
            movement.In is { } from && movement.Out is { } to
            && Math.Min(roads.LengthOf(from.Segment), roads.LengthOf(to.Segment)) >= Junction.QueueRoom
                ? Math.Max(0, Shortcut(junction, movement) - ShortcutLeft)
                : 0;

        /// <summary>The same for the junction at the end of a step of a route.</summary>
        private double ExtraRoom(Agent agent, int i) =>
            i + 1 < agent.Route!.Steps.Count && JunctionAt(agent.Route.Steps[i].To) is { } junction
                ? ExtraRoom(junction, MovementAt(agent, i))
                : 0;

        /// <summary>The same for all the junctions between an agent and one farther along its route.</summary>
        private double ExtraRoomBehind(Agent agent, Agent ahead)
        {
            IReadOnlyList<RouteStep> steps = agent.Route!.Steps;
            WayKey way = WayKey.Of(ahead.Route!.Steps[ahead.StepIndex]);
            double extra = 0;
            for (int i = agent.StepIndex; i < steps.Count && WayKey.Of(steps[i]) != way; i++)
            {
                extra += ExtraRoom(agent, i);
            }

            return extra;
        }

        /// <summary>
        /// How far a vehicle may go so as to fall back, at its usual braking and no harder, to the room a turn
        /// asks for: the one ahead may only just have gone round it.
        /// </summary>
        private double DropBack(Agent agent, double room, Agent leader) =>
            Math.Max(FollowingSpeed(agent, room, leader), agent.Velocity - (options.Deceleration * deltaSeconds))
            * deltaSeconds;
    }
}
