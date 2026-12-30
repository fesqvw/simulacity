using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// How a level crossing is drawn (decision 0065): a deck over the tracks with the rails set in it, and on each
/// approach a post with a barrier across the road and two red lamps.
/// </summary>
public static class LevelCrossingShapes
{
    private const double DeckHalfAcross = 3.4;
    private const double PostHeight = 3;
    private const double PostBeyondKerb = 0.4;
    private const double ArmHeight = 1.1;
    private const double ArmPiece = 1;

    /// <summary>
    /// The deck over the tracks. Where trams use the road, <paramref name="tramTrack"/>, their rails are laid over it.
    /// </summary>
    public static void AddDeck(
        MeshData mesh, MapFrame frame, TerrainSurface surface, LevelCrossingSnapshot crossing, bool tramTrack = false)
    {
        ArgumentNullException.ThrowIfNull(crossing);

        double angle = crossing.RailHeading - crossing.RoadHeading;
        double sine = Math.Max(Math.Abs(Math.Sin(angle)), 0.5);
        double along = crossing.RoadHalfWidth / sine, across = DeckHalfAcross / sine;

        // Sides along the railway and along the road.
        Quad(-along, along, -across, across, RoadDimensions.MarkingLift + 0.03, RoadColours.TrackSlab);
        double middle = RoadDimensions.LaneCentre(0);
        foreach (double track in (double[])[-middle, middle])
        {
            foreach (double rail in (double[])[track - RoadDimensions.HalfGauge, track + RoadDimensions.HalfGauge])
            {
                // Aside of the middle of the railway is along the road, scaled by the slant.
                double at = rail / sine, half = RoadDimensions.TramRailWidth / 2 / sine;
                Quad(-along, along, at - half, at + half, RoadDimensions.MarkingLift + 0.045, RoadColours.TramRail);
            }
        }

        if (tramTrack)
        {
            // Along the road from one edge of the deck to the other, over the railway's rails.
            double reach = (across + (along * Math.Abs(Math.Cos(angle))));
            foreach (double track in (double[])[-middle, middle])
            {
                foreach (double rail in (double[])[track - RoadDimensions.HalfGauge, track + RoadDimensions.HalfGauge])
                {
                    Along(-reach, reach, rail, RoadDimensions.TramRailWidth / 2, RoadDimensions.MarkingLift + 0.06);
                }
            }
        }

        // A strip along the road, some metres left of its middle.
        void Along(double from, double to, double left, double half, double lift)
        {
            double x = Math.Cos(crossing.RoadHeading), y = Math.Sin(crossing.RoadHeading);
            Position At(double road, double aside) => new(
                crossing.Position.X + (x * road) - (y * aside), crossing.Position.Y + (y * road) + (x * aside),
                crossing.Position.Z);
            Draping.AddQuad(
                mesh, frame, surface, At(from, left - half), At(to, left - half), At(to, left + half),
                At(from, left + half), lift, RoadColours.TramRail);
        }

        void Quad(double railFrom, double railTo, double roadFrom, double roadTo, double lift, System.Numerics.Vector4 colour)
        {
            Position At(double rail, double road) => new(
                crossing.Position.X + (Math.Cos(crossing.RailHeading) * rail) + (Math.Cos(crossing.RoadHeading) * road),
                crossing.Position.Y + (Math.Sin(crossing.RailHeading) * rail) + (Math.Sin(crossing.RoadHeading) * road),
                crossing.Position.Z);

            // Anticlockwise seen from above, whichever way the two cross.
            Position a = At(railFrom, roadFrom), b = At(railTo, roadFrom), c = At(railTo, roadTo), d = At(railFrom, roadTo);
            if (((b.X - a.X) * (d.Y - a.Y)) - ((b.Y - a.Y) * (d.X - a.X)) < 0)
            {
                (b, d) = (d, b);
            }

            Draping.AddQuad(mesh, frame, surface, a, b, c, d, lift, colour);
        }
    }

    /// <summary>
    /// The feet of the two posts, each on the right of those coming up to the crossing, with the direction its arm
    /// reaches across the road.
    /// </summary>
    public static IReadOnlyList<(Position Foot, double Arm)> Posts(LevelCrossingSnapshot crossing, TerrainSurface surface)
    {
        ArgumentNullException.ThrowIfNull(crossing);
        ArgumentNullException.ThrowIfNull(surface);

        (Position, double) Post(int way)
        {
            double heading = crossing.RoadHeading + (way > 0 ? 0 : Math.PI);
            double side = crossing.RoadHalfWidth + PostBeyondKerb;
            var foot = new Position(
                crossing.Position.X - (Math.Cos(heading) * crossing.RoadReach) + (Math.Sin(heading) * side),
                crossing.Position.Y - (Math.Sin(heading) * crossing.RoadReach) - (Math.Cos(heading) * side),
                crossing.Position.Z);
            return (foot with { Z = Draping.HeightAt(surface, foot) }, heading + (Math.PI / 2));
        }

        return [Post(1), Post(-1)];
    }

    /// <summary>
    /// A post and its arm, red and white, raised by <paramref name="raised"/>: 1 is upright and 0 across the road.
    /// </summary>
    public static void AddBarrier(MeshData mesh, MapFrame frame, Position foot, double arm, double length, double raised)
    {
        Solids.AddBox(mesh, frame, foot with { Z = foot.Z - 0.3 }, arm, 0.22, 0.22, PostHeight + 0.3, RoadColours.Rail);
        double tilt = Math.Clamp(raised, 0, 1) * Math.PI * 0.47;
        var pivot = foot with { Z = foot.Z + ArmHeight };
        Position At(double distance) => new(
            pivot.X + (Math.Cos(arm) * Math.Cos(tilt) * distance),
            pivot.Y + (Math.Sin(arm) * Math.Cos(tilt) * distance),
            pivot.Z + (Math.Sin(tilt) * distance));
        int pieces = (int)Math.Ceiling(length / ArmPiece);
        for (int i = 0; i < pieces; i++)
        {
            Solids.AddBeam(
                mesh, frame, At(length * i / pieces), At(length * (i + 1) / pieces), 0.18, 0.18,
                i % 2 == 0 ? RoadColours.Red : RoadColours.Marking);
        }
    }

    /// <summary>How long the arm of a barrier is: across the whole road and its pavements.</summary>
    public static double ArmLength(LevelCrossingSnapshot crossing)
    {
        ArgumentNullException.ThrowIfNull(crossing);
        return (2 * crossing.RoadHalfWidth) + PostBeyondKerb;
    }

    /// <summary>Where the two lamps of a post are.</summary>
    public static (Position First, Position Second) Lamps(Position foot, double arm) =>
    (
        new Position(foot.X - (Math.Cos(arm) * 0.3), foot.Y - (Math.Sin(arm) * 0.3), foot.Z + PostHeight - 0.2),
        new Position(foot.X + (Math.Cos(arm) * 0.3), foot.Y + (Math.Sin(arm) * 0.3), foot.Z + PostHeight - 0.2)
    );
}
