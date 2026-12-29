using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Transit;

/// <summary>
/// Runs the lines (decision 0050): sends vehicles off at intervals, holds them at stops and takes them away at the
/// end. It owns the agents of its vehicles.
/// </summary>
public sealed partial class TransitSystem
{
    /// <summary>How long a vehicle waits at a stop, in seconds, with nobody getting on or off.</summary>
    public const double DwellSeconds = 5;

    // How long a train may stand short of a station before it is taken off.
    private const double TrainPatienceSeconds = 600;

    // How near a vehicle has to be to a stop's place to be at it.
    private const double AtStop = 0.5;

    private readonly World _world;
    private readonly AgentTechnique _technique;
    private readonly List<Run> _runs = [];
    private readonly RailMover _rail;

    // When the next vehicle of each pattern is due, and when the last one left each of its stops.
    private readonly Dictionary<(LineId Line, int Pattern), double> _due = [];
    private readonly Dictionary<(LineId Line, int Pattern, int Stop), double> _left = [];
    private readonly Dictionary<LineId, int> _departures = [];

    internal TransitSystem(World world, AgentTechnique technique)
    {
        _world = world;
        _technique = technique;
        _rail = new RailMover(world, technique);
    }

    /// <summary>The trains, which the technique doesn't know of (decision 0051).</summary>
    public IEnumerable<Agent> Trains => _rail.Trains.Select(train => train.Agent);

    internal RailMover Rail => _rail;

    /// <summary>The vehicles on the lines, in the order they were sent off.</summary>
    public IReadOnlyList<Agent> Vehicles => [.. _runs.Select(run => run.Agent)];

    /// <summary>Whether an agent is a line's vehicle, which nothing else may send or remove.</summary>
    public bool Owns(Agent agent) => _runs.Exists(run => run.Agent == agent);

    /// <summary>The stop a line's vehicle is at or on its way to, or <see langword="null"/> for another agent.</summary>
    public Stop? StopOf(Agent agent) =>
        _runs.Find(run => run.Agent == agent) is { } run && _world.Transit.Find(run.Line) is { } line
            ? _world.Transit.Find(line.Patterns[run.Pattern][run.Stop])
            : null;

    /// <summary>How many vehicles have been sent off on a line.</summary>
    public int DeparturesOf(LineId line) => _departures.GetValueOrDefault(line);

    /// <summary>The most vehicles a line has at once.</summary>
    public int FleetOf(Line line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return (int)Math.Ceiling(2 * _world.Transit.Check(line).RoundTripSeconds / line.IntervalSeconds) + 1;
    }

    /// <summary>The station whose stairs or passages someone is on, if they are.</summary>
    public Stop? StationOf(Agent agent) =>
        agent.Trip is { Stairs: { } stairs } ? _world.Transit.Find(stairs.Station) : null;

    /// <summary>
    /// The line a train is drawn along, from some way behind its back to its front, and how far along that its front
    /// is; or <see langword="null"/> for another agent.
    /// </summary>
    public (IReadOnlyList<Point3> Path, double Front)? TrackOf(Agent agent, double behind)
    {
        if (_runs.Find(run => run.Agent == agent)?.Train is not { } train || !_rail.IsValid(train))
        {
            return null;
        }

        double from = Math.Max(0, train.Back - behind);
        var path = new List<Point3> { train.SampleAt(_world.Roads, from).Position };
        foreach (TrackStep step in train.Path)
        {
            double end = step.Start + step.Length;
            if (end <= from || step.Start >= train.Front)
            {
                continue;
            }

            IReadOnlyList<Point3> points = _world.Roads.PolylineOf(step.Segment);
            double along = step.Start;
            for (int k = 1; k < points.Count; k++)
            {
                int corner = step.Forward ? k : points.Count - 1 - k;
                along += points[corner].DistanceTo(points[step.Forward ? corner - 1 : corner + 1]);
                if (along > from + 1e-3 && along < train.Front - 1e-3)
                {
                    path.Add(points[corner]);
                }
            }
        }

        path.Add(train.SampleAt(_world.Roads, train.Front).Position);
        double length = 0;
        for (int i = 1; i < path.Count; i++)
        {
            length += path[i - 1].DistanceTo(path[i]);
        }

        return (path, length);
    }

    /// <summary>
    /// Takes away the vehicles of lines that have gone or can't be run, which the commands do at once after a change.
    /// </summary>
    public void Tidy()
    {
        for (int i = _runs.Count - 1; i >= 0; i--)
        {
            if (_world.Transit.Find(_runs[i].Line) is not { } line || _world.Transit.Check(line).Suspended is not null
                || (_runs[i].Train is { } train && !_rail.IsValid(train)))
            {
                Remove(i);
            }
        }

        Prune();
    }

