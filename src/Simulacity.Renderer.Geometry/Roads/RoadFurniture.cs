using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Where the traffic light of one road into a junction stands.</summary>
/// <param name="Segment">The road the light is for.</param>
/// <param name="AtStart">Whether the junction is at the segment's start node.</param>
/// <param name="Foot">The foot of the pole, beside the road on the right of the traffic coming in.</param>
/// <param name="Facing">The heading the lamps look along: towards the traffic coming in.</param>
/// <param name="Lanes">The lanes coming in, lane 0 (the leftmost) first.</param>
public sealed record SignalPlacement(
    int Segment, bool AtStart, Position Foot, double Facing, IReadOnlyList<SignalLane> Lanes);

/// <summary>One lane's part of a traffic light.</summary>
/// <param name="Head">
/// Where the lamps are, in plan, at the pole's foot's height: at the pole for a road with one lane, else over the
/// middle of the lane.
/// </param>
/// <param name="StopLine">The corners of the line across the lane, counter-clockwise, before draping.</param>
public sealed record SignalLane(Position Head, IReadOnlyList<Position> StopLine);

/// <summary>A speed limit sign.</summary>
/// <param name="Foot">The foot of its post, beside the road.</param>
/// <param name="KilometresPerHour">The limit.</param>
public readonly record struct SpeedSign(Position Foot, int KilometresPerHour);

public static class RoadFurniture
{
    private const double StopLineDepth = 0.5;
    private const double SignSpacing = 300;

    /// <summary>Whether a lane's light is green; a sender that predates lanes has one light for them all.</summary>
    public static bool IsGreen(SignalArmSnapshot light, int lane)
    {
        ArgumentNullException.ThrowIfNull(light);
        return lane >= 0 && lane < light.LaneGreens.Count ? light.LaneGreens[lane] : light.IsGreen;
    }

    /// <summary>A light for each road into each signalled junction that isn't in a tunnel.</summary>
    public static IReadOnlyList<SignalPlacement> Signals(RoadLayout layout, RoadsSnapshot roads, TerrainSurface surface)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(surface);

        var signalled = roads.Nodes
            .SelectMany(node => node.Signals ?? [])
            .Select(light => (light.Segment, light.AtStart))
            .ToHashSet();

        var result = new List<SignalPlacement>();
        foreach (RoadArm arm in layout.Junctions.SelectMany(j => j.Arms))
        {
            if (!signalled.Contains((arm.Segment, arm.AtStart)) || arm.Level == RoadLevelKind.Tunnel)
            {
                continue;
            }

            double stop = Math.Min(Math.Max(arm.Setback, RoadDimensions.StopDistance), arm.Outward.Length);
            IReadOnlyList<Position> bar = arm.Outward.Slice(stop, stop + StopLineDepth);

            // Left of the way out is right of the traffic coming in.
            Position pole = Ribbons.Offset(bar, arm.LeftWidth + RoadDimensions.KerbWidth + 0.3)[0];
            pole = pole with { Z = Draping.HeightAt(surface, pole) };
            var lanes = new SignalLane[arm.LanesIn];
            for (int lane = 0; lane < lanes.Length; lane++)
            {
                double inner = (lane * RoadDimensions.LaneWidth) + (lane == 0 ? 0.15 : 0.1);
                double outer = ((lane + 1) * RoadDimensions.LaneWidth) - (lane == lanes.Length - 1 ? 0 : 0.1);
                IReadOnlyList<Position> near = Ribbons.Offset(bar, inner);
                IReadOnlyList<Position> far = Ribbons.Offset(bar, outer);
                Position head = lanes.Length == 1
                    ? pole
                    : Ribbons.Offset(bar, RoadDimensions.LaneCentre(lane))[0] with { Z = pole.Z };
                lanes[lane] = new SignalLane(head, [near[0], near[^1], far[^1], far[0]]);
            }

            result.Add(new SignalPlacement(arm.Segment, arm.AtStart, pole, arm.Outward.At(stop).Heading, lanes));
        }

        return result;
    }

    /// <summary>A sign about every 300 m along each road with a limit, and at least one on each.</summary>
    public static IReadOnlyList<SpeedSign> SpeedSigns(RoadLayout layout, TerrainSurface surface)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(surface);

        var result = new List<SpeedSign>();
        foreach (RoadSegmentSnapshot segment in layout.Segments)
        {
            if (segment.SpeedLimit is not { } limit || !layout.Paths.TryGetValue(segment.Id, out PolylinePath? path))
            {
                continue;
            }

            int count = Math.Max(1, (int)Math.Round(path.Length / SignSpacing));
            for (int i = 0; i < count; i++)
            {
                double at = path.Length * (i + 0.5) / count;
                Position foot = Ribbons.Offset(path.Slice(at, at + 0.5), -(RoadDimensions.OuterHalfWidthFor(segment.LanesForward) + 0.5))[0];
                result.Add(new SpeedSign(
                    foot with { Z = Draping.HeightAt(surface, foot) }, (int)Math.Round(limit * 3.6)));
            }
        }

        return result;
    }
}
