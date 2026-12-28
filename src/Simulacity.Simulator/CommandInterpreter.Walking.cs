using Simulacity.Core.Roads;

namespace Simulacity.Simulator;

// Commands for walking: pavements and footpaths (decision 0049).
public sealed partial class CommandInterpreter
{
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
        World.Roads.GetSegment(id).Kind == RoadKind.Footpath
            ? Fail($"{id} is a footpath, which has no lanes, limit or pavements to set.")
            : null;
}