    /// <summary>Advances the lines to a time, the last step having taken <paramref name="deltaSeconds"/>.</summary>
    internal void Update(double time, double deltaSeconds)
    {
        Tidy();
        StepPassengers(time, deltaSeconds);
        _rail.Step(deltaSeconds);
        Serve(time, deltaSeconds);
        PlaceRiders();
        foreach (Line line in _world.Transit.Lines)
        {
            Dispatch(line, time);
        }
    }

    private void Serve(double time, double deltaSeconds)
    {
        for (int i = 0; i < _runs.Count; i++)
        {
            Run run = _runs[i];
            Agent agent = run.Agent;
            Line line = _world.Transit.Find(run.Line)!;
            IReadOnlyList<StopId> pattern = line.Patterns[run.Pattern];
            if (agent.IsAtStop)
            {
                Board(run, line, time);
                run.Dwell -= deltaSeconds;
                if (run.Dwell > 1e-9)
                {
                    continue;
                }

                if (run.Stop + 1 >= pattern.Count)
                {
                    Remove(i--);
                    continue;
                }

                // Not on the heels of the one before. One standing in its lane would hold up the road, so doesn't wait.
                (LineId, int, int) key = (line.Id, run.Pattern, run.Stop);
                if (!agent.HaltsInLane && _left.TryGetValue(key, out double last) && time - last < line.IntervalSeconds / 2)
                {
                    continue;
                }

                if (!Depart(run, pattern))
                {
                    Remove(i--);
                    continue;
                }

                LeaveBehind(run, line, pattern[run.Stop]);
                agent.IsAtStop = false;
                run.Stop++;
                _left[key] = time;
            }
            else if (run.Train is { } train)
            {
                if (train.IsAtTarget)
                {
                    CallAt(run, line, _world.Transit.Find(pattern[run.Stop])!, time);
                }
                else if (train.Standing > TrainPatienceSeconds)
                {
                    agent.GaveUp = true;
                    Remove(i--); // Trains can only stand for ever round a ring of them.
                }
            }
            else if (agent.HaltsInLane && agent.State == AgentState.Travelling && !agent.GaveUp)
            {
                if (agent is { IsHalted: true, IsPullingOut: false })
                {
                    CallAt(run, line, _world.Transit.Find(pattern[run.Stop])!, time);
                }
            }
            else if (agent.State != AgentState.Travelling || agent.GaveUp)
            {
                Stop at = _world.Transit.Find(pattern[run.Stop])!;
                if (!agent.HaltsInLane && agent.State == AgentState.Arrived && agent.At is { } point && point.Segment == at.At.Segment
                    && Math.Abs(point.Offset - at.At.Offset) < AtStop)
                {
                    CallAt(run, line, at, time);
                }
                else
                {
                    Remove(i--); // It gave up in a jam, or the roads changed under it.
                }
            }
        }
    }

    private void CallAt(Run run, Line line, Stop at, double time)
    {
        run.Agent.IsAtStop = true;
        run.LastStop = at.Id;
        run.Dwell = DwellSeconds;
        run.Boarding = 0;
        Alight(run, at, time);
        Board(run, line, time);
    }

    // Sends a vehicle that has waited its time at a stop on to the next.
    private bool Depart(Run run, IReadOnlyList<StopId> pattern)
    {
        if (run.Train is { } train)
        {
            train.Target = run.Targets![run.Stop + 1];
            run.Agent.IsAtStop = false;
            return true;
        }

        Stop from = _world.Transit.Find(pattern[run.Stop])!, to = _world.Transit.Find(pattern[run.Stop + 1])!;
        return run.Agent.HaltsInLane
            ? _technique.DriveOn(_world, run.Agent, to.At, to.Forward)
            : _technique.Drive(_world, run.Agent, from.Forward, to.At, to.Forward);
    }

    // A tram has its first stop to halt at before it is on the road: it pulls on to its track towards the next one,
    // and stands.
    private bool SetOffToHalt(Agent agent, Stop first, Stop second)
    {
        if (!_technique.Drive(_world, agent, first.Forward, second.At, second.Forward))
        {
            return false;
        }

        agent.IsHalted = true;
        return true;
    }

