using Simulacity.Core.Geometry;

namespace Simulacity.Core.Roads;

// Level crossings (decision 0065).
public sealed partial class RoadNetwork
{
    // Crossings closer than this along a road share their barriers: there is no room to stand between them.
    private const double ZoneGap = 25;

    // The same on track that trams use, which are longer (decision 0073).
    private const double TramZoneGap = 40;

    // How far beyond the tracks nothing pulls out on to a road or leaves it: room for a bus to stand clear.
    private const double PointClearance = 16;

    private (long Version, IReadOnlyList<LevelCrossing> All, Dictionary<SegmentId, TrackZone[]> Zones)? _levels;

    /// <summary>The level crossings, in the order of their railway and how far along it they are.</summary>
    public IReadOnlyList<LevelCrossing> LevelCrossings => Levels().All;

    /// <summary>The stretches of a road that tracks cross, from its start.</summary>
    internal IReadOnlyList<TrackZone> TrackZonesOn(SegmentId road) =>
        _rails > 0 && Levels().Zones.TryGetValue(road, out TrackZone[]? zones) ? zones : [];

    internal bool HasLevelCrossings => _rails > 0 && Levels().All.Count > 0;

    /// <summary>
    /// The place along a road that is nearest a given one and clear of any tracks, where a vehicle or a person may
    /// set off or stop (decision 0065).
    /// </summary>
    internal RoadPoint ClearOfTracks(RoadPoint point)
    {
        foreach (TrackZone zone in TrackZonesOn(point.Segment))
        {
            double low = zone.From - PointClearance, high = zone.To + PointClearance;
            if (point.Offset > low && point.Offset < high)
            {
                double to = point.Offset - low <= high - point.Offset ? low : high;
                return point with { Offset = Math.Clamp(to, 0, LengthOf(point.Segment)) };
            }
        }

        return point;
    }

    private (long Version, IReadOnlyList<LevelCrossing> All, Dictionary<SegmentId, TrackZone[]> Zones) Levels()
    {
        if (_levels is { } known && known.Version == Version)
        {
            return known;
        }

        var all = new List<LevelCrossing>();
        if (_rails > 0)
        {
            foreach (RoadSegment rail in _segments.Values.Where(segment => segment.Kind == RoadKind.Rail).OrderBy(segment => segment.Id.Value))
            {
                IReadOnlyList<Point3> track = PolylineOf(rail.Id);
                var here = new List<LevelCrossing>();
                foreach (SegmentId id in SegmentsIn(
                    track.Min(p => p.X), track.Min(p => p.Y), track.Max(p => p.X), track.Max(p => p.Y)))
                {
                    RoadSegment road = _segments[id];
                    if (road.Kind == RoadKind.Rail)
                    {
                        continue;
                    }

                    foreach (Contact contact in ContactsBetween(PolylineOf(id), track))
                    {
                        here.Add(CrossingAt(road, rail, contact));
                    }
                }

                all.AddRange(here.OrderBy(crossing => crossing.RailAlong).ThenBy(crossing => crossing.Road.Value));
            }
        }

        var zones = new Dictionary<SegmentId, TrackZone[]>();
        foreach (IGrouping<SegmentId, LevelCrossing> road in all.GroupBy(crossing => crossing.Road))
        {
            var merged = new List<TrackZone>();
            double gap = _segments[road.Key].CarriesTrams ? TramZoneGap : ZoneGap;
            foreach (LevelCrossing crossing in road.OrderBy(crossing => crossing.RoadAlong))
            {
                double from = crossing.RoadAlong - crossing.RoadReach, to = crossing.RoadAlong + crossing.RoadReach;
                if (merged.Count > 0 && from - merged[^1].To < gap)
                {
                    merged[^1] = merged[^1] with { To = Math.Max(to, merged[^1].To), Crossings = [.. merged[^1].Crossings, crossing] };
                }
                else
                {
                    merged.Add(new TrackZone(road.Key, from, to, [crossing]));
                }
            }

            zones[road.Key] = [.. merged];
        }

        _levels = (Version, all, zones);
        return _levels.Value;
    }

    /// <summary>Where two lines meet at the same height, as distances along each and the directions there.</summary>
    private readonly record struct Contact(double Along, double Other, Point3 Where, double Heading, double OtherHeading);

    private static List<Contact> ContactsBetween(IReadOnlyList<Point3> a, IReadOnlyList<Point3> b)
    {
        var found = new List<Contact>();
        double[] alongA = PlanDistances(a), alongB = PlanDistances(b);
        double before = 0;
        for (int i = 1; i < a.Count; before += a[i - 1].DistanceTo(a[i]), i++)
        {
            double other = 0;
            for (int j = 1; j < b.Count; other += b[j - 1].DistanceTo(b[j]), j++)
            {
                PlanContact contact = PlanContact.Between(a[i - 1], a[i], b[j - 1], b[j], SnapDistance);
                if (contact.Kind == PlanContactKind.None)
                {
                    continue;
                }

                Point3 where = Lerp(a[i - 1], a[i], contact.T);
                if (Math.Abs(where.Z - Lerp(b[j - 1], b[j], contact.U).Z) > MeetingHeightTolerance)
                {
                    continue;
                }

                double along = before + (contact.T * a[i - 1].DistanceTo(a[i]));
                double otherAlong = other + (contact.U * b[j - 1].DistanceTo(b[j]));
                if (!found.Exists(known => Math.Abs(known.Along - along) < 0.5 && Math.Abs(known.Other - otherAlong) < 0.5))
                {
                    found.Add(new Contact(
                        along, otherAlong, where,
                        Math.Atan2(a[i].Y - a[i - 1].Y, a[i].X - a[i - 1].X),
                        Math.Atan2(b[j].Y - b[j - 1].Y, b[j].X - b[j - 1].X)));
                }
            }
        }

        return found;
    }

