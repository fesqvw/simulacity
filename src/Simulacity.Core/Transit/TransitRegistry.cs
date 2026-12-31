using Simulacity.Core.Roads;

namespace Simulacity.Core.Transit;

/// <summary>
/// The city's stops and lines. A stop follows its road when that is split, and goes when its road does.
/// </summary>
/// <remarks>Change it through <see cref="World"/>, which keeps the rules.</remarks>
public sealed class TransitRegistry
{
    private readonly RoadNetwork _roads;
    private readonly SortedDictionary<int, Stop> _stops = [];
    private readonly SortedDictionary<int, Line> _lines = [];
    private readonly Dictionary<LineId, LineCheck> _checks = [];
    private long _version;
    private long _followed = -1;
    private (long Roads, long Land, long Transit) _checked;
    private int _nextStop = 1;
    private int _nextLine = 1;

    private readonly World _world;

    internal TransitRegistry(World world)
    {
        _world = world;
        _roads = world.Roads;
    }

    /// <summary>The stops, in ID order.</summary>
    public IReadOnlyCollection<Stop> Stops
    {
        get
        {
            Follow();
            return _stops.Values;
        }
    }

    /// <summary>The lines, in ID order.</summary>
    public IReadOnlyCollection<Line> Lines => _lines.Values;

    /// <summary>Goes up whenever a stop or a line is added, moved or removed.</summary>
    public long Version
    {
        get
        {
            Follow();
            return _version;
        }
    }

    /// <summary>The stop with an ID, or <see langword="null"/> if it is gone.</summary>
    public Stop? Find(StopId id)
    {
        Follow();
        return _stops.GetValueOrDefault(id.Value);
    }

    /// <summary>The line with an ID, or <see langword="null"/> if it is gone.</summary>
    public Line? Find(LineId id) => _lines.GetValueOrDefault(id.Value);

    /// <summary>The stops with a name, ignoring case: none, one, or a pair.</summary>
    public IReadOnlyList<Stop> Named(string name) =>
        [.. Stops.Where(stop => string.Equals(stop.Name, name, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The line with a name, ignoring case, or <see langword="null"/>.</summary>
    public Line? LineNamed(string name) =>
        _lines.Values.FirstOrDefault(line => string.Equals(line.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The legs of a line on the roads and ground as they are, or why it can't be run.</summary>
    public LineCheck Check(Line line)
    {
        ArgumentNullException.ThrowIfNull(line);
        (long, long, long) now = (_roads.Version, _world.LandVersion, Version);
        if (_checked != now)
        {
            _checks.Clear();
            _checked = now;
        }

        if (!_checks.TryGetValue(line.Id, out LineCheck? check))
        {
            _checks[line.Id] = check = Work(line);
        }

        return check;
    }

    internal Stop Add(string name, RoadPoint at, bool forward, TransitMode mode)
    {
        var stop = new Stop(new StopId(_nextStop++), name, at, forward, mode);
        _stops.Add(stop.Id.Value, stop);
        _version++;
        return stop;
    }

    internal Line Add(
        string name, TransitMode mode, IReadOnlyList<IReadOnlyList<StopId>> patterns, double interval, int capacity)
    {
        var line = new Line(new LineId(_nextLine++), name, mode, patterns, interval, capacity);
        _lines.Add(line.Id.Value, line);
        _version++;
        return line;
    }

    internal void Remove(StopId id)
    {
        if (_stops.Remove(id.Value))
        {
            _version++;
        }
    }

    internal void Remove(LineId id)
    {
        if (_lines.Remove(id.Value))
        {
            _version++;
        }
    }

    private LineCheck Work(Line line)
    {
        var patterns = new List<IReadOnlyList<LineLeg>>();
        foreach (IReadOnlyList<StopId> pattern in line.Patterns)
        {
            var legs = new List<LineLeg>();
            foreach (StopId id in pattern)
            {
                if (Find(id) is not { } stop)
                {
                    return new LineCheck("a stop has been removed", []);
                }

                // Edits since it was added may have left a stop where it couldn't be added now (decision 0075).
                if (_world.StopProblem(stop) is { } problem)
                {
                    return new LineCheck(
                        World.IsStation(stop.Mode) && _world.PlatformProblem(stop.At, stop.Mode) is not null
                            ? "a station no longer fits its track"
                            : $"stop {stop.Name} can't be used where it is now ({problem.TrimEnd('.')})", []);
                }
            }

            for (int i = 1; i < pattern.Count; i++)
            {
                Stop from = Find(pattern[i - 1])!, to = Find(pattern[i])!;
                if (TransitRouting.Leg(_roads, from, to) is not { } leg)
                {
                    return new LineCheck(
                        $"there is no way by {World.WayBy(line.Mode)} from {from.Name} to {to.Name}", []);
                }

                legs.Add(leg);
            }

            patterns.Add(legs);
        }

        return new LineCheck(null, patterns);
    }

    private void Follow()
    {
        if (_followed == _roads.Version)
        {
            return;
        }

        _followed = _roads.Version;
        foreach (Stop stop in _stops.Values.Where(s => !_roads.ContainsSegment(s.At.Segment)).ToList())
        {
            if (stop.At.FollowedIn(_roads) is { } at)
            {
                _stops[stop.Id.Value] = stop with { At = at };
            }
            else
            {
                _stops.Remove(stop.Id.Value);
            }

            _version++;
        }
    }
}
