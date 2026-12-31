using System.Globalization;
using Simulacity.Core.Maps;

namespace Simulacity.Import.Osm;

/// <summary>
/// Refuses roads drawn over one another so densely that making a world of them would use up the memory or take for
/// ever: every road is compared with each one near it, piece by piece, and each meeting found is reported.
/// </summary>
internal static class Crowding
{
    public static void Check(MapData map, OsmLimits limits)
    {
        var boxes = new List<(double West, double East, double South, double North, int Pieces)>(map.Segments.Count);
        foreach (SegmentData segment in map.Segments)
        {
            var start = map.Nodes[segment.Start].Position;
            var end = map.Nodes[segment.End].Position;
            double west = Math.Min(start.X, end.X), east = Math.Max(start.X, end.X);
            double south = Math.Min(start.Y, end.Y), north = Math.Max(start.Y, end.Y);
            foreach (var point in segment.Inner)
            {
                (west, east) = (Math.Min(west, point.X), Math.Max(east, point.X));
                (south, north) = (Math.Min(south, point.Y), Math.Max(north, point.Y));
            }

            boxes.Add((west, east, south, north, segment.Inner.Count + 1));
        }

        boxes.Sort((a, b) => a.West.CompareTo(b.West));

        // Looking at two that turn out to be apart costs little, but not nothing.
        long pairs = 0, comparisons = 0, looks = 0;
        for (int i = 0; i < boxes.Count; i++)
        {
            var a = boxes[i];
            comparisons += (long)a.Pieces * a.Pieces / 2;
            for (int j = i + 1; j < boxes.Count && boxes[j].West <= a.East; j++)
            {
                var b = boxes[j];
                looks++;
                if (b.South <= a.North && b.North >= a.South)
                {
                    pairs++;
                    comparisons += (long)a.Pieces * b.Pieces;
                }
            }

            if (pairs > limits.NearbyPairs || comparisons > limits.PieceComparisons || looks > limits.PieceComparisons * 10)
            {
                throw new ArgumentException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The roads and paths lie over one another too densely to import: more than {limits.NearbyPairs:N0} pairs of them, or {limits.PieceComparisons:N0} pairs of their pieces, are near enough to meet."));
            }
        }
    }
}
