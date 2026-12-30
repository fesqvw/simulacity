using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Simulator;

// Commands for walking: pavements and footpaths (decision 0049).
public sealed partial class CommandInterpreter
{
    // How near a point must be to a road to name it, and how far a new crossing keeps from the road's ends.
    private const double CrossingReach = 5;
    private const double LeastFromEnd = 8;

    private Outcome SetCrossing(string[] arguments)
    {
        const string usage = "Usage: crossing <x,y>|<node> [zebra|signals|off], such as crossing 150,200 signals.";
        string kindText = arguments.Length == 2 ? arguments[1].ToLowerInvariant() : "zebra";
        if (arguments.Length is not (1 or 2) || kindText is not ("zebra" or "signals" or "off"))
        {
            return Fail(usage);
        }

        CrossingKind? kind = kindText switch { "zebra" => CrossingKind.Zebra, "signals" => CrossingKind.Signalled, _ => null };
        RoadNetwork roads = World.Roads;
        NodeId node;
        if (!arguments[0].Contains(',', StringComparison.Ordinal))
        {
            if (FindNode(arguments[0], out node) is { } failure)
            {
                return failure;
            }
        }
        else
        {
            if (!TryParsePoint(arguments[0], out Point3 point, out string? error))
            {
                return Fail(error);
            }

            if (roads.TryFindNode(point, out RoadNode? existing))
            {
                node = existing.Id;
            }
            else
            {
                if (!roads.TryFindRoadNear(point, CrossingReach, out RoadSegment? found, out double along))
                {
                    return Fail($"There is no road at {FormatPoint(point)}.");
                }

                if (kind is null)
                {
                    return Fail($"There is no crossing at {FormatPoint(point)}. Type 'roads' to list them.");
                }

                double length = roads.LengthOf(found.Id);
                if (along < LeastFromEnd || along > length - LeastFromEnd)
                {
                    NodeId end = along < length / 2 ? found.Start : found.End;
                    return Fail($"That is within {Format(LeastFromEnd)} m of node {end}: name the node, or a point further from it.");
                }

                // Each half must still have the room a level crossing needs of its road (decisions 0065 and 0073).
                double clear = found.CarriesTrams ? LevelCrossing.TramClearance : LevelCrossing.RoadClearance;
                if (roads.LevelCrossings.Any(level => level.Road == found.Id && Math.Abs(level.RoadAlong - along) < clear))
                {
                    return Fail($"That is within {Format(clear)} m of a level crossing: give a point further from it.");
                }

                RoadNode added = roads.SplitAt(found.Id, point);
                roads.SetCrossing(added.Id, new Crossing(kind.Value));
                return Ok(
                    $"Added a {Describe(kind.Value)} at node {added.Id}, {FormatPoint(added.Position)}, splitting road {found.Id}.",
                    changed: true);
            }
        }

        if (kind is not null && roads.SegmentsAt(node).Any(id => roads.GetSegment(id).Kind == RoadKind.Rail))
        {
            return Fail($"Node {node} is on a railway, which can't be crossed on the level.");
        }

        if (kind is not { } wanted)
        {
            if (roads.CrossingAt(node) is null)
            {
                return Ok($"Node {node} has no marked crossing.");
            }

            roads.SetCrossing(node, null);
            return Ok($"Took the marked crossing off node {node}.", changed: true);
        }

        int arms = roads.SegmentsAt(node).Count(id => roads.GetSegment(id).Kind != RoadKind.Footpath);
        if (arms < 2)
        {
            return Fail($"Node {node} has no road to cross from one side to the other: a crossing needs a road that carries on there.");
        }

        if (arms >= Junction.MinArms)
        {
            return Fail($"Node {node} is a junction, which has crossings already. 'signals {node}' gives it walk lights.");
        }

        if (roads.CrossingAt(node)?.Kind == wanted)
        {
            return Ok($"Node {node} already has a {Describe(wanted)}.");
        }

        roads.SetCrossing(node, new Crossing(wanted));
        return Ok($"Put a {Describe(wanted)} on node {node}.", changed: true);
    }

    private static string Describe(CrossingKind kind) =>
        kind == CrossingKind.Zebra ? "zebra crossing" : "push-button crossing";

    private Outcome SetPavements(string[] arguments)
    {
        const string usage = "Usage: pavements <segment> <none|left|right|both>, such as pavements s3 left.";
        if (arguments.Length != 2 || !TryParseId(arguments[0], 's', out int value)
            || !TryParseName(arguments[1], out Pavements sides))
        {
            return Fail(usage);
        }

        var id = new SegmentId(value);
        if (!World.Roads.ContainsSegment(id))
        {
            return Fail($"There is no road {id}. Type 'roads' to list them.");
        }

        if (RefuseFootpath(id) is { } refusal)
        {
            return refusal;
        }

        string now = sides.ToString().ToLowerInvariant();
        if (World.Roads.GetSegment(id).Pavements == sides)
        {
            return Ok($"Road {id} already has pavements: {now}.");
        }

        World.Roads.SetPavements(id, sides);
        return Ok($"Set the pavements of road {id} to {now}.", changed: true);
    }

    private Outcome? RefuseFootpath(SegmentId id) =>
        World.Roads.GetSegment(id).Kind switch
        {
            RoadKind.Footpath => Fail($"{id} is a footpath, which has no lanes, limit or pavements to set."),
            RoadKind.Rail => Fail($"{id} is a railway, which has one track each way and no limit or pavements to set."),
            _ => null,
        };
}
