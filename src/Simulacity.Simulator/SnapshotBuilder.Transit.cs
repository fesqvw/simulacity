using Simulacity.Contracts;
using Simulacity.Core;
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

    private static TransitSnapshot TransitOf(World world) =>
        new(
            [.. world.Transit.Stops.Select(stop => ToStop(world.Roads, stop))],
            [.. world.Transit.Lines.Select(line => ToLine(world.Transit, line))]);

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
            heading);
    }

    private static LineSnapshot ToLine(TransitRegistry transit, Line line)
    {
        LineCheck check = transit.Check(line);
        return new LineSnapshot(
            line.Id.Value,
            line.Name,
            (line.Id.Value - 1) % LineColours,
            [.. line.Patterns.Select(pattern => (IReadOnlyList<int>)[.. pattern.Select(id => id.Value)])],
            [.. check.Legs.Select(legs => (IReadOnlyList<int>)[.. Segments(legs)])])
        {
            Suspended = check.Suspended,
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
