using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The open cutting that leads a road down to a tunnel portal, and the first metres of the tunnel behind it.
/// This is only how it is drawn: the simulation's tunnel begins where the road is a little under the ground,
/// too shallow for a portal, so the ground is taken away from there to where one fits (decision 0012).
/// </summary>
/// <param name="Segment">The road.</param>
/// <param name="Samples">
/// The road's middle line from the start of the cutting to the end of the drawn tunnel, each point at the
/// height of the floor.
/// </param>
/// <param name="PortalIndex">The sample the portal stands at.</param>
/// <param name="From">The nearer end along the segment of what is cut, in metres from its start.</param>
/// <param name="To">The farther end.</param>
/// <param name="Left">Half the floor's width left of the way in.</param>
/// <param name="Right">Half the floor's width right of the way in.</param>
/// <param name="Crown">The height of the arch above the floor.</param>
/// <param name="Portal">Where the simulation's tunnel begins, which way it leads and its lanes.</param>
public sealed record TunnelCut(
    int Segment, IReadOnlyList<Position> Samples, int PortalIndex, double From, double To,
    double Left, double Right, double Crown, TunnelPortal Portal)
{
    /// <summary>The space between the edge of the road's kerb and the wall of the cutting.</summary>
    public const double Margin = 0.35;

    private const double Slack = 0.02;

    private readonly PlanRect _bounds = Bounds(Samples, Math.Max(Left, Right) + 1);

    /// <summary>The floor under a point, or null if the point is outside what is cut.</summary>
    public double? FloorAt(double x, double y)
    {
        if (x < _bounds.West || x > _bounds.East || y < _bounds.South || y > _bounds.North)
        {
            return null;
        }

        for (int i = 1; i < Samples.Count; i++)
        {
            Position a = Samples[i - 1], b = Samples[i];
            double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length < 1e-6)
            {
                continue;
            }

            double along = (((x - a.X) * dx) + ((y - a.Y) * dy)) / length;
            double aside = (((y - a.Y) * dx) - ((x - a.X) * dy)) / length;
            if (along >= -Slack && along <= length + Slack && aside <= Left + Slack && aside >= -Right - Slack)
            {
                return a.Z + ((b.Z - a.Z) * Math.Clamp(along / length, 0, 1));
            }
        }

        return null;
    }

    /// <summary>Whether a point is in the cutting or within a margin of it.</summary>
    public bool IsNear(double x, double y, double margin)
    {
        double reach = Math.Max(Left, Right) + margin;
        for (int i = 1; i < Samples.Count; i++)
        {
            if (new RoadPiece(Samples[i - 1], Samples[i], RoadLevelKind.Ground).DistanceTo(x, y) < reach)
            {
                return true;
            }
        }

        return false;
    }

    public bool Equals(TunnelCut? other) =>
        other is not null && Segment == other.Segment && PortalIndex == other.PortalIndex && Left == other.Left
        && Right == other.Right && Crown == other.Crown && Portal.Equals(other.Portal)
        && Samples.SequenceEqual(other.Samples);

    public override int GetHashCode() => HashCode.Combine(Segment, PortalIndex, Samples.Count, Crown);

    private static PlanRect Bounds(IReadOnlyList<Position> points, double reach) => new(
        points.Min(p => p.X) - reach, points.Min(p => p.Y) - reach,
        points.Max(p => p.X) + reach, points.Max(p => p.Y) + reach);
}

/// <summary>Works out the cuttings in front of a snapshot's tunnel portals.</summary>
public static class TunnelCuts
{
    private const double Step = 1.25;
    private const double WantedDepth = 5.2;
    private const double MostCrown = 4.6;
    private const double LeastCrown = 3.0;
    private const double MaxApproach = 90;
    private const double TubeLength = 10;
    private const double OpenEnd = 3;

    // Next to a junction the floor drops no faster than this, so the junction's surface meets it.
    private const double JunctionSlope = 0.25;

