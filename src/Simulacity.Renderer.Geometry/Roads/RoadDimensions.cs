namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The sizes roads are drawn at, in metres. The snapshot has no road widths, so every road has two lanes, one
/// each way, and traffic keeps to the right.
/// </summary>
public static class RoadDimensions
{
    public const double LaneWidth = 3.25;

    /// <summary>How far right of a road's centre line, seen along the way it is going, traffic drives.</summary>
    public const double LaneCentreOffset = LaneWidth / 2;

    /// <summary>A strip of asphalt outside each lane.</summary>
    public const double ShoulderWidth = 0.5;

    /// <summary>Half the width of the asphalt.</summary>
    public const double HalfWidth = LaneWidth + ShoulderWidth;

    public const double KerbWidth = 0.45;

    /// <summary>Half the width of the whole road, kerbs included.</summary>
    public const double OuterHalfWidth = HalfWidth + KerbWidth;

    /// <summary>How far the asphalt is drawn above the ground, or above the road's own height if that is more.</summary>
    public const double SurfaceLift = 0.1;

    public const double MarkingLift = SurfaceLift + 0.035;

    public const double KerbLift = SurfaceLift + 0.06;

    /// <summary>How far from a junction's node vehicles stop, as the simulation has it.</summary>
    public const double StopDistance = 4;

    public const double DeckThickness = 0.9;

    public const double RailingHeight = 1.1;

    public const double PortalClearance = 4.5;
}
