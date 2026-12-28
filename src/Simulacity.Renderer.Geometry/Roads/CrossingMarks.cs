using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A place where people cross a road, ready to be drawn.</summary>
/// <param name="Segment">The road crossed.</param>
/// <param name="AtStart">Whether it is at the segment's start node.</param>
/// <param name="Kind">How it is run, which decides how it is marked.</param>
/// <param name="Centre">The middle of the crossing, on the road's middle line.</param>
/// <param name="Heading">The direction of the road, away from the node.</param>
/// <param name="LeftWidth">The width of the asphalt left of the middle line, looking that way.</param>
/// <param name="RightWidth">The width right of it.</param>
public sealed record CrossingPlacement(
    int Segment, bool AtStart, CrossingKindSnapshot Kind, Position Centre, double Heading, double LeftWidth, double RightWidth);

/// <summary>
/// How crossings are marked (decision 0049): zebra stripes where vehicles stop for anyone who steps on, and two
/// dashed lines with walk lights beside them where people have a light.
/// </summary>
public static class CrossingMarks
{
    /// <summary>Half the depth of a crossing along the road, in metres.</summary>
    public const double HalfDepth = 1.5;

    private const double StripeWidth = 0.5;
    private const double StripeGap = 0.5;
    private const double LineWidth = 0.25;
    private const double Dash = 0.5;
    private const double DashGap = 0.4;
    private const double PostBeyondKerb = 0.35;

    /// <summary>Where each crossing that isn't in a tunnel lies.</summary>
    public static IReadOnlyList<CrossingPlacement> Place(RoadLayout layout, RoadsSnapshot roads)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(roads);

        var junctions = layout.Junctions.ToDictionary(junction => junction.Node);
        var result = new List<CrossingPlacement>();
        foreach (RoadNodeSnapshot node in roads.Nodes)
        {
            if (node.Crossings is null || !junctions.TryGetValue(node.Id, out RoadJunction? junction))
            {
                continue;
            }

            foreach (CrossingSnapshot crossing in node.Crossings)
            {
                RoadArm? arm = junction.Arms.FirstOrDefault(a => a.Segment == crossing.Segment && a.AtStart == crossing.AtStart);
                if (arm is null || arm.Level == RoadLevelKind.Tunnel)
                {
                    continue;
                }

                PathSample at = arm.Outward.At(crossing.Distance);
                double left = arm.LeftWidth, right = arm.RightWidth;

                // One at the node itself goes over whichever road there is wider.
                if (crossing.Distance <= 0)
                {
                    left = right = junction.Arms.Max(a => Math.Max(a.LeftWidth, a.RightWidth));
                }

                result.Add(new CrossingPlacement(
                    crossing.Segment, crossing.AtStart, crossing.Kind, at.Position, at.Heading, left, right));
            }
        }

        return result;
    }

    /// <summary>The feet of the two posts of a crossing's walk lights, one past each kerb.</summary>
    public static IReadOnlyList<Position> Posts(CrossingPlacement crossing, TerrainSurface surface)
    {
        ArgumentNullException.ThrowIfNull(crossing);
        ArgumentNullException.ThrowIfNull(surface);

        Position Foot(double along, double left)
        {
            Position p = Point(crossing, along, left);
            return p with { Z = Draping.HeightAt(surface, p) };
        }

        return
        [
            Foot(HalfDepth, crossing.LeftWidth + RoadDimensions.KerbWidth + PostBeyondKerb),
            Foot(-HalfDepth, -(crossing.RightWidth + RoadDimensions.KerbWidth + PostBeyondKerb)),
        ];
    }

    /// <summary>Adds a crossing's markings to a mesh, draped on the road.</summary>
    public static void Add(MeshData mesh, MapFrame frame, TerrainSurface surface, CrossingPlacement crossing)
    {
        ArgumentNullException.ThrowIfNull(crossing);

        double from = -crossing.RightWidth, to = crossing.LeftWidth;
        if (crossing.Kind == CrossingKindSnapshot.Zebra)
        {
            // Stripes along the road, side by side from kerb to kerb, centred so both ends are alike.
            int count = Math.Max(1, (int)Math.Floor((to - from + StripeGap) / (StripeWidth + StripeGap)));
            double start = from + ((to - from - (count * (StripeWidth + StripeGap)) + StripeGap) / 2);
            for (int i = 0; i < count; i++)
            {
                double left = start + (i * (StripeWidth + StripeGap));
                Quad(-HalfDepth, HalfDepth, left, left + StripeWidth);
            }

            return;
        }

        foreach (double edge in (ReadOnlySpan<double>)[-HalfDepth, HalfDepth - LineWidth])
        {
            for (double left = from; left < to - 0.1; left += Dash + DashGap)
            {
                Quad(edge, edge + LineWidth, left, Math.Min(left + Dash, to));
            }
        }

        void Quad(double near, double far, double right, double left) =>
            Draping.AddQuad(
                mesh, frame, surface, Point(crossing, near, right), Point(crossing, far, right),
                Point(crossing, far, left), Point(crossing, near, left), RoadDimensions.MarkingLift + 0.005,
                RoadColours.Marking);
    }

    private static Position Point(CrossingPlacement crossing, double along, double left)
    {
        double x = Math.Cos(crossing.Heading), y = Math.Sin(crossing.Heading);
        return new Position(
            crossing.Centre.X + (x * along) - (y * left), crossing.Centre.Y + (y * along) + (x * left), crossing.Centre.Z);
    }
}
