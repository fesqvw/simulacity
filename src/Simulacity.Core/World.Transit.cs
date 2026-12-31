using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Core;

// Stops and lines (decision 0050).
public sealed partial class World
{
    /// <summary>Room left between a stop and where a junction begins, or its road's end: a bus and a little more.</summary>
    public const double StopClearance = AgentOptions.DefaultBusLength + 2;

    /// <summary>How clear of a level crossing's tracks a bus stop is, in metres.</summary>
    public const double StopClearOfTracks = 16;

    /// <summary>
    /// Room left behind a tram stop, against the way it serves, to where a junction begins or its road ends: a tram
    /// standing there is then clear of it.
    /// </summary>
    public const double TramStopClearance = AgentOptions.DefaultTramLength + 2;

    /// <summary>The farthest a station is from the pavement or footpath it is reached from, in metres.</summary>
    public const double StationReach = 100;

    // How far off the middle of the line, on the side a track is on, the middle of a platform is.
    private const double PlatformAside = 4.5;

    // How far the height of a station's track may vary and still count as level.
    private const double LevelTolerance = 0.5;

    // And ahead of it, where only its front comes.
    private const double TramStopAhead = 2;

    private TransitRegistry? _transit;

    /// <summary>The stops and lines.</summary>
    public TransitRegistry Transit => _transit ??= new TransitRegistry(this);

    /// <summary>Goes up whenever a stop or a line is added, moved or removed.</summary>
    public long TransitVersion => Transit.Version;

