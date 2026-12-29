namespace Simulacity.Import.Osm;

/// <summary>
/// Turns degrees into metres east and north of a box's south-west corner: equirectangular about the box's middle
/// latitude, with the radii of the WGS84 ellipsoid there. Lengths are right to well under 1% over a city.
/// </summary>
public readonly struct Projection
{
    private const double SemiMajorAxis = 6378137;
    private const double EccentricitySquared = 0.00669437999014;

    /// <summary>A projection for a box.</summary>
    public Projection(GeoBox box)
    {
        Box = box;
        double middle = (box.South + box.North) / 2 * Math.PI / 180;
        double sine = Math.Sin(middle);
        double d = 1 - (EccentricitySquared * sine * sine);
        MetresPerDegreeNorth = Math.PI / 180 * SemiMajorAxis * (1 - EccentricitySquared) / Math.Pow(d, 1.5);
        MetresPerDegreeEast = Math.PI / 180 * SemiMajorAxis * Math.Cos(middle) / Math.Sqrt(d);
    }

    /// <summary>The box.</summary>
    public GeoBox Box { get; }

    /// <summary>Metres for one degree of latitude.</summary>
    public double MetresPerDegreeNorth { get; }

    /// <summary>Metres for one degree of longitude.</summary>
    public double MetresPerDegreeEast { get; }

    /// <summary>The box's width in metres.</summary>
    public double Width => (Box.East - Box.West) * MetresPerDegreeEast;

    /// <summary>The box's height in metres.</summary>
    public double Height => (Box.North - Box.South) * MetresPerDegreeNorth;

    /// <summary>A place in metres from the south-west corner.</summary>
    public (double X, double Y) ToMetres(double latitude, double longitude) =>
        ((longitude - Box.West) * MetresPerDegreeEast, (latitude - Box.South) * MetresPerDegreeNorth);
}
