using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Core;

// Stops and lines (decision 0050).
public sealed partial class World
{
    /// <summary>Room left between a stop and where a junction begins, or its road's end: a bus and a little more.</summary>
    public const double StopClearance = AgentOptions.DefaultBusLength + 2;

    /// <summary>
    /// Room left behind a tram stop, against the way it serves, to where a junction begins or its road ends: a tram
    /// standing there is then clear of it.
    /// </summary>
    public const double TramStopClearance = AgentOptions.DefaultTramLength + 2;

    // And ahead of it, where only its front comes.
    private const double TramStopAhead = 2;

    private TransitRegistry? _transit;

    /// <summary>The stops and lines.</summary>
    public TransitRegistry Transit => _transit ??= new TransitRegistry(Roads);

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

        RoadSegment segment = Roads.GetSegment(at.Segment);
        if (mode == TransitMode.Tram)
        {
            if (!segment.CarriesTrams)
            {
                throw new ArgumentException($"A tram stop needs track: road {at.Segment} has none.");
            }
        }
        else if (segment.Kind != RoadKind.Road)
        {
            throw new ArgumentException($"A stop needs a road, not a {(segment.Kind == RoadKind.Tramway ? "tramway" : "footpath")}.");
        }

        double length = Roads.LengthOf(at.Segment);
        double Junctions(bool atStart) => Junction.At(Roads, atStart ? segment.Start : segment.End)
            ?.StopDistance(new JunctionArm(at.Segment, atStart), AgentOptions.DefaultJunctionRadius) ?? 0;

        // A tram needs its length behind it, whichever way that is; with a stop each way, at both ends.
        double Clearance(bool atStart) => Junctions(atStart) + (mode != TransitMode.Tram ? StopClearance
            : both || atStart == forward ? TramStopClearance : TramStopAhead);
        double low = Clearance(true), high = length - Clearance(false);
        if (at.Offset < low || at.Offset > high)
        {
            throw new ArgumentException(low > high
                ? FormattableString.Invariant($"Road {at.Segment} is too short for a stop: it is {length:0.#} m and needs {low + length - high:0.#}.")
                : FormattableString.Invariant($"A stop on road {at.Segment} has to be {low:0.#} to {high:0.#} m along it, clear of its ends; this is {at.Offset:0.#} m."));
        }

        Point3 where = Polyline.SampleAt(Roads.PolylineOf(at.Segment), at.Offset).Position;
        if (RoadProfile.LevelAt(Land, where) != RoadLevel.Ground)
        {
            throw new ArgumentException("A stop can't be on a bridge or in a tunnel yet.");
        }

        // The side of the road that is on a vehicle's right, so that it needn't cross to pull out.
        Stop Add(bool way) => Transit.Add(name, at with { OnLeft = !way }, way, mode);
        return both ? [Add(forward), Add(!forward)] : [Add(forward)];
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

        if (mode is not (TransitMode.Bus or TransitMode.Tram))
        {
            throw new ArgumentException("Only bus and tram lines can run so far.");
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

    private static string ModeName(TransitMode mode) => mode == TransitMode.Tram ? "tram" : "bus";

    private static string WayBy(TransitMode mode) => mode == TransitMode.Tram ? "track" : "road";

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