    /// <summary>
    /// Adds a stop beside a road, or with <paramref name="both"/> a pair facing each other. A stop is on a road on
    /// the ground, clear of its junctions and ends by the length of a bus. A tram stop is on a road with track or a
    /// tramway, with the length of a tram clear behind it, as the tram stands in its lane.
    /// </summary>
    /// <returns>The stops added, the one for <paramref name="forward"/> first.</returns>
    /// <exception cref="ArgumentException">The stop can't be there, or the name is taken. Nothing is changed.</exception>
    public IReadOnlyList<Stop> AddStop(string name, RoadPoint at, bool forward, TransitMode mode = TransitMode.Bus, bool both = false)
    {
        CheckName(name);
        if (Transit.Named(name).Count > 0)
        {
            throw new ArgumentException($"There is already a stop called {name}.");
        }

        if (!Roads.ContainsSegment(at.Segment))
        {
            throw new ArgumentException($"There is no road {at.Segment}.");
        }

        // NaN would pass every check of how far along it is.
        if (!(at.Offset >= 0 && at.Offset <= Roads.LengthOf(at.Segment)))
        {
            throw new ArgumentException($"That place is off the ends of road {at.Segment}.");
        }

        RoadSegment segment = Roads.GetSegment(at.Segment);
        if (IsStation(mode))
        {
            if (PlatformProblem(at, mode) is { } problem)
            {
                throw new ArgumentException(problem);
            }

            foreach (bool way in both ? [forward, !forward] : (bool[])[forward])
            {
                if (EntranceOf(at, way) is null)
                {
                    throw new ArgumentException(NoWayIn);
                }
            }

            Stop Platform(bool way) => Transit.Add(name, at with { OnLeft = !way }, way, mode);
            return both ? [Platform(forward), Platform(!forward)] : [Platform(forward)];
        }

        if (RoadStopProblem(at, forward, mode, both) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        // The side of the road that is on a vehicle's right, so that it needn't cross to pull out.
        Stop Add(bool way) => Transit.Add(name, at with { OnLeft = !way }, way, mode);
        return both ? [Add(forward), Add(!forward)] : [Add(forward)];
    }

    private static readonly string NoWayIn = FormattableString.Invariant(
        $"There is no pavement or footpath within {StationReach:0} m to get to the station from.");

    // How far a stop may be past a limit and still be at it: splitting its road works its place out again.
    private const double Rounding = 1e-6;

    /// <summary>
    /// Why a stop that is there now couldn't be added as things are, or <see langword="null"/> if it could. Later
    /// edits can bring that about, and the lines that call at it are then suspended (decision 0075).
    /// </summary>
    internal string? StopProblem(Stop stop)
    {
        if (!IsStation(stop.Mode))
        {
            return RoadStopProblem(stop.At, stop.Forward, stop.Mode, both: false);
        }

        return PlatformProblem(stop.At, stop.Mode) ?? (EntranceOf(stop.At, stop.Forward) is null ? NoWayIn : null);
    }

    // The rules for a bus or tram stop on a road that exists, for adding one and for whether one can still be used.
    private string? RoadStopProblem(RoadPoint at, bool forward, TransitMode mode, bool both)
    {
        RoadSegment segment = Roads.GetSegment(at.Segment);
        if (mode == TransitMode.Tram)
        {
            if (!segment.CarriesTrams)
            {
                return $"A tram stop needs track: road {at.Segment} has none.";
            }
        }
        else if (segment.Kind != RoadKind.Road)
        {
            string instead = segment.Kind switch
            {
                RoadKind.Tramway => "tramway",
                RoadKind.Rail => "railway",
                _ => "footpath",
            };
            return $"A stop needs a road, not a {instead}.";
        }

        // A tram halts in its lane, so one that has just gone over the tracks needs all its length beyond them.
        double Beyond(bool way) => mode == TransitMode.Tram && (both || way == forward) ? TramStopClearance : StopClearOfTracks;
        if (Roads.TrackZonesOn(at.Segment).Any(zone => at.Offset > zone.From - Beyond(false) + Rounding
            && at.Offset < zone.To + Beyond(true) - Rounding))
        {
            return FormattableString.Invariant(
                $"A stop has to be {StopClearOfTracks:0} m or more clear of the tracks of a level crossing, and a tram stop {TramStopClearance:0} m or more beyond them.");
        }

        if (!segment.CanDrive(forward) || (both && !segment.CanDrive(!forward)))
        {
            return both
                ? $"Road {at.Segment} is one-way, so it takes one stop, facing the way it goes."
                : $"Road {at.Segment} is one-way the other way, so nothing would pass the stop.";
        }

        double length = Roads.LengthOf(at.Segment);
        double Junctions(bool atStart) => Junction.At(Roads, atStart ? segment.Start : segment.End)
            ?.StopDistance(new JunctionArm(at.Segment, atStart), AgentOptions.DefaultJunctionRadius) ?? 0;

        // A tram needs its length behind it, whichever way that is; with a stop each way, at both ends.
        double Clearance(bool atStart) => Junctions(atStart) + (mode != TransitMode.Tram ? StopClearance
            : both || atStart == forward ? TramStopClearance : TramStopAhead);
        double low = Clearance(true), high = length - Clearance(false);
        if (at.Offset < low - Rounding || at.Offset > high + Rounding)
        {
            return low > high
                ? FormattableString.Invariant($"Road {at.Segment} is too short for a stop: it is {length:0.#} m and needs {low + length - high:0.#}.")
                : FormattableString.Invariant($"A stop on road {at.Segment} has to be {low:0.#} to {high:0.#} m along it, clear of its ends; this is {at.Offset:0.#} m.");
        }

        Point3 where = Polyline.SampleAt(Roads.PolylineOf(at.Segment), at.Offset).Position;
        if (RoadProfile.LevelAt(Land, where) != RoadLevel.Ground)
        {
            return "A stop can't be on a bridge or in a tunnel yet.";
        }

        return null;
    }

    /// <summary>Whether a mode's stops are stations, on the railway and reached on foot from the street.</summary>
    public static bool IsStation(TransitMode mode) => mode is TransitMode.Train or TransitMode.Metro;

    /// <summary>How long a station's platforms are for a mode, which is as long as its trains, in metres.</summary>
    public static double PlatformLength(TransitMode mode) =>
        mode == TransitMode.Metro ? AgentOptions.DefaultMetroLength : AgentOptions.DefaultTrainLength;

    /// <summary>Whether a place on a segment is underground, where a station is a metro station unless said otherwise.</summary>
    public bool IsUnderground(RoadPoint at)
    {
        Point3 point = Polyline.SampleAt(Roads.PolylineOf(at.Segment), at.Offset).Position;
        return Land.TryGetGroundElevation(point, out double ground) && point.Z < ground - 1;
    }

    /// <summary>
    /// Why a station's platform can't be at a place on the railway, or <see langword="null"/> if it can: it is
    /// all on one segment, level, and clear of the segment's ends.
    /// </summary>
    internal string? PlatformProblem(RoadPoint at, TransitMode mode)
    {
        if (!Roads.ContainsSegment(at.Segment) || Roads.GetSegment(at.Segment).Kind != RoadKind.Rail)
        {
            return "A station needs a railway.";
        }

        double length = Roads.LengthOf(at.Segment), half = PlatformLength(mode) / 2;
        double low = half + RailMover.Foul, high = length - low;
        if (at.Offset < low || at.Offset > high)
        {
            return low > high
                ? FormattableString.Invariant($"Railway {at.Segment} is too short for a station: it is {length:0.#} m and needs {2 * low:0.#}.")
                : FormattableString.Invariant($"A station on railway {at.Segment} has to be {low:0.#} to {high:0.#} m along it, clear of its ends; this is {at.Offset:0.#} m.");
        }

        if (Roads.LevelCrossings.Any(crossing => crossing.Rail == at.Segment
            && Math.Abs(crossing.RailAlong - at.Offset) < half + crossing.RailReach + RailMover.Foul))
        {
            return "A station can't be on a level crossing: move it clear of the road.";
        }

        IReadOnlyList<Point3> line = Roads.PolylineOf(at.Segment);
        double[] heights = [.. Enumerable.Range(0, 9).Select(k => Polyline.SampleAt(line, at.Offset + (half * (k - 4) / 4)).Position.Z)];
        return heights.Max() - heights.Min() > LevelTolerance ? "A station has to be on level track." : null;
    }

    /// <summary>The middle of the platform a stop's trains call at, beside their track.</summary>
    public Point3 PlatformOf(Stop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        return PlatformAt(stop.At, stop.Forward);
    }

    private Point3 PlatformAt(RoadPoint at, bool forward)
    {
        PolylineSample there = Polyline.SampleAt(Roads.PolylineOf(at.Segment), at.Offset);
        double heading = there.Heading + (forward ? 0 : Math.PI);
        return new Point3(
            there.Position.X + (Math.Sin(heading) * PlatformAside), there.Position.Y - (Math.Cos(heading) * PlatformAside),
            there.Position.Z);
    }

    /// <summary>
    /// The place on the nearest pavement or footpath that a station is reached from, or <see langword="null"/> if
    /// there is none within <see cref="StationReach"/>. It is worked out when asked.
    /// </summary>
    public RoadPoint? EntranceOf(Stop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        return EntranceOf(stop.At, stop.Forward);
    }

    private RoadPoint? EntranceOf(RoadPoint at, bool forward)
    {
        Point3 platform = PlatformAt(at, forward);
        return BuildingRules.NearestPoint(Land, Roads, platform.X, platform.Y, StationReach, TravelModes.Foot);
    }

    /// <summary>Removes the stops with a name. Lines that used them are suspended.</summary>
    /// <returns>How many there were.</returns>
    public int RemoveStop(string name)
    {
        IReadOnlyList<Stop> stops = Transit.Named(name);
        foreach (Stop stop in stops)
        {
            Transit.Remove(stop.Id);
        }

        return stops.Count;
    }

    /// <summary>
    /// Adds a line along stops given by name. Where a name has a stop each way, the ones that make the line
    /// shortest are taken, and the way back of a return line uses the others.
    /// </summary>
    /// <exception cref="ArgumentException">There is no such stop, or no way along them. Nothing is changed.</exception>
    public Line AddLine(
        string name, TransitMode mode, IReadOnlyList<string> stops, LineShape shape = LineShape.OneWay,
        double intervalSeconds = 300, int capacity = 70)
    {
        ArgumentNullException.ThrowIfNull(stops);
        CheckName(name);
        if (Transit.LineNamed(name) is not null)
        {
            throw new ArgumentException($"There is already a line called {name}.");
        }

        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentException("There is no such kind of line.");
        }

        if (!double.IsFinite(intervalSeconds) || intervalSeconds < 10)
        {
            throw new ArgumentException("A line's interval is at least 10 seconds.");
        }

        if (capacity < 1)
        {
            throw new ArgumentException("A line's vehicles hold at least one person.");
        }

        if (stops.Count < 2)
        {
            throw new ArgumentException("A line needs two stops or more.");
        }

        List<IReadOnlyList<Stop>> platforms = [];
        foreach (string stop in stops)
        {
            IReadOnlyList<Stop> named = [.. Transit.Named(stop).Where(s => s.Mode == mode)];
            if (named.Count == 0)
            {
                throw new ArgumentException(Transit.Named(stop).Count > 0
                    ? $"{stop} is not a {ModeName(mode)} stop."
                    : $"There is no stop called {stop}.");
            }

            if (platforms.Count > 0 && platforms[^1].Any(s => s.Name == named[0].Name))
            {
                throw new ArgumentException($"A line can't stop at {named[0].Name} twice in a row.");
            }

            platforms.Add(named);
        }

        if (shape == LineShape.Loop)
        {
            if (platforms[0][0].Name == platforms[^1][0].Name)
            {
                platforms.RemoveAt(platforms.Count - 1); // Said twice to close the loop.
            }

            platforms.Add(platforms[0]);
        }

        IReadOnlyList<Stop> there = Shortest(platforms, shape == LineShape.Loop);
        List<IReadOnlyList<StopId>> patterns = [[.. there.Select(s => s.Id)]];
        if (shape == LineShape.Return)
        {
            List<Stop> back = [.. platforms.Zip(there, (both, used) => both.FirstOrDefault(s => s.Id != used.Id) ?? used).Reverse()];
            for (int i = 1; i < back.Count; i++)
            {
                if (TransitRouting.Leg(Roads, back[i - 1], back[i]) is null)
                {
                    throw new ArgumentException($"There is no way by {WayBy(mode)} back from {back[i - 1].Name} to {back[i].Name}.");
                }
            }

            patterns.Add([.. back.Select(s => s.Id)]);
        }

        foreach (Stop stop in patterns.SelectMany(pattern => pattern).Select(id => Transit.Find(id)!))
        {
            if (StopProblem(stop) is { } problem)
            {
                throw new ArgumentException($"No line can call at {stop.Name} as things are. {problem}");
            }
        }

        return Transit.Add(name, mode, patterns, intervalSeconds, capacity);
    }

