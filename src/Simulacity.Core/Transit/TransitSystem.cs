using Simulacity.Core.Agents;

namespace Simulacity.Core.Transit;

/// <summary>
/// Runs the lines (decision 0050): sends vehicles off at intervals, holds them at stops and takes them away at the
/// end. It owns the agents of its vehicles.
/// </summary>
public sealed partial class TransitSystem
{
    /// <summary>How long a vehicle waits at a stop, in seconds, with nobody getting on or off.</summary>
    public const double DwellSeconds = 5;

    // How near a vehicle has to be to a stop's place to be at it.
    private const double AtStop = 0.5;

    private readonly World _world;
    private readonly AgentTechnique _technique;
    private readonly List<Run> _runs = [];

    // When the next vehicle of each pattern is due, and when the last one left each of its stops.
    private readonly Dictionary<(LineId Line, int Pattern), double> _due = [];
    private readonly Dictionary<(LineId Line, int Pattern, int Stop), double> _left = [];
    private readonly Dictionary<LineId, int> _departures = [];

    internal TransitSystem(World world, AgentTechnique technique)
    {
        _world = world;
        _technique = technique;
    }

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

    /// <summary>
    /// Takes away the vehicles of lines that have gone or can't be run, which the commands do at once after a change.
    /// </summary>
    public void Tidy()
    {
        for (int i = _runs.Count - 1; i >= 0; i--)
        {
            if (_world.Transit.Find(_runs[i].Line) is not { } line || _world.Transit.Check(line).Suspended is not null)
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

    // Takes a vehicle away, first putting down whoever is aboard at the last stop it called at.
    private void Remove(int index)
    {
        Run run = _runs[index];
        _runs.RemoveAt(index);
        PutDownAll(run);
        _technique.RemoveAgent(run.Agent);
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
    }
}
