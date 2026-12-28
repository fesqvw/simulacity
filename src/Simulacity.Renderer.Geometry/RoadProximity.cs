using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>A short straight piece of a road's middle line, and the level it is at.</summary>
public readonly record struct RoadPiece(Position A, Position B, RoadLevelKind Level)
{
    /// <summary>The distance in plan from a point to the piece.</summary>
    public double DistanceTo(double x, double y) => Math.Sqrt(Closest(x, y).DistanceSquared);

    /// <summary>The height of the road at its closest point to the given one.</summary>
    public double HeightNear(double x, double y) => A.Z + ((B.Z - A.Z) * Closest(x, y).T);

    /// <summary>The distance in plan from the piece to a rectangle; zero if they meet.</summary>
    public double DistanceTo(PlanRect rect)
    {
        if (Crosses(rect))
        {
            return 0;
        }

        // Apart, so the shortest way is from an end of one to the other.
        double best = Math.Min(rect.DistanceTo(A.X, A.Y), rect.DistanceTo(B.X, B.Y));
        best = Math.Min(best, Math.Min(DistanceTo(rect.West, rect.South), DistanceTo(rect.East, rect.South)));
        return Math.Min(best, Math.Min(DistanceTo(rect.West, rect.North), DistanceTo(rect.East, rect.North)));
    }

    private bool Crosses(PlanRect rect)
    {
        double from = 0, to = 1, dx = B.X - A.X, dy = B.Y - A.Y;
        bool Clip(double p, double q)
        {
            if (p == 0)
            {
                return q >= 0;
            }

            double r = q / p;
            if (p < 0)
            {
                from = Math.Max(from, r);
            }
            else
            {
                to = Math.Min(to, r);
            }

            return from <= to;
        }

        return Clip(-dx, A.X - rect.West) && Clip(dx, rect.East - A.X) && Clip(-dy, A.Y - rect.South) && Clip(dy, rect.North - A.Y);
    }

    private (double DistanceSquared, double T) Closest(double x, double y)
    {
        double dx = B.X - A.X, dy = B.Y - A.Y;
        double length = (dx * dx) + (dy * dy);
        double t = length > 0 ? Math.Clamp((((x - A.X) * dx) + ((y - A.Y) * dy)) / length, 0, 1) : 0;
        double ex = A.X + (dx * t) - x, ey = A.Y + (dy * t) - y;
        return ((ex * ex) + (ey * ey), t);
    }
}

/// <summary>
/// The roads of a snapshot cut into pieces and filed by place, so decoration can be kept off them. Tunnels are
/// left out: they are under the ground. A road with more than one lane each way also has a line of pieces for
/// each further lane, a lane's width apart, so a distance counts from a wide road as it does from a narrow one.
/// </summary>
public sealed class RoadProximity
{
    private const double BucketSize = 20;
    private const double MaxPiece = 5;
    private readonly Dictionary<(int, int), List<RoadPiece>> _buckets = [];

    public RoadProximity(RoadsSnapshot roads)
    {
        ArgumentNullException.ThrowIfNull(roads);
        foreach (RoadSegmentSnapshot segment in roads.Segments)
        {
            IEnumerable<RoadStretchSnapshot> stretches = segment.Stretches.Count > 0
                ? segment.Stretches
                : [new RoadStretchSnapshot(RoadLevelKind.Ground, segment.Points)];
            foreach (RoadStretchSnapshot stretch in stretches)
            {
                if (stretch.Level == RoadLevelKind.Tunnel || stretch.Points.Count < 2)
                {
                    continue;
                }

                IReadOnlyList<Position> points = new PolylinePath(stretch.Points).Resample(MaxPiece);
                AddLine(points, stretch.Level);
                for (int lane = 1; lane < segment.LanesForward; lane++)
                {
                    AddLine(Ribbons.Offset(points, -lane * RoadDimensions.LaneWidth), stretch.Level);
                }

                for (int lane = 1; lane < segment.LanesBackward; lane++)
                {
                    AddLine(Ribbons.Offset(points, lane * RoadDimensions.LaneWidth), stretch.Level);
                }

                if (segment.Pavements.HasFlag(PavementsSnapshot.Right))
                {
                    AddLine(Ribbons.Offset(points, -PavementLine(segment.LanesForward)), stretch.Level);
                }

                if (segment.Pavements.HasFlag(PavementsSnapshot.Left))
                {
                    AddLine(Ribbons.Offset(points, PavementLine(segment.LanesBackward)), stretch.Level);
                }
            }
        }
    }

    // One more line for a pavement, placed so that what keeps its usual distance from it keeps off the middle of the
    // pavement, where people walk.
    private static double PavementLine(int lanes) => ((Math.Max(lanes, 1) - 1) * RoadDimensions.LaneWidth) + 0.8;

    /// <summary>Every piece that comes within a distance of a rectangle.</summary>
    public IEnumerable<RoadPiece> Within(PlanRect rect, double distance)
    {
        // A piece is filed under its middle, which is at most half a piece from any of its points.
        double reach = distance + (MaxPiece / 2);
        for (int i = Bucket(rect.West - reach); i <= Bucket(rect.East + reach); i++)
        {
            for (int j = Bucket(rect.South - reach); j <= Bucket(rect.North + reach); j++)
            {
                if (_buckets.TryGetValue((i, j), out List<RoadPiece>? pieces))
                {
                    foreach (RoadPiece piece in pieces)
                    {
                        if (piece.DistanceTo(rect) <= distance)
                        {
                            yield return piece;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Whether any road comes closer than a distance to a point.</summary>
    public bool IsNear(double x, double y, double distance) => Within(new PlanRect(x, y, x, y), distance).Any();

    private static int Bucket(double v) => (int)Math.Floor(v / BucketSize);

    private void AddLine(IReadOnlyList<Position> points, RoadLevelKind level)
    {
        // Pieces are filed by their middles, so an outer line stretched by a bend is cut again.
        IReadOnlyList<Position> cut = new PolylinePath(points).Resample(MaxPiece);
        for (int i = 1; i < cut.Count; i++)
        {
            Add(new RoadPiece(cut[i - 1], cut[i], level));
        }
    }

    private void Add(RoadPiece piece)
    {
        var key = (Bucket((piece.A.X + piece.B.X) / 2), Bucket((piece.A.Y + piece.B.Y) / 2));
        if (!_buckets.TryGetValue(key, out List<RoadPiece>? pieces))
        {
            _buckets[key] = pieces = [];
        }

        pieces.Add(piece);
    }
}
