namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The sizes roads are drawn at, in metres. A road is as wide as its lanes (decision 0037): traffic keeps to the
/// right, and lane 0 is the leftmost of its direction, next to the road's middle line.
/// </summary>
public static class RoadDimensions
{
    public const double LaneWidth = 3.25;

    /// <summary>How far right of a road's centre line, seen along the way it is going, traffic drives.</summary>
    public const double LaneCentreOffset = LaneWidth / 2;

    /// <summary>
    /// How far right of a road's middle line, seen along the way it is going, the middle of a lane is.
    /// </summary>
    public static double LaneCentre(int lane) => LaneWidth * (lane + 0.5);

    /// <summary>
    /// The width of the asphalt on one side of the middle line, for a direction with this many lanes. The closed
    /// side of a one-way road, with none, is only the strip beside the line.
    /// </summary>
    public static double HalfWidthFor(int lanes) => (Math.Max(lanes, 0) * LaneWidth) + ShoulderWidth;

    /// <summary>The width of one side of the road, its kerb included.</summary>
    public static double OuterHalfWidthFor(int lanes) => HalfWidthFor(lanes) + KerbWidth;

    /// <summary>A strip of asphalt outside each lane.</summary>
    public const double ShoulderWidth = 0.5;

    /// <summary>Half the width of the asphalt of a road with one lane each way.</summary>
    public const double HalfWidth = LaneWidth + ShoulderWidth;

    public const double KerbWidth = 0.45;

    /// <summary>The width of a pavement, outside the kerb, and of a footpath.</summary>
    public const double PavementWidth = 2;

    /// <summary>A footpath is drawn a little lower than the pavements it runs into.</summary>
    public const double FootpathLift = KerbLift - 0.015;

    /// <summary>Half the width of a whole road with one lane each way, kerbs included.</summary>
    public const double OuterHalfWidth = HalfWidth + KerbWidth;

    /// <summary>How far the asphalt is drawn above the ground, or above the road's own height if that is more.</summary>
    public const double SurfaceLift = 0.1;

    public const double MarkingLift = SurfaceLift + 0.035;

    public const double KerbLift = SurfaceLift + 0.06;

    /// <summary>
    /// How far from a junction's node vehicles stop, as the simulation has it, unless a road segment's snapshot
    /// says farther (<see cref="Contracts.RoadSegmentSnapshot.StopAtStart"/>).
    /// </summary>
    public const double StopDistance = 4;

    /// <summary>Half the distance between a track's two rails, and how wide a rail is drawn.</summary>
    public const double HalfGauge = 0.72;

    public const double TramRailWidth = 0.14;

    public const double DeckThickness = 0.9;

    public const double RailingHeight = 1.1;
}
