using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Stops and lines' routes as shapes, and the colours that tell lines apart (decision 0050).</summary>
public static class TransitGeometry
{
    private const double RouteWidth = 0.8;
    private const double RouteLift = RoadDimensions.MarkingLift + 0.05;

    // Red, blue, magenta, purple, green and white, as the console renderer's.
    private static readonly Vector4[] Colours =
    [
        new(0.86f, 0.10f, 0.10f, 1), new(0.10f, 0.35f, 0.95f, 1), new(0.95f, 0.15f, 0.80f, 1),
        new(0.55f, 0.15f, 0.90f, 1), new(0.10f, 0.80f, 0.25f, 1), new(0.95f, 0.95f, 0.95f, 1),
    ];

    private static readonly Vector4 Frame = new(0.22f, 0.24f, 0.28f, 1);
    private static readonly Vector4 Glass = new(0.55f, 0.72f, 0.80f, 1);
    private static readonly Vector4 Plate = new(0.95f, 0.95f, 0.95f, 1);

    private static readonly Vector4 Platform = new(0.80f, 0.78f, 0.74f, 1);
    private static readonly Vector4 Edge = new(0.97f, 0.80f, 0.10f, 1);

    /// <summary>A line's colour.</summary>
    /// <param name="colour">The line's <see cref="LineSnapshot.Colour"/>.</param>
    public static Vector4 Colour(int colour) => Colours[Math.Abs(colour) % Colours.Length];

    /// <summary>
    /// A stop: a shelter beside the road open towards it, and a pole with a plate in the colour of each line that
    /// calls there.
    /// </summary>
    public static void AddStop(
        MeshData mesh, MapFrame frame, TerrainSurface terrain, StopSnapshot stop, IReadOnlyList<int> lineColours)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(lineColours);

        double ahead = stop.Heading, dx = Math.Cos(ahead), dy = Math.Sin(ahead);

        // Metres along the way the vehicles face, and away from the road.
        Position At(double along, double away, double up)
        {
            double x = stop.Position.X + (dx * along) + (dy * away), y = stop.Position.Y + (dy * along) - (dx * away);
            return new Position(x, y, Draping.HeightAt(terrain, stop.Position with { X = x, Y = y }) + up);
        }

        if (stop.Mode == TransitModeSnapshot.Tram)
        {
            AddTramStop();
            return;
        }

        // The shelter stands back from the road, so that a bus in the lay-by is clear of it.
        Solids.AddBox(mesh, frame, At(-4, 2.2, 0), ahead, 4, 0.12, 2.3, Glass);
        foreach (double along in (double[])[-6, -2])
        {
            Solids.AddBox(mesh, frame, At(along, 2.2, 0), ahead, 0.18, 0.18, 2.5, Frame);
            Solids.AddBox(mesh, frame, At(along, 1.1, 0), ahead, 0.18, 0.18, 2.5, Frame);
        }

        Solids.AddBox(mesh, frame, At(-4, 1.6, 2.5), ahead, 4.6, 1.9, 0.18, Frame);

        Solids.AddBox(mesh, frame, At(0.8, 1.2, 0), ahead, 0.16, 0.16, 3.6 + (0.6 * Math.Max(0, lineColours.Count - 1)), Frame);
        for (int i = 0; i < Math.Max(lineColours.Count, 1); i++)
        {
            Vector4 colour = lineColours.Count == 0 ? Plate : Colour(lineColours[i]);
            Solids.AddBox(mesh, frame, At(0.8, 1.2, 3.1 + (0.6 * i)), ahead, 1.1, 0.3, 0.55, colour);
        }

        // A platform as long as a tram with a yellow edge, two shelters on it, and a sign like a T over them.
        void AddTramStop()
        {
            Solids.AddBox(mesh, frame, At(-14, 1.1, 0), ahead, 30, 1.8, 0.35, Platform);
            Solids.AddBox(mesh, frame, At(-14, 0.3, 0.05), ahead, 30, 0.3, 0.33, Edge);
            foreach (double middle in (double[])[-21, -8])
            {
                Solids.AddBox(mesh, frame, At(middle, 1.9, 0.35), ahead, 5, 0.12, 2.2, Glass);
                Solids.AddBox(mesh, frame, At(middle - 2.3, 1.2, 0.35), ahead, 0.18, 0.18, 2.3, Frame);
                Solids.AddBox(mesh, frame, At(middle + 2.3, 1.2, 0.35), ahead, 0.18, 0.18, 2.3, Frame);
                Solids.AddBox(mesh, frame, At(middle, 1.3, 2.65), ahead, 6, 1.8, 0.18, Frame);
            }

            double top = 4.4 + (0.6 * Math.Max(0, lineColours.Count - 1));
            Solids.AddBox(mesh, frame, At(1, 1.3, 0.35), ahead, 0.2, 0.2, top, Frame);
            Solids.AddBox(mesh, frame, At(1, 1.3, top + 0.35), ahead, 2, 0.35, 0.45, Plate);
            for (int i = 0; i < Math.Max(lineColours.Count, 1); i++)
            {
                Vector4 colour = lineColours.Count == 0 ? Plate : Colour(lineColours[i]);
                Solids.AddBox(mesh, frame, At(1, 1.3, 3.2 + (0.6 * i)), ahead, 0.7, 0.32, 0.55, colour);
            }
        }
    }

    /// <summary>Each line's way, as a strip in its colour along its roads; strips of lines that share one lie side by side.</summary>
    public static void AddRoutes(MeshData mesh, MapFrame frame, TerrainSurface terrain, SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(snapshot);

        Dictionary<int, RoadSegmentSnapshot> segments = snapshot.Roads.Segments.ToDictionary(segment => segment.Id);
        IReadOnlyList<LineSnapshot> lines = snapshot.Transit.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            double offset = (i - ((lines.Count - 1) / 2.0)) * (RouteWidth + 0.15);
            foreach (int id in lines[i].Routes.SelectMany(route => route).Distinct())
            {
                if (!segments.TryGetValue(id, out RoadSegmentSnapshot? segment))
                {
                    continue;
                }

                foreach (RoadStretchSnapshot stretch in segment.Stretches)
                {
                    IReadOnlyList<Position> points = stretch.Level == RoadLevelKind.Ground
                        ? Ribbons.Drape(stretch.Points, terrain, RouteLift)
                        : [.. stretch.Points.Select(point => point with { Z = point.Z + RouteLift })];
                    Ribbons.Add(mesh, frame, points, RouteWidth, Colour(lines[i].Colour), offset);
                }
            }
        }
    }
}
