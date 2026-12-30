using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

/// <summary>
/// A place where a road or footpath crosses a railway at the same height (decision 0065). It is worked out from the
/// geometry and never stored, and neither segment is split: the road has no node there.
/// </summary>
/// <param name="Road">The road or footpath.</param>
/// <param name="RoadAlong">How far along it the middle of the track is, in metres.</param>
/// <param name="Rail">The railway.</param>
/// <param name="RailAlong">How far along the railway the middle of the road is.</param>
/// <param name="Position">Where their middle lines meet.</param>
/// <param name="RoadReach">How far along the road from the middle the tracks reach, either way.</param>
/// <param name="RailReach">How far along the railway from the middle the road reaches, either way.</param>
/// <param name="RoadHalfWidth">Half the width of the road with its pavements.</param>
public sealed record LevelCrossing(
    SegmentId Road, double RoadAlong, SegmentId Rail, double RailAlong, Point3 Position,
    double RoadReach, double RailReach, double RoadHalfWidth, double RoadHeading, double RailHeading)
{
    /// <summary>Half the width of both tracks, with the trains on them.</summary>
    public const double TrackHalfWidth = 4;

    /// <summary>The road each side of a crossing that has no end of the road: room to stand clear before what follows.</summary>
    public const double RoadClearance = 40;

    /// <summary>
    /// The same for track that trams use: a tram is 30 m long, and has to stand clear of the tracks and short of the
    /// stop line of what follows (decision 0073).
    /// </summary>
    public const double TramClearance = 70;

    /// <summary>The sharpest a road may cross a railway, as the angle between them.</summary>
    public const double LeastAngle = Math.PI / 6;

    /// <summary>How far short of the tracks a vehicle or a person waits.</summary>
    public const double StopShort = 1;
}

/// <summary>
/// A stretch of a road that tracks cross, with one set of barriers at each end: crossings too close together to stand
/// between share it (decision 0065).
/// </summary>
internal sealed record TrackZone(SegmentId Road, double From, double To, IReadOnlyList<LevelCrossing> Crossings)
{
    public (SegmentId, int) Key => (Road, (int)Math.Round(From));
}