    /// <param name="roads">The roads.</param>
    /// <param name="buildings">The buildings, which a cutting stops short of.</param>
    /// <param name="ground">The ground with nothing cut from it.</param>
    public static IReadOnlyList<TunnelCut> Find(
        RoadsSnapshot roads, IReadOnlyList<BuildingSnapshot> buildings, TerrainSurface ground)
    {
        ArgumentNullException.ThrowIfNull(roads);
        ArgumentNullException.ThrowIfNull(buildings);
        ArgumentNullException.ThrowIfNull(ground);

        if (!roads.Segments.Any(s => s.Stretches.Any(t => t.Level == RoadLevelKind.Tunnel)))
        {
            return [];
        }

        var layout = new RoadLayout(roads);
        var cuts = new List<TunnelCut>();
        foreach (TunnelPortal portal in layout.Portals)
        {
            if (Build(layout, buildings, ground, portal) is { } cut)
            {
                cuts.Add(cut);
            }
        }

        return cuts;
    }

    private static TunnelCut? Build(
        RoadLayout layout, IReadOnlyList<BuildingSnapshot> buildings, TerrainSurface ground, TunnelPortal portal)
    {
        // The road the portal is on, how far along it, and which way the tunnel lies.
        (RoadSegmentSnapshot Segment, PolylinePath Path, double At, double Off)? found = null;
        foreach (RoadSegmentSnapshot segment in layout.Segments)
        {
            if (!layout.Paths.TryGetValue(segment.Id, out PolylinePath? candidate)
                || !segment.Stretches.Any(t => t.Level == RoadLevelKind.Tunnel))
            {
                continue;
            }

            double along = 0;
            for (int i = 1; i < candidate.Points.Count; i++)
            {
                Position a = candidate.Points[i - 1], b = candidate.Points[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, squared = (dx * dx) + (dy * dy);
                double t = squared > 0
                    ? Math.Clamp((((portal.Position.X - a.X) * dx) + ((portal.Position.Y - a.Y) * dy)) / squared, 0, 1) : 0;
                Position near = PolylinePath.Lerp(a, b, t);
                double ex = near.X - portal.Position.X, ey = near.Y - portal.Position.Y, ez = near.Z - portal.Position.Z;
                double off = Math.Sqrt((ex * ex) + (ey * ey) + (ez * ez));
                double piece = new PolylinePath([a, b]).Length;
                if (off < (found?.Off ?? 0.5))
                {
                    found = (segment, candidate, along + (piece * t), off);
                }

                along += piece;
            }
        }

        if (found is not { } road)
        {
            return null;
        }

        PolylinePath path = road.Path;
        int id = road.Segment.Id;
        double mouth = road.At;
        double ahead = path.At(Math.Min(mouth + 0.5, path.Length)).Heading;
        int way = Math.Cos(ahead - portal.Heading) >= 0 ? 1 : -1;

        double halfLeft = RoadDimensions.OuterHalfWidthFor(portal.LanesLeft) + TunnelCut.Margin;
        double halfRight = RoadDimensions.OuterHalfWidthFor(portal.LanesRight) + TunnelCut.Margin;
        var arms = layout.Junctions.SelectMany(j => j.Arms.Select(a => (a.Segment, a.AtStart, j.Arms.Count)))
            .Where(a => a.Segment == id && a.Count > 1).Select(a => a.AtStart).ToList();

        double Floor(double s)
        {
            Position p = path.At(s).Position;
            double top = ground.GroundAt(p.X, p.Y);
            double depth = Math.Max(0, top - p.Z);
            if (arms.Contains(true))
            {
                depth = Math.Min(depth, Math.Max(0, s - layout.Setback(id, true)) * JunctionSlope);
            }

            if (arms.Contains(false))
            {
                depth = Math.Min(depth, Math.Max(0, path.Length - s - layout.Setback(id, false)) * JunctionSlope);
            }

            return top - depth;
        }

        double Depth(double s)
        {
            Position p = path.At(s).Position;
            return ground.GroundAt(p.X, p.Y) - p.Z;
        }

        bool Blocked(double s)
        {
            PathSample sample = path.At(s);
            double nx = -Math.Sin(sample.Heading) * way, ny = Math.Cos(sample.Heading) * way;
            double floor = Floor(s);
            foreach (double aside in (double[])[-halfRight, 0, halfLeft])
            {
                double x = sample.Position.X + (nx * aside), y = sample.Position.Y + (ny * aside);
                (int cx, int cy) = ground.CellAt(x, y);
                if (ground.IsWater(cx, cy)
                    || buildings.Any(b => new PlanRect(
                        b.X * ground.CellSize, b.Y * ground.CellSize,
                        (b.X + 1) * ground.CellSize, (b.Y + 1) * ground.CellSize).DistanceTo(x, y) < 1))
                {
                    return true;
                }
            }

            double reach = Math.Max(halfLeft, halfRight) + 1;
            return layout.Segments.Where(other => other.Id != id).Any(other => other.Stretches
                .Where(t => t.Level != RoadLevelKind.Tunnel)
                .Any(t => t.Points.Zip(t.Points.Skip(1)).Any(pair =>
                {
                    var piece = new RoadPiece(pair.First, pair.Second, t.Level);
                    double height = piece.HeightNear(sample.Position.X, sample.Position.Y);
                    return height - floor > 1 && height - floor < 8
                        && piece.DistanceTo(sample.Position.X, sample.Position.Y)
                            < reach + RoadDimensions.OuterHalfWidthFor(Math.Max(other.LanesForward, other.LanesBackward));
                })));
        }

        // How far the tunnel runs from here; a portal at each end takes half each.
        double run = 0;
        double start = 0;
        foreach (RoadStretchSnapshot stretch in road.Segment.Stretches)
        {
            double length = stretch.Points.Count < 2 ? 0 : new PolylinePath(stretch.Points).Length;
            double probe = mouth + (way * 0.5);
            if (stretch.Level == RoadLevelKind.Tunnel && probe >= start && probe <= start + length)
            {
                run = way > 0 ? start + length - mouth : mouth - start;
            }

            start += length;
        }

        double limit = Math.Clamp((run / 2) - 1, 0, MaxApproach);

        // In from the mouth to where a portal fits, or else to the deepest place that can be reached.
        double portalAt = mouth, deepest = Depth(mouth);
        bool blocked = false;
        for (double d = Step; d <= limit && deepest < WantedDepth; d += Step)
        {
            double s = mouth + (way * d);
            if (Depth(s) > 0.3 && Blocked(s))
            {
                blocked = true;
                break;
            }

            if (Depth(s) > deepest + 0.02)
            {
                (portalAt, deepest) = (s, Depth(s));
            }
        }

        // Out from the mouth to where the road comes up to the ground.
        double first = mouth;
        for (double d = Step; d <= MaxApproach; d += Step)
        {
            double s = mouth - (way * d);
            if (s < 0 || s > path.Length || Depth(s) <= 0.02 || Blocked(s))
            {
                break;
            }

            first = s;
        }

        // A little farther, so that the road, drawn in straight pieces, is never under ground that is left.
        double out_ = Math.Clamp(first - (way * OpenEnd), 0, path.Length);
        first = Blocked(out_) ? first : out_;

        double depth = portalAt == mouth ? Depth(mouth) : deepest;
        double crown = Math.Clamp(depth - 0.6, LeastCrown, MostCrown);
        double tube = blocked && deepest < WantedDepth ? 2 : TubeLength;
        double last = Math.Clamp(portalAt + (way * tube), 0, path.Length);

        var samples = new List<Position>();
        int portalIndex = 0;
        Add(first, portalAt, false);
        portalIndex = samples.Count - 1;
        Add(portalAt, last, true);
        return samples.Count < 2
            ? null
            : new TunnelCut(
                id, samples, portalIndex, Math.Min(first, last), Math.Max(first, last), halfLeft, halfRight, crown, portal);

        void Add(double from, double to, bool skipFirst)
        {
            int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / Step));
            for (int i = skipFirst ? 1 : 0; i <= pieces; i++)
            {
                double s = from + ((to - from) * i / pieces);
                Position p = path.At(s).Position with { Z = Floor(s) };
                if (samples.Count == 0 || Math.Abs(samples[^1].X - p.X) + Math.Abs(samples[^1].Y - p.Y) > 1e-3)
                {
                    samples.Add(p);
                }
            }
        }
    }
}