    private static double RoadHalfWidth(RoadKind kind, int forward, int backward) => kind == RoadKind.Footpath
        ? 1.5
        : Crossings.PavementOffset(Math.Max(forward, backward)) + 1;

    private static LevelCrossing CrossingAt(RoadSegment road, RoadSegment rail, Contact contact)
    {
        double angle = contact.OtherHeading - contact.Heading;
        double sine = Math.Max(Math.Abs(Math.Sin(angle)), Math.Sin(Roads.LevelCrossing.LeastAngle));
        double cosine = Math.Abs(Math.Cos(angle));
        double half = RoadHalfWidth(road.Kind, road.LanesForward, road.LanesBackward);
        const double track = Roads.LevelCrossing.TrackHalfWidth;
        return new LevelCrossing(
            road.Id, contact.Along, rail.Id, contact.Other, contact.Where,
            (track + (half * cosine)) / sine, (half + (track * cosine)) / sine, half, contact.Heading, contact.OtherHeading);
    }

    /// <summary>
    /// Whether a railway and a road or path that have no node where they meet make level crossings there that
    /// could have been built (decision 0065).
    /// </summary>
    internal bool CrossOnTheLevel(SegmentId one, SegmentId other)
    {
        RoadSegment first = _segments[one], second = _segments[other];
        if ((first.Kind == RoadKind.Rail) == (second.Kind == RoadKind.Rail))
        {
            return false;
        }

        (RoadSegment road, RoadSegment rail) = first.Kind == RoadKind.Rail ? (second, first) : (first, second);
        var piece = new Piece(
            road.Start, road.End, PolylineOf(road.Id), null, road.LanesForward, road.LanesBackward, false, road.Kind,
            road.Pavements, road.HasTram);
        try
        {
            foreach (Contact contact in ContactsBetween(piece.Polyline, PolylineOf(rail.Id)))
            {
                RequireCrossing(piece, contact);
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        return true;
    }

    // Refuses, before anything changes, a new or split road or railway that would make a level crossing that can't be.
    private void CheckLevelCrossings(List<Piece> added, List<(SegmentId Removed, List<Piece> Pieces)> splits)
    {
        if (_rails == 0 && added.TrueForAll(piece => piece.Kind != RoadKind.Rail))
        {
            return;
        }

        HashSet<SegmentId> removed = [.. splits.Select(split => split.Removed)];
        List<Piece> fresh = [.. splits.SelectMany(split => split.Pieces), .. added];
        for (int i = 0; i < fresh.Count; i++)
        {
            Piece piece = fresh[i];
            foreach (SegmentId id in _segments.Keys.OrderBy(id => id.Value))
            {
                if (!removed.Contains(id))
                {
                    RoadSegment segment = _segments[id];
                    Check(piece, new Piece(
                        segment.Start, segment.End, PolylineOf(id), null, segment.LanesForward, segment.LanesBackward, false,
                        segment.Kind, segment.Pavements, segment.HasTram));
                }
            }

            for (int k = i + 1; k < fresh.Count; k++)
            {
                Check(piece, fresh[k]);
            }
        }

        static void Check(Piece a, Piece b)
        {
            if ((a.Kind == RoadKind.Rail) == (b.Kind == RoadKind.Rail))
            {
                return;
            }

            (Piece road, Piece rail) = a.Kind == RoadKind.Rail ? (b, a) : (a, b);
            foreach (Contact contact in ContactsBetween(road.Polyline, rail.Polyline))
            {
                RequireCrossing(road, contact);
            }
        }
    }

    private static void RequireCrossing(Piece road, Contact contact)
    {
        string? why = null;
        double length = PlanDistances(road.Polyline)[^1];
        if (Math.Abs(Math.Sin(contact.OtherHeading - contact.Heading)) < Math.Sin(Roads.LevelCrossing.LeastAngle) - 1e-9)
        {
            why = "they have to cross at 30 degrees or more";
        }
        else
        {
            bool trams = road.Kind == RoadKind.Tramway || road.HasTram;
            double clear = road.Kind == RoadKind.Footpath
                ? (Roads.LevelCrossing.TrackHalfWidth * 2) + 2
                : trams ? Roads.LevelCrossing.TramClearance : Roads.LevelCrossing.RoadClearance;
            if (contact.Along < clear - SnapDistance || length - contact.Along < clear - SnapDistance)
            {
                why = FormattableString.Invariant(
                    $"a level crossing needs {clear:0} m of {(road.Kind == RoadKind.Footpath ? "footpath" : trams ? "tram track" : "road")} each side of it, clear of ends and junctions");
            }
        }

        if (why is not null)
        {
            throw new ArgumentException(
                $"A road or path can't meet a railway at the same height near {contact.Where}: {why}. Move it, or take one over or under the other.");
        }
    }
}
