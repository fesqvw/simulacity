using System.Numerics;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>Road surfaces with their markings, and what is built to carry them.</summary>
public sealed record RoadMeshes(MeshData Surface, MeshData Structures)
{
    /// <summary>What shows where tunnels run, drawn see-through over the ground.</summary>
    public MeshData Trace { get; init; } = new();

    /// <summary>The track of railway where it runs out of sight, at its true depth, for looking through the ground.</summary>
    public MeshData Underground { get; init; } = new();
}

/// <summary>
/// Meshes for the roads between junctions (<see cref="BuildRoads"/>) and for the junctions
/// (<see cref="BuildJunctions"/>). A road on the ground is draped on it; bridges get a deck, railings and
/// piers; tunnels get a cutting down to an arched portal, and a faint band on the ground above that shows where
/// they run.
/// </summary>
public static class RoadMeshBuilder
{
    private const double LineWidth = 0.15;
    private const double EdgeLineInset = RoadDimensions.ShoulderWidth + 0.1;
    private const double ArrowGap = 2.5;
    private const double ArrowLength = 5;

    // How far apart the arrows of a one-way road are, and how far they keep from the junctions at its ends.
    private const double OneWaySpacing = 30;
    private const double OneWayMargin = 2;
    private const double DashLength = 3;
    private const double DashSpacing = 6;
    private const double SolidApproach = 14;
    private const double PostSpacing = 3;
    private const double PierSpacing = 22;

    public static RoadMeshes BuildRoads(RoadLayout layout, TerrainSurface surface, MapFrame frame)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(frame);

        var builder = new Builder(layout, surface, frame);
        foreach (RoadSegmentSnapshot segment in layout.Segments)
        {
            foreach ((RoadLevelKind level, double from, double to) in layout.Spans(segment))
            {
                builder.Span(segment, level, from, to);
            }
        }

        foreach (TunnelCut cut in surface.Cuts)
        {
            TunnelStructures.Add(builder.Structures, frame, surface, cut);
        }