    private void Dispatch(Line line, double time)
    {
        if (_world.Transit.Check(line).Suspended is not null)
        {
            return;
        }

        int fleet = FleetOf(line);
        for (int pattern = 0; pattern < line.Patterns.Count; pattern++)
        {
            if (_due.TryGetValue((line.Id, pattern), out double due) && time < due - 1e-9)
            {
                continue;
            }

            _due[(line.Id, pattern)] = time + line.IntervalSeconds;

            // Not while the one before is still waiting to leave the first stop, or there are enough of them.
            if (_runs.Exists(run => run.Line == line.Id && run.Pattern == pattern && run.Stop == 0)
                || _runs.Count(run => run.Line == line.Id) >= fleet)
            {
                continue;
            }

            if (World.IsStation(line.Mode))
            {
                SendTrain(line, pattern);
                continue;
            }

            Stop first = _world.Transit.Find(line.Patterns[pattern][0])!;
            Agent agent = _technique.AddLineVehicle(_world, first.At, first.Forward, line);
            if (agent.HaltsInLane && !SetOffToHalt(agent, first, _world.Transit.Find(line.Patterns[pattern][1])!))
            {
                _technique.RemoveAgent(agent);
                continue;
            }

            _runs.Add(new Run(agent, line.Id, pattern) { Dwell = DwellSeconds, LastStop = first.Id });
            _departures[line.Id] = _departures.GetValueOrDefault(line.Id) + 1;
        }
    }

    // Puts a train at the first station of a pattern, unless the track there is taken; then the next step tries again.
    private void SendTrain(Line line, int pattern)
    {
        (List<TrackStep> path, List<double> targets) = TrackAlong(line, pattern);
        Agent agent = _technique.NewTrain(AgentKind.Train);
        agent.Length = World.PlatformLength(line.Mode);
        agent.Line = line.Id;
        agent.Capacity = line.Capacity;
        agent.State = AgentState.Travelling;
        if (_rail.TryAdd(agent, path, targets[0]) is not { } train)
        {
            _due.Remove((line.Id, pattern));
            return;
        }

        agent.IsAtStop = true;
        _runs.Add(new Run(agent, line.Id, pattern)
        {
            Dwell = DwellSeconds, LastStop = line.Patterns[pattern][0], Train = train, Targets = targets,
        });
        _departures[line.Id] = _departures.GetValueOrDefault(line.Id) + 1;
    }

    // The segments a pattern's trains run along from end to end, and where along them the front of one stands at
    // each station: half a train past the middle of the platform.
    private (List<TrackStep> Path, List<double> Targets) TrackAlong(Line line, int pattern)
    {
        RoadNetwork roads = _world.Roads;
        IReadOnlyList<LineLeg> legs = _world.Transit.Check(line).Legs[pattern];
        var path = new List<TrackStep>();
        var at = new List<int> { 0 };
        for (int i = 0; i < legs.Count; i++)
        {
            foreach (RouteStep step in legs[i].Route.Steps.Skip(i == 0 ? 0 : 1))
            {
                double start = path.Count == 0 ? 0 : path[^1].Start + path[^1].Length;
                path.Add(new TrackStep(step.Segment, step.Forward, step.To, start, step.Length));
            }

            at.Add(path.Count - 1);
        }

        double half = World.PlatformLength(line.Mode) / 2;
        List<double> targets =
        [
            .. line.Patterns[pattern].Select((id, i) =>
                path[at[i]].Start + TransitRouting.Along(roads, _world.Transit.Find(id)!) + half),
        ];
        return (path, targets);
    }

    // Takes a vehicle away, first putting down whoever is aboard at the last stop it called at.
    private void Remove(int index)
    {
        Run run = _runs[index];
        _runs.RemoveAt(index);
        PutDownAll(run);
        if (run.Train is { } train)
        {
            _rail.Remove(train);
            run.Agent.IsRemoved = true;
        }
        else
        {
            _technique.RemoveAgent(run.Agent);
        }
    }

    private sealed class Run(Agent agent, LineId line, int pattern)
    {
        public Agent Agent { get; } = agent;

        public LineId Line { get; } = line;

        public int Pattern { get; } = pattern;

        /// <summary>The stop it is at, or on its way to, by its place in the pattern.</summary>
        public int Stop { get; set; }

        public double Dwell { get; set; }

        /// <summary>The last stop it called at.</summary>
        public StopId LastStop { get; set; }

        /// <summary>How long boarding has added to this wait, in seconds.</summary>
        public double Boarding { get; set; }

        /// <summary>A train's place on the railway; null for a bus or a tram.</summary>
        public Train? Train { get; init; }

        /// <summary>Where the train's front stands at each stop of its pattern.</summary>
        public List<double>? Targets { get; init; }
    }
}