    /// <summary>Removes a line.</summary>
    /// <returns><see langword="false"/> if there is no such line.</returns>
    public bool RemoveLine(string name)
    {
        if (Transit.LineNamed(name) is not { } line)
        {
            return false;
        }

        Transit.Remove(line.Id);
        return true;
    }

    // One stop for each place, making the way along them shortest. A loop ends at the stop it starts at.
    private IReadOnlyList<Stop> Shortest(List<IReadOnlyList<Stop>> places, bool loop)
    {
        (double Metres, List<Stop> Stops)? best = null;
        foreach (Stop[] starts in loop ? places[0].Select(s => new[] { s }) : [[.. places[0]]])
        {
            var ways = starts.Select(s => (Metres: 0.0, Stops: new List<Stop> { s })).ToList();
            for (int i = 1; i < places.Count; i++)
            {
                IEnumerable<Stop> options = loop && i == places.Count - 1 ? starts : places[i];
                var onward = new List<(double Metres, List<Stop> Stops)>();
                foreach (Stop to in options)
                {
                    (double Metres, List<Stop> Stops)? nearest = null;
                    foreach ((double metres, List<Stop> stops) in ways)
                    {
                        if (TransitRouting.Leg(Roads, stops[^1], to) is { } leg
                            && (nearest is not { } n || metres + leg.Metres < n.Metres))
                        {
                            nearest = (metres + leg.Metres, [.. stops, to]);
                        }
                    }

                    if (nearest is { } found)
                    {
                        onward.Add(found);
                    }
                }

                if (onward.Count == 0)
                {
                    ways = onward;
                    if (!loop)
                    {
                        throw new ArgumentException(
                            $"There is no way by {WayBy(places[0][0].Mode)} from {places[i - 1][0].Name} to {places[i][0].Name}.");
                    }

                    break;
                }

                ways = onward;
            }

            foreach ((double Metres, List<Stop> Stops) way in ways)
            {
                if (best is not { } known || way.Metres < known.Metres)
                {
                    best = way;
                }
            }
        }

        return best?.Stops ?? throw new ArgumentException($"There is no way by {WayBy(places[0][0].Mode)} round those stops.");
    }

    private static string ModeName(TransitMode mode) => mode.ToString().ToLowerInvariant();

    internal static string WayBy(TransitMode mode) => mode switch
    {
        TransitMode.Bus => "road",
        TransitMode.Tram => "track",
        _ => "railway",
    };

    // Names are single words in commands, which also use return, loop and option=value.
    private static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(c => char.IsWhiteSpace(c) || c is '=' or '#' or '"')
            || name.ToUpperInvariant() is "RETURN" or "LOOP" or "BOTH")
        {
            throw new ArgumentException($"A name is one word, not {name}.");
        }
    }
}