        return new RoadMeshes(builder.Surface, builder.Structures) { Trace = builder.Trace, Underground = builder.Underground };
    }

    public static RoadMeshes BuildJunctions(RoadLayout layout, TerrainSurface surface, MapFrame frame)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(frame);

        var builder = new Builder(layout, surface, frame);
        foreach (RoadJunction junction in layout.Junctions)
        {
            if (junction.Level != RoadLevelKind.Tunnel)
            {
                builder.Junction(junction);
            }
        }

        return new RoadMeshes(builder.Surface, builder.Structures);
    }

    private sealed class Builder(RoadLayout layout, TerrainSurface surface, MapFrame frame)
    {
        public MeshData Surface { get; } = new();

        public MeshData Structures { get; } = new();

        public MeshData Trace { get; } = new();

        public MeshData Underground { get; } = new();

        private readonly HashSet<int> _tramways =
            [.. layout.Segments.Where(s => s.Kind == RoadKindSnapshot.Tramway).Select(s => s.Id)];

        private readonly HashSet<int> _track =
            [.. layout.Segments.Where(s => s.HasTram || s.Kind == RoadKindSnapshot.Tramway).Select(s => s.Id)];

        // How many roads meet at each end of each segment.
        private readonly Dictionary<(int, bool), int> _degree = layout.Junctions
            .SelectMany(j => j.Arms.Select(a => (Key: (a.Segment, a.AtStart), j.Arms.Count)))
            .ToDictionary(x => x.Key, x => x.Count);

        public void Span(RoadSegmentSnapshot segment, RoadLevelKind level, double from, double to)
        {
            PolylinePath path = layout.Paths[segment.Id];
            if (level == RoadLevelKind.Tunnel)
            {
                // What the cuttings lay open is drawn as road; the rest runs out of sight.
                double at = from;
                foreach (TunnelCut cut in surface.Cuts.Where(c => c.Segment == segment.Id).OrderBy(c => c.From))
                {
                    double start = Math.Max(cut.From, from), end = Math.Min(cut.To, to);
                    if (end - start > 0.01)
                    {
                        if (start - at > 0.01)
                        {
                            TunnelTrace(segment, path, at, start);
                        }

                        Road(segment, path, RoadLevelKind.Tunnel, start, end);
                        at = end;
                    }
                }

                if (to - at > 0.01)
                {
                    TunnelTrace(segment, path, at, to);
                }

                return;
            }

            Road(segment, path, level, from, to);
        }

        private void Road(RoadSegmentSnapshot segment, PolylinePath path, RoadLevelKind level, double from, double to)
        {
            IReadOnlyList<Position> centre = new PolylinePath(path.Slice(from, to)).Resample(surface.CellSize / 4);
            if (segment.Kind == RoadKindSnapshot.Footpath)
            {
                Footpath(path, centre, level, from, to);
                return;
            }

            if (segment.Kind == RoadKindSnapshot.Rail)
            {
                Railway(segment, path, centre, level, from, to);
                return;
            }

            // Traffic keeps to the right, so the lanes left of the points are the backward ones.
            double leftWidth = RoadDimensions.HalfWidthFor(segment.LanesBackward);
            double rightWidth = RoadDimensions.HalfWidthFor(segment.LanesForward);
            double leftOuter = leftWidth + RoadDimensions.KerbWidth, rightOuter = rightWidth + RoadDimensions.KerbWidth;
            bool tramway = segment.Kind == RoadKindSnapshot.Tramway;
            Strip(centre, -rightWidth, leftWidth, RoadDimensions.SurfaceLift, tramway ? RoadColours.Ballast : RoadColours.Asphalt);
            Strip(centre, leftWidth, leftOuter, RoadDimensions.KerbLift, RoadColours.Kerb);
            Strip(centre, -rightOuter, -rightWidth, RoadDimensions.KerbLift, RoadColours.Kerb);
            if (!tramway)
            {
                Markings(segment, path, centre, from, to);
                Arrows(segment, path, from, to);
                OneWayArrows(segment, path, from, to);
            }

            if (tramway || segment.HasTram)
            {
                Track(segment, path, centre, tramway, from, to);
            }

            // A cutting is only as wide as the road, so there are no pavements in it.
            bool pavementLeft = level != RoadLevelKind.Tunnel && segment.Pavements.HasFlag(PavementsSnapshot.Left);
            bool pavementRight = level != RoadLevelKind.Tunnel && segment.Pavements.HasFlag(PavementsSnapshot.Right);
            if (pavementLeft)
            {
                Strip(centre, leftOuter, leftOuter += RoadDimensions.PavementWidth, RoadDimensions.KerbLift, RoadColours.Pavement);
            }

            if (pavementRight)
            {
                double kerb = rightOuter;
                rightOuter += RoadDimensions.PavementWidth;
                Strip(centre, -rightOuter, -kerb, RoadDimensions.KerbLift, RoadColours.Pavement);
            }

            IReadOnlyList<Position> left = Ribbons.Offset(centre, leftOuter);
            IReadOnlyList<Position> right = Ribbons.Offset(centre, -rightOuter);
            IReadOnlyList<Position> leftReversed = [.. left.Reverse()];
            if (level == RoadLevelKind.Bridge)
            {
                DeckSide(right);
                DeckSide(leftReversed);
                Underside(right, left);
                Railing(Ribbons.Offset(centre, pavementLeft ? leftOuter - 0.15 : leftWidth + 0.25));
                Railing(Ribbons.Offset(centre, pavementRight ? -rightOuter + 0.15 : -rightWidth - 0.25));
                Piers(segment, path, from, to);
            }
            else if (level == RoadLevelKind.Ground)
            {
                Embankment(right);
                Embankment(leftReversed);
            }
        }

        // A track each way, in the lane beside the middle line: on sleepers on a tramway, and set in a paved
        // strip in a street.
        private void Track(
            RoadSegmentSnapshot segment, PolylinePath path, IReadOnlyList<Position> centre, bool tramway, double from, double to)
        {
            double middle = RoadDimensions.LaneCentre(0);
            foreach (double track in (double[])[-middle, middle])
            {
                // A one-way street has a track only the way it goes (decision 0067).
                if ((track < 0 ? segment.LanesForward : segment.LanesBackward) == 0)
                {
                    continue;
                }

                if (tramway)
                {
                    for (double at = from + 0.4; at + 0.3 < to; at += 1.4)
                    {
                        Strip([path.At(at).Position, path.At(at + 0.3).Position], track - 1.2, track + 1.2, RoadDimensions.MarkingLift - 0.015, RoadColours.Sleeper);
                    }
                }
                else
                {
                    Strip(centre, track - 1.1, track + 1.1, RoadDimensions.SurfaceLift + 0.015, RoadColours.TrackSlab);
                }

                Rails(centre, track);
            }
        }

        // A bed of ballast with a track each way on sleepers.
        private void Railway(
            RoadSegmentSnapshot segment, PolylinePath path, IReadOnlyList<Position> centre, RoadLevelKind level,
            double from, double to)
        {
            double half = RoadDimensions.HalfWidthFor(1);
            Strip(centre, -half, half, RoadDimensions.SurfaceLift, RoadColours.RailBallast);
            double middle = RoadDimensions.LaneCentre(0);
            foreach (double track in (double[])[-middle, middle])
            {
                for (double at = from + 0.4; at + 0.3 < to; at += 1.4)
                {
                    Strip([path.At(at).Position, path.At(at + 0.3).Position], track - 1.3, track + 1.3, RoadDimensions.MarkingLift - 0.015, RoadColours.Sleeper);
                }

                Rails(centre, track);
            }

            IReadOnlyList<Position> left = Ribbons.Offset(centre, half), right = Ribbons.Offset(centre, -half);
            IReadOnlyList<Position> leftReversed = [.. left.Reverse()];
            if (level == RoadLevelKind.Bridge)
            {
                DeckSide(right);
                DeckSide(leftReversed);
                Underside(right, left);
                Railing(Ribbons.Offset(centre, half - 0.15));
                Railing(Ribbons.Offset(centre, -half + 0.15));
                Piers(segment, path, from, to);
            }
            else if (level == RoadLevelKind.Ground)
            {
                Embankment(right);
                Embankment(leftReversed);
            }
        }

        // The two rails of a track whose middle is some metres left of a way.
        private void Rails(IReadOnlyList<Position> way, double offset)
        {
            const double half = RoadDimensions.TramRailWidth / 2;
            foreach (double rail in (double[])[offset - RoadDimensions.HalfGauge, offset + RoadDimensions.HalfGauge])
            {
                Strip(way, rail - half, rail + half, RoadDimensions.MarkingLift + 0.01, RoadColours.TramRail);
            }
        }

        // The track across a junction, from each road that has it to each other one.
        private void TrackAcross(RoadJunction junction)
        {
            RoadArm[] arms = [.. junction.Arms.Where(arm => _track.Contains(arm.Segment))];
            double middle = RoadDimensions.LaneCentre(0);
            foreach (RoadArm from in arms)
            {
                foreach (RoadArm to in arms)
                {
                    if (from == to || from.LanesIn == 0 || to.LanesOut == 0)
                    {
                        continue;
                    }

                    // In on the left of the one, seen looking away from the node, and out on the right of the other.
                    Position a = Mouth(from, middle), b = Mouth(to, -middle);
                    double ax = -Math.Cos(from.Heading), ay = -Math.Sin(from.Heading);
                    double bx = -Math.Cos(to.Heading), by = -Math.Sin(to.Heading);
                    double cross = (ax * by) - (ay * bx);
                    double t = Math.Abs(cross) > 0.05 ? (((b.X - a.X) * by) - ((b.Y - a.Y) * bx)) / cross : double.NaN;
                    Position bend = Math.Abs(t) < 30
                        ? new Position(a.X + (ax * t), a.Y + (ay * t), (a.Z + b.Z) / 2)
                        : PolylinePath.Lerp(a, b, 0.5);
                    const int pieces = 10;
                    Rails(
                        [.. Enumerable.Range(0, pieces + 1).Select(k => PolylinePath.Lerp(
                            PolylinePath.Lerp(a, bend, (double)k / pieces), PolylinePath.Lerp(bend, b, (double)k / pieces), (double)k / pieces))],
                        0);
                }
            }
        }

        private void Footpath(
            PolylinePath path, IReadOnlyList<Position> centre, RoadLevelKind level, double from, double to)
        {
            const double half = RoadDimensions.PavementWidth / 2;
            Strip(centre, -half, half, RoadDimensions.FootpathLift, RoadColours.Footpath);
            if (level != RoadLevelKind.Bridge)
            {
                return;
            }

            IReadOnlyList<Position> left = Ribbons.Offset(centre, half), right = Ribbons.Offset(centre, -half);
            DeckSide(right);
            DeckSide([.. left.Reverse()]);
            Underside(right, left);
            Railing(left);
            Railing(right);

            // A light footbridge stands on thin posts.
            int count = (int)Math.Ceiling((to - from) / PierSpacing) - 1;
            for (int i = 1; i <= count; i++)
            {
                PathSample sample = path.At(from + ((to - from) * i / (count + 1)));
                double ground = surface.HeightAt(sample.Position.X, sample.Position.Y);
                double under = sample.Position.Z - RoadDimensions.DeckThickness;
                if (under - ground >= 0.8 && !IsOverRoad(sample.Position, half - RoadDimensions.OuterHalfWidth))
                {
                    Solids.AddBox(
                        Structures, frame, sample.Position with { Z = ground - 0.5 }, sample.Heading, 0.5, 0.5,
                        under - ground + 0.5, RoadColours.Pier);
                }
            }
        }

        // The pavement round a corner of a junction, from one road's to the next's, outside the kerb.
        private void Corner(RoadJunction junction, RoadArm first, RoadArm next, IReadOnlyList<Position> kerb)
        {
            const double wide = RoadDimensions.PavementWidth;
            Position from = Mouth(first, first.LeftWidth + RoadDimensions.KerbWidth + wide);
            Position to = Mouth(next, -next.RightWidth - RoadDimensions.KerbWidth - wide);
            IReadOnlyList<Position> outer = [from, to];
            double turn = next.Heading - first.Heading;
            turn = turn <= 0 ? turn + (2 * Math.PI) : turn;
            if (junction.Arms.Count == 1 || turn > Math.PI + 0.05)
            {
                Position[] round = [.. Ribbons.Offset(kerb, -wide)];
                (round[0], round[^1]) = (from, to);
                outer = round;
            }
            else
            {
                // Where the two pavements' outer edges meet.
                double ax = -Math.Cos(first.Heading), ay = -Math.Sin(first.Heading);
                double bx = -Math.Cos(next.Heading), by = -Math.Sin(next.Heading);
                double cross = (ax * by) - (ay * bx);
                double t = Math.Abs(cross) > 0.05 ? (((to.X - from.X) * by) - ((to.Y - from.Y) * bx)) / cross : double.NaN;
                if (Math.Abs(t) < 30)
                {
                    outer = [from, new Position(from.X + (ax * t), from.Y + (ay * t), (from.Z + to.Z) / 2), to];
                }
            }

            const int pieces = 12;
            PolylinePath inside = new(kerb), outside = new(outer);
            Position Inside(int k) => inside.At(inside.Length * k / pieces).Position;
            Position Outside(int k) => outside.At(outside.Length * k / pieces).Position;
            for (int k = 1; k <= pieces; k++)
            {
                Draping.AddQuad(
                    Surface, frame, surface, Outside(k - 1), Outside(k), Inside(k), Inside(k - 1),
                    RoadDimensions.KerbLift, RoadColours.Pavement);
            }

            if (junction.Level == RoadLevelKind.Bridge)
            {
                DeckSide(outer);
                Railing(outer);
            }
            else
            {
                Embankment(outer);
            }
        }

        public void Junction(RoadJunction junction)
        {
            IReadOnlyList<Position> boundary = junction.Boundary;
            for (int k = 0; k < boundary.Count; k++)
            {
                Draping.AddTriangle(
                    Surface, frame, surface, junction.Position, boundary[k], boundary[(k + 1) % boundary.Count],
                    RoadDimensions.SurfaceLift,
                    junction.Arms.All(arm => _tramways.Contains(arm.Segment)) ? RoadColours.Ballast : RoadColours.Asphalt);
            }

            TrackAcross(junction);
            int arms = junction.Arms.Count;
            for (int i = 0; i < junction.Edges.Count; i++)
            {
                IReadOnlyList<Position> edge = junction.Edges[i];
                Position[] outer = [.. Ribbons.Offset(edge, -RoadDimensions.KerbWidth)];

                // The kerb's ends meet those of the roads'.
                RoadArm first = junction.Arms[i], next = junction.Arms[(i + 1) % arms];
                Position start = Mouth(first, first.LeftWidth + RoadDimensions.KerbWidth);
                Position end = Mouth(next, -next.RightWidth - RoadDimensions.KerbWidth);
                if (arms > 1)
                {
                    outer[0] = start;
                    outer[^1] = end;
                }

                for (int k = 1; k < edge.Count; k++)
                {
                    Draping.AddQuad(
                        Surface, frame, surface, outer[k - 1], outer[k], edge[k], edge[k - 1],
                        RoadDimensions.KerbLift, RoadColours.Kerb);
                }

                if (arms > 1)
                {
                    Line(Ribbons.Offset(edge, EdgeLineInset), 0);
                }

                if ((first.PavementLeft || next.PavementRight) && junction.Level != RoadLevelKind.Tunnel)
                {
                    Corner(junction, first, next, outer);
                }
                else if (junction.Level == RoadLevelKind.Bridge)
                {
                    DeckSide(outer);
                    Railing(Ribbons.Offset(edge, -0.25));
                }
                else
                {
                    Embankment(outer);
                }
            }

            if (arms == 2)
            {
                LinesAcross(junction);
            }

            if (junction.Level == RoadLevelKind.Bridge)
            {
                for (int k = 0; k < boundary.Count; k++)
                {
                    Structures.AddFlatTriangle(
                        Under(junction.Position), Under(boundary[(k + 1) % boundary.Count]), Under(boundary[k]),
                        RoadColours.Concrete);
                }

                RoadArm arm = junction.Arms[0];
                Pier(junction.Position, arm.Heading, null, arm.LanesIn, arm.LanesOut);
            }

            System.Numerics.Vector3 Under(Position p) => frame.ToView(p with { Z = p.Z - RoadDimensions.DeckThickness });
        }

        private Position Mouth(RoadArm arm, double offset) =>
            Ribbons.Offset(arm.Outward.Slice(arm.Setback, arm.Outward.Length), offset)[0];

        private void Strip(IReadOnlyList<Position> centre, double from, double to, double lift, Vector4 colour, MeshData? mesh = null)
        {
            IReadOnlyList<Position> right = Ribbons.Offset(centre, from), left = Ribbons.Offset(centre, to);
            for (int i = 1; i < centre.Count; i++)
            {
                Draping.AddQuad(mesh ?? Surface, frame, surface, right[i - 1], right[i], left[i], left[i - 1], lift, colour);
            }
        }

        private void Line(IReadOnlyList<Position> points, double offset) =>
            Strip(points, offset - (LineWidth / 2), offset + (LineWidth / 2), RoadDimensions.MarkingLift, RoadColours.Marking);

        private void Markings(
            RoadSegmentSnapshot segment, PolylinePath path, IReadOnlyList<Position> centre, double from, double to)
        {
            int forward = segment.LanesForward, backward = segment.LanesBackward;
            Line(centre, (backward * RoadDimensions.LaneWidth) - 0.1);
            Line(centre, -((forward * RoadDimensions.LaneWidth) - 0.1));

            // Lines are solid on the way up to a junction, and broken elsewhere.
            double low = layout.Setback(segment.Id, true), high = path.Length - layout.Setback(segment.Id, false);
            bool junctionAtStart = _degree.GetValueOrDefault((segment.Id, true)) > 2;
            bool junctionAtEnd = _degree.GetValueOrDefault((segment.Id, false)) > 2;
            double solidStart = junctionAtStart ? low + SolidApproach : low;
            double solidEnd = junctionAtEnd ? high - SolidApproach : high;

            if (forward == 1 && backward == 1)
            {
                Broken(0, solidStart, solidEnd);
                return;
            }

            // With several lanes the two directions are parted by a double line. A one-way road has only one.
            if (forward > 0 && backward > 0)
            {
                Solid(-0.15, low, high);
                Solid(0.15, low, high);
            }

            for (int lane = 1; lane < forward; lane++)
            {
                Broken(-lane * RoadDimensions.LaneWidth, low, solidEnd);
            }

            for (int lane = 1; lane < backward; lane++)
            {
                Broken(lane * RoadDimensions.LaneWidth, solidStart, high);
            }

            // Dashed between two distances, and solid from there to the junctions.
            void Broken(double offset, double dashedFrom, double dashedTo)
            {
                Solid(offset, low, dashedFrom);
                Solid(offset, dashedTo > dashedFrom ? dashedTo : dashedFrom, high);
                for (double at = Math.Ceiling(dashedFrom / DashSpacing) * DashSpacing; at < dashedTo; at += DashSpacing)
                {
                    Solid(offset, at, Math.Min(at + DashLength, dashedTo));
                }
            }

            void Solid(double offset, double a, double b)
            {
                a = Math.Max(a, from);
                b = Math.Min(b, to);
                if (b - a > 0.05)
                {
                    Line(path.Slice(a, b), offset);
                }
            }
        }

        // Arrows the way of a one-way road, in each lane, every so often along it and at least once. Where lanes have
        // turn arrows before a junction, those are left to say it.
        private void OneWayArrows(RoadSegmentSnapshot segment, PolylinePath path, double from, double to)
        {
            if (segment.LanesForward > 0 && segment.LanesBackward > 0)
            {
                return;
            }

            bool atStart = segment.LanesForward == 0; // The end the traffic goes to.
            int lanes = atStart ? segment.LanesBackward : segment.LanesForward;
            PolylinePath way = atStart ? new PolylinePath([.. path.Points.Reverse()]) : path;
            double low = layout.Setback(segment.Id, !atStart) + OneWayMargin;
            double high = path.Length - layout.Setback(segment.Id, atStart) - OneWayMargin;
            if (lanes >= 2 && _degree.GetValueOrDefault((segment.Id, atStart)) > 2)
            {
                high = Math.Min(high, path.Length - layout.StopLineAt(segment.Id, atStart) - (2 * ArrowGap) - ArrowLength);
            }

            double room = high - low;
            if (room < ArrowLength)
            {
                return;
            }

            int count = Math.Max(1, (int)(room / OneWaySpacing));
            for (int i = 0; i < count; i++)
            {
                double tail = low + (room * (i + 0.5) / count) - (ArrowLength / 2);
                double alongSegment = atStart ? path.Length - tail - ArrowLength : tail;

                // Drawn by the stretch of road it starts on, so only once.
                if (alongSegment < from || alongSegment >= to)
                {
                    continue;
                }

                for (int lane = 0; lane < lanes; lane++)
                {
                    Arrow(way, tail, RoadDimensions.LaneCentre(lane), TurnArrowsSnapshot.Through);
                }
            }
        }

        // The turn arrows in each lane of an approach to a junction, where there is more than one to choose from.
        private void Arrows(RoadSegmentSnapshot segment, PolylinePath path, double from, double to)
        {
            Approach(false, segment.LanesForward, segment.ArrowsForward);
            Approach(true, segment.LanesBackward, segment.ArrowsBackward);

            void Approach(bool atStart, int lanes, IReadOnlyList<TurnArrowsSnapshot> arrows)
            {
                if (lanes < 2 || _degree.GetValueOrDefault((segment.Id, atStart)) <= 2)
                {
                    return;
                }

                // Distances along the way the traffic goes.
                PolylinePath way = atStart ? new PolylinePath([.. path.Points.Reverse()]) : path;
                double stop = path.Length - layout.StopLineAt(segment.Id, atStart);
                double tail = stop - ArrowGap - ArrowLength;
                double alongSegment = atStart ? path.Length - tail - ArrowLength : tail;
                if (alongSegment < from || alongSegment + ArrowLength > to)
                {
                    return;
                }

                for (int lane = 0; lane < Math.Min(lanes, arrows.Count); lane++)
                {
                    Arrow(way, tail, RoadDimensions.LaneCentre(lane), arrows[lane]);
                }
            }
        }

        // One painted arrow: a stem, with a branch and head for each way it allows.
        private void Arrow(PolylinePath way, double tail, double right, TurnArrowsSnapshot arrows)
        {
            if (arrows == TurnArrowsSnapshot.None)
            {
                return;
            }

            // u is along the way the traffic goes, v to its left.
            Position At(double u, double v)
            {
                PathSample sample = way.At(tail + u);
                double across = v - right;
                return new Position(
                    sample.Position.X - (Math.Sin(sample.Heading) * across),
                    sample.Position.Y + (Math.Cos(sample.Heading) * across),
                    sample.Position.Z);
            }

            void Quad(double u1, double v1, double u2, double v2, double u3, double v3, double u4, double v4) =>
                Draping.AddQuad(
                    Surface, frame, surface, At(u1, v1), At(u2, v2), At(u3, v3), At(u4, v4),
                    RoadDimensions.MarkingLift, RoadColours.Marking);

            void Head(double u1, double v1, double u2, double v2, double u3, double v3) =>
                Draping.AddTriangle(
                    Surface, frame, surface, At(u1, v1), At(u2, v2), At(u3, v3), RoadDimensions.MarkingLift,
                    RoadColours.Marking);

            bool through = arrows.HasFlag(TurnArrowsSnapshot.Through);
            Quad(0, -0.15, through ? 3.6 : 2.8, -0.15, through ? 3.6 : 2.8, 0.15, 0, 0.15);
            if (through)
            {
                Head(3.6, -0.5, ArrowLength, 0, 3.6, 0.5);
            }

            foreach ((TurnArrowsSnapshot arrow, int side) in new[]
            {
                (TurnArrowsSnapshot.Left, 1), (TurnArrowsSnapshot.Right, -1),
            })
            {
                if (arrows.HasFlag(arrow))
                {
                    Quad(1.8, side * 0.15, 2.5, side * 0.75, 2.8, side * 0.75, 2.8, side * 0.15);
                    Head(2.05, side * 0.75, 2.65, side * 1.35, 3.25, side * 0.75);
                }
            }
        }

        // A bend or a change of segment: the centre line, and the lines of the lanes that carry on, go across it.
        private void LinesAcross(RoadJunction junction)
        {
            RoadArm a = junction.Arms[0], b = junction.Arms[1];
            if (a.Setback + b.Setback <= 0.05)
            {
                return;
            }

            Position from = a.Outward.At(a.Setback).Position, to = b.Outward.At(b.Setback).Position;
            Position[] curve = [.. Enumerable.Range(0, 9).Select(k =>
            {
                double s = k / 8.0;
                return PolylinePath.Lerp(
                    PolylinePath.Lerp(from, junction.Position, s), PolylinePath.Lerp(junction.Position, to, s), s);
            })];

            // On a one-way road there are only the lines between its lanes.
            bool oneWay = a.LanesIn == 0 || a.LanesOut == 0 || b.LanesIn == 0 || b.LanesOut == 0;

            // The curve runs from a to b, so traffic into a's lanes comes along it backwards, on its right.
            if (a.LanesIn == 1 && a.LanesOut == 1 && b.LanesIn == 1 && b.LanesOut == 1)
            {
                Line(curve, 0);
                return;
            }

            if (!oneWay)
            {
                Line(curve, -0.15);
                Line(curve, 0.15);
            }

            for (int lane = 1; lane < Math.Min(a.LanesIn, b.LanesOut); lane++)
            {
                Line(curve, -lane * RoadDimensions.LaneWidth);
            }

            for (int lane = 1; lane < Math.Min(a.LanesOut, b.LanesIn); lane++)
            {
                Line(curve, lane * RoadDimensions.LaneWidth);
            }
        }

        private void DeckSide(IReadOnlyList<Position> edge) =>
            Solids.AddWall(
                Structures, frame, edge, p => p.Z - RoadDimensions.DeckThickness,
                p => Draping.HeightAt(surface, p) + RoadDimensions.KerbLift, RoadColours.Concrete);

        private void Underside(IReadOnlyList<Position> right, IReadOnlyList<Position> left)
        {
            System.Numerics.Vector3 Under(Position p) => frame.ToView(p with { Z = p.Z - RoadDimensions.DeckThickness });
            for (int i = 1; i < right.Count; i++)
            {
                Structures.AddFlatQuad(Under(right[i - 1]), Under(left[i - 1]), Under(left[i]), Under(right[i]), RoadColours.Concrete);
            }
        }

        // Where a road on the ground stands higher than it, the side down to the ground is filled in.
        private void Embankment(IReadOnlyList<Position> edge)
        {
            for (int i = 1; i < edge.Count; i++)
            {
                Position p = edge[i - 1], q = edge[i];
                if (p.Z - surface.HeightAt(p.X, p.Y) > 0.05 || q.Z - surface.HeightAt(q.X, q.Y) > 0.05)
                {
                    Solids.AddWall(
                        Structures, frame, [p, q], point => surface.HeightAt(point.X, point.Y),
                        point => Draping.HeightAt(surface, point) + RoadDimensions.KerbLift, HeightPalette.Earth);
                }
            }
        }

        private void Railing(IReadOnlyList<Position> line)
        {
            var path = new PolylinePath(line);
            int posts = Math.Max(1, (int)Math.Ceiling(path.Length / PostSpacing));
            Position previous = default;
            for (int i = 0; i <= posts; i++)
            {
                PathSample sample = path.At(path.Length * i / posts);
                Position foot = sample.Position with { Z = Draping.HeightAt(surface, sample.Position) + RoadDimensions.KerbLift };
                Solids.AddBox(
                    Structures, frame, foot, sample.Heading, 0.14, 0.14, RoadDimensions.RailingHeight, RoadColours.Rail);
                Position top = foot with { Z = foot.Z + RoadDimensions.RailingHeight - 0.08 };
                if (i > 0)
                {
                    Solids.AddBeam(Structures, frame, previous, top, 0.18, 0.14, RoadColours.Rail);
                }

                previous = top;
            }
        }

        private void Piers(RoadSegmentSnapshot segment, PolylinePath path, double from, double to)
        {
            int count = (int)Math.Ceiling((to - from) / PierSpacing) - 1;
            for (int i = 1; i <= count; i++)
            {
                double at = from + ((to - from) * i / (count + 1));
                PathSample sample = path.At(at);
                Pier(sample.Position, sample.Heading, (path, at), segment.LanesBackward, segment.LanesForward);
            }
        }

        // A pier under the deck, moved along the road if it would stand on another road, or left out.
        private void Pier(
            Position deck, double heading, (PolylinePath Path, double At)? along, int lanesLeft, int lanesRight)
        {
            double leftOuter = RoadDimensions.OuterHalfWidthFor(lanesLeft);
            double rightOuter = RoadDimensions.OuterHalfWidthFor(lanesRight);
            double wider = (leftOuter + rightOuter) / 2;
            foreach (double shift in new[] { 0.0, -5, 5, -9, 9 })
            {
                if (along is { } road)
                {
                    PathSample sample = road.Path.At(road.At + shift);
                    (deck, heading) = (sample.Position, sample.Heading);
                }
                else if (shift != 0)
                {
                    return;
                }

                double ground = surface.HeightAt(deck.X, deck.Y);
                double under = deck.Z - RoadDimensions.DeckThickness;
                if (under - ground < 0.8)
                {
                    return;
                }

                // The middle of the deck, which is off the middle line if one side has more lanes.
                double aside = (leftOuter - rightOuter) / 2;
                Position middle = deck with
                {
                    X = deck.X - (Math.Sin(heading) * aside),
                    Y = deck.Y + (Math.Cos(heading) * aside),
                };
                if (IsOverRoad(middle, wider - RoadDimensions.OuterHalfWidth))
                {
                    continue;
                }

                const double cap = 0.6;
                Solids.AddBox(
                    Structures, frame, middle with { Z = ground - 0.5 }, heading, 1.2, 3.5, under - cap - ground + 0.5,
                    RoadColours.Pier);
                Solids.AddBox(
                    Structures, frame, middle with { Z = under - cap }, heading, 1.6, (wider * 2) - 0.6, cap,
                    RoadColours.Pier);
                return;
            }
        }

        // Whether any road passes below this point of a deck, close enough for a pier to be in its way.
        private bool IsOverRoad(Position deck, double extra)
        {
            foreach (RoadSegmentSnapshot segment in layout.Segments)
            {
                if (!layout.Paths.TryGetValue(segment.Id, out PolylinePath? path))
                {
                    continue;
                }

                double reach = RoadDimensions.OuterHalfWidthFor(Math.Max(segment.LanesForward, segment.LanesBackward))
                    + 2.2 + extra;
                IReadOnlyList<Position> points = path.Points;
                for (int i = 1; i < points.Count; i++)
                {
                    Position a = points[i - 1], b = points[i];
                    double dx = b.X - a.X, dy = b.Y - a.Y, squared = (dx * dx) + (dy * dy);
                    double t = squared > 0 ? Math.Clamp((((deck.X - a.X) * dx) + ((deck.Y - a.Y) * dy)) / squared, 0, 1) : 0;
                    Position near = PolylinePath.Lerp(a, b, t);
                    double ex = near.X - deck.X, ey = near.Y - deck.Y;
                    if ((ex * ex) + (ey * ey) < reach * reach && near.Z < deck.Z - 1.5 && near.Z > surface.HeightAt(near.X, near.Y) - 1)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // The bed, sleepers and rails of a railway in a tunnel, not draped over the ground.
        private void BuriedTrack(PolylinePath path, double from, double to)
        {
            IReadOnlyList<Position> centre = new PolylinePath(path.Slice(from, to)).Resample(surface.CellSize / 4);
            Ribbons.Add(Underground, frame, centre, RoadDimensions.HalfWidthFor(1) * 2, RoadColours.TunnelBed, 0);
            double middle = RoadDimensions.LaneCentre(0);
            IReadOnlyList<Position> Raised(IReadOnlyList<Position> points, double lift) =>
                [.. points.Select(point => point with { Z = point.Z + lift })];
            foreach (double track in (double[])[-middle, middle])
            {
                for (double at = from + 0.4; at + 0.3 < to; at += 1.4)
                {
                    Ribbons.Add(
                        Underground, frame, Raised([path.At(at).Position, path.At(at + 0.3).Position], 0.02), 2.6,
                        RoadColours.Sleeper, track);
                }

                foreach (double rail in (double[])[track - RoadDimensions.HalfGauge, track + RoadDimensions.HalfGauge])
                {
                    Ribbons.Add(Underground, frame, Raised(centre, 0.05), RoadDimensions.TramRailWidth, RoadColours.TramRail, rail);
                }
            }
        }

        // A faint band with dashed edges on the ground (or water) above a tunnel, so its course can be seen.
        private void TunnelTrace(RoadSegmentSnapshot segment, PolylinePath path, double from, double to)
        {
            if (segment.Kind == RoadKindSnapshot.Rail)
            {
                BuriedTrack(path, from, to);
            }

            bool footpath = segment.Kind == RoadKindSnapshot.Footpath;
            double leftWidth = footpath ? RoadDimensions.PavementWidth / 2 : RoadDimensions.HalfWidthFor(segment.LanesBackward);
            double rightWidth = footpath ? leftWidth : RoadDimensions.HalfWidthFor(segment.LanesForward);
            double sunk = surface.Lowest - 100;
            Position[] Sunk(double a, double b) =>
                [.. new PolylinePath(path.Slice(a, b)).Resample(surface.CellSize / 4).Select(p => p with { Z = sunk })];

            Strip(Sunk(from, to), -rightWidth, leftWidth, RoadDimensions.SurfaceLift / 2, RoadColours.TunnelShade, Trace);
            for (double at = from + 2; at + 3 < to; at += 7)
            {
                Position[] dash = Sunk(at, at + 3.5);
                foreach (double offset in new[] { -rightWidth, leftWidth })
                {
                    Strip(dash, offset - 0.25, offset + 0.25, RoadDimensions.SurfaceLift, RoadColours.TunnelTrace, Trace);
                }
            }
        }
    }
}
