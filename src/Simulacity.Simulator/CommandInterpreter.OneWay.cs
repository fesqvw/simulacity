using System.Globalization;
using System.Text;
using Simulacity.Core.Roads;

namespace Simulacity.Simulator;

// One-way roads (decision 0067).
public sealed partial class CommandInterpreter
{
    private Outcome SetOneWay(string[] arguments)
    {
        const string usage = "Usage: oneway <segment> [reverse|off], or oneway <from node> <to node> [off], such as "
            + "oneway s3, oneway s3 reverse or oneway 100,0 200,0.";
        SegmentId id;
        bool forward = true, off = false;
        if (arguments.Length is >= 1 and <= 2 && TryParseId(arguments[0], 's', out int value))
        {
            id = new SegmentId(value);
            if (!World.Roads.ContainsSegment(id))
            {
                return Fail($"There is no road {id}. Type 'roads' to list them.");
            }

            if (arguments.Length == 2)
            {
                off = arguments[1].Equals("off", StringComparison.OrdinalIgnoreCase);
                if (!off && !arguments[1].Equals("reverse", StringComparison.OrdinalIgnoreCase))
                {
                    return Fail(usage);
                }

                forward = off;
            }
        }
        else if (arguments.Length is 2 or 3 && (arguments.Length == 2 || (off = arguments[2].Equals("off", StringComparison.OrdinalIgnoreCase))))
        {
            NodeId to = default;
            if ((FindNode(arguments[0], out NodeId from) ?? FindNode(arguments[1], out to)) is { } failure)
            {
                return failure;
            }

            if (RoadBetween(from, to, out id) is { } none)
            {
                return none;
            }

            forward = World.Roads.GetSegment(id).Start == from;
        }
        else
        {
            return Fail(usage);
        }

        if (RefuseFootpath(id) is { } refusal)
        {
            return refusal;
        }

        RoadSegment segment = World.Roads.GetSegment(id);
        if (segment.Kind == RoadKind.Tramway)
        {
            return Fail($"{id} is a tramway, which has one track each way.");
        }

        // The way that stays open keeps its lanes; one that was closed gets those of the other.
        (int ahead, int back) = (segment.LanesForward, segment.LanesBackward);
        (ahead, back) = off ? (Math.Max(ahead, 1), Math.Max(back, 1))
            : forward ? (ahead > 0 ? ahead : back, 0)
            : (0, back > 0 ? back : ahead);
        NodeId start = forward ? segment.Start : segment.End, end = forward ? segment.End : segment.Start;
        string done = off ? $"Road {id} is two-way." : $"Road {id} is one-way from {start} to {end}.";
        if ((ahead, back) == (segment.LanesForward, segment.LanesBackward))
        {
            return Ok(done);
        }

        return Change<InvalidOperationException>(() =>
        {
            World.SetLanes(id, ahead, back);
            return done + DescribeCutOff();
        });
    }

    // The one road that runs from a node to another.
    private Outcome? RoadBetween(NodeId from, NodeId to, out SegmentId id)
    {
        id = default;
        SegmentId[] between = [.. World.Roads.SegmentsAt(to, Core.Roads.TravelModes.Car).Distinct().Where(candidate =>
        {
            RoadSegment road = World.Roads.GetSegment(candidate);
            return (road.Start == from && road.End == to) || (road.End == from && road.Start == to);
        })];
        if (between.Length != 1)
        {
            return Fail(between.Length == 0
                ? $"No road runs from {from} to {to}. Type 'roads' to list them."
                : $"More than one road runs from {from} to {to}. Name one by its number, such as {between[0]}.");
        }

        id = between[0];
        return null;
    }

    // A warning of the roads that one-way streets keep vehicles from getting to and back from, or nothing.
    private string DescribeCutOff()
    {
        SegmentId[] cut =
        [
            .. World.Roads.Segments.Where(road => road.Kind == RoadKind.Road && !World.Roads.LeadsBack(road.Id))
                .Select(road => road.Id).OrderBy(id => id.Value),
        ];
        if (cut.Length == 0)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Vehicles can't get both to and back from {cut.Length} road(s): ");
        text.AppendJoin(", ", cut.Take(10));
        return text.Append(cut.Length > 10 ? "…" : ".").ToString();
    }
}
