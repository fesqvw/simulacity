using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Simulator;

// Stops and lines (decision 0050).
public static partial class SnapshotBuilder
{
    // How many colours lines are told apart by.
    private const int LineColours = 6;

    // How far outside the road's edge a stop stands.
    private const double StopAside = 2.5;

    private static int LanesAlong(RoadNetwork roads, SegmentId segment, bool forward) =>
        forward ? roads.GetSegment(segment).LanesForward : roads.GetSegment(segment).LanesBackward;

    // Where a bus waiting at a stop is: off the road, one lane past the kerb lane.
    private static RoadLocationSnapshot InLayBy(RoadNetwork roads, Stop stop) =>
        new(
            stop.At.Segment.Value,
            stop.Forward,
            stop.Forward ? stop.At.Offset : roads.LengthOf(stop.At.Segment) - stop.At.Offset)
        {
            Lane = LanesAlong(roads, stop.At.Segment, stop.Forward),
        };

    // The most of those waiting at a stop that are sent, to be drawn.
    private const int DrawnWaiting = 8;

    private static TransitSnapshot TransitOf(Simulation simulation)
    {
        World world = simulation.World;
        TransitSystem? running = simulation.Transit;
        return new(
            [.. world.Transit.Stops.Select(stop => (World.IsStation(stop.Mode) ? ToStation(world, stop) : ToStop(world.Roads, stop)) with { Waiting = running?.WaitingAt(stop.Id) ?? 0 })],
            [
                .. world.Transit.Lines.Select(line => ToLine(world.Transit, line) with
                {
                    Waiting = running?.WaitingFor(line.Id) ?? 0,
                    Carried = running?.CarriedOn(line.Id) ?? 0,
                    LeftBehind = running?.LeftBehindOn(line.Id) ?? 0,
                }),
            ]);
    }

    // The agents to send: not those riding, who are counted in their vehicle's load, and only the head of a long queue.
    private static IEnumerable<Agent> Drawn(Simulation simulation)
    {
        var waiting = new Dictionary<StopId, int>();
        foreach (Agent agent in simulation.Agents.OrderBy(agent => agent.Id.Value))
        {
            if (agent.RidingIn is not null)
            {
                continue;
            }

            if (agent.WaitingAt is { } stop)
            {
                int before = waiting.GetValueOrDefault(stop);
                waiting[stop] = before + 1;
                if (before >= DrawnWaiting)
                {
                    continue;
                }
            }

            yield return agent;
        }
    }

    private static StopSnapshot ToStop(RoadNetwork roads, Stop stop)
    {
        RoadSegment segment = roads.GetSegment(stop.At.Segment);
        PolylineSample there = Polyline.SampleAt(roads.PolylineOf(stop.At.Segment), stop.At.Offset);
        double heading = there.Heading + (stop.Forward ? 0 : Math.PI);
        heading = Math.Atan2(Math.Sin(heading), Math.Cos(heading));
        double aside = ((stop.Forward ? segment.LanesForward : segment.LanesBackward) * RoadSegment.LaneWidth) + StopAside;
        Point3 at = there.Position;
        return new StopSnapshot(
            stop.Id.Value,
            stop.Name,
            new Position(at.X + (Math.Sin(heading) * aside), at.Y - (Math.Cos(heading) * aside), at.Z),
            heading)
        {
            Mode = ToMode(stop.Mode),
        };
    }

    private static StopSnapshot ToStation(World world, Stop stop)
    {
        double heading = Polyline.SampleAt(world.Roads.PolylineOf(stop.At.Segment), stop.At.Offset).Heading
            + (stop.Forward ? 0 : Math.PI);
        return new StopSnapshot(
            stop.Id.Value, stop.Name, ToPosition(world.PlatformOf(stop)),
            Math.Atan2(Math.Sin(heading), Math.Cos(heading)))
        {
            Mode = ToMode(stop.Mode),
            Length = World.PlatformLength(stop.Mode),
            Entrance = world.EntranceOf(stop) is { } way ? ToPosition(way.PositionIn(world.Roads)) : null,
        };
    }

    private static TransitModeSnapshot ToMode(TransitMode mode) => mode switch
    {
        TransitMode.Tram => TransitModeSnapshot.Tram,
        TransitMode.Train => TransitModeSnapshot.Train,
        TransitMode.Metro => TransitModeSnapshot.Metro,
        _ => TransitModeSnapshot.Bus,
    };

    private static LineSnapshot ToLine(TransitRegistry transit, Line line)
    {
        LineCheck check = transit.Check(line);
        return new LineSnapshot(
            line.Id.Value,
            line.Name,
            (line.Id.Value - 1) % LineColours,
            // A line can outlive its stops, suspended: those gone aren't named.
            [.. line.Patterns.Select(pattern => (IReadOnlyList<int>)[.. pattern.Where(id => transit.Find(id) is not null).Select(id => id.Value)])],
            [.. check.Legs.Select(legs => (IReadOnlyList<int>)[.. Segments(legs)])])
        {
            Suspended = check.Suspended,
            Mode = ToMode(line.Mode),
        };

        // The segments of the legs end to end, naming once one that a leg ends on and the next starts on.
        static List<int> Segments(IReadOnlyList<LineLeg> legs)
        {
            var segments = new List<int>();
            foreach (int id in legs.SelectMany(leg => leg.Route.Steps).Select(step => step.Segment.Value))
            {
                if (segments.Count == 0 || segments[^1] != id)
                {
                    segments.Add(id);
                }
            }

            return segments;
        }
    }
}
