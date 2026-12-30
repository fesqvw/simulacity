using System.Diagnostics.CodeAnalysis;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Simulacity.Core.Transit;

namespace Simulacity.Core.Demand;

/// <summary>
/// Residents commuting between homes and jobs on a daily schedule (decision 0020). It works out who
/// works where (<see cref="CommuterAssignment"/>), turns that into commuter groups, and on every tick
/// sends each group to work in the morning and home in the evening with an agent from an
/// <see cref="AgentTechnique"/>. Switch it on with <see cref="Simulation.EnableCommuters"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>The clock.</b> Time starts at <see cref="CommuterOptions.StartHour"/> when the system is made and
/// advances by the time given to <see cref="Update"/>. A day is <see cref="CommuterOptions.DayLengthSeconds"/>
/// long. Every commuter leaves home at its own moment in the morning window and leaves work at its own
/// moment in the evening window. Those moments come from the commuter's ID, so they are staggered and
/// repeatable.
/// </para>
/// <para>
/// <b>Replanning.</b> The plan is worked out again at the start of each day, and on the next tick after
/// the world changes (<see cref="World.Version"/>: land, terrain, roads or buildings). Commuters who still fit the plan
/// carry on. The others are retired: they finish the trip they are on, go home and disappear.
/// </para>
/// <para>
/// <b>Robustness.</b> Nothing here throws because the world changed. A commuter with no way to work
/// stays at home and tries again in an hour of simulated time. One stuck on the road tries to carry
/// on, then to go home, and after two hours is put back home. One whose workplace has gone is sent home.
/// "Stuck" means the agent stopped because its way was cut. A vehicle waiting in a queue is still
/// travelling (decision 0021), so it is not stuck. If it gives up on a jam (decision 0028,
/// <see cref="Agent.GaveUp"/>) its commuter is put back home at once.
/// </para>
/// <para>
/// The agents belong to this system: don't remove them. One that is sent elsewhere is sent back on its way
/// once it stops there (decision 0026).
/// </para>
/// </remarks>
public sealed class CommuterSystem
{
    /// <summary>How many simulated hours a stuck commuter keeps trying before it is put back home.</summary>
    private const double GiveUpHours = 2;

    private readonly World _world;
    private readonly AgentTechnique _agents;
    private readonly TransitSystem? _transit;
    private readonly List<Commuter> _commuters = [];
    private readonly HashSet<CommuterId> _gone = [];
    private int _nextId = 1;
    private long _plannedDay;
    private (long World, long Transit) _plannedVersion;

    /// <summary>Creates the system and works out the first plan. It starts at <see cref="CommuterOptions.StartHour"/> on day 0.</summary>
    /// <param name="world">The city.</param>
    /// <param name="agents">The agent technique whose agents the commuters use.</param>
    /// <param name="options">The settings, or the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">The options are out of range.</exception>
    public CommuterSystem(World world, AgentTechnique agents, CommuterOptions? options = null)
        : this(world, agents, options, transit: null)
    {
    }

    internal CommuterSystem(World world, AgentTechnique agents, CommuterOptions? options, TransitSystem? transit)
    {
        _transit = transit;
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        Options = options ?? new CommuterOptions();
        Options.Validate();
        ClockSeconds = Options.StartHour * Options.HourSeconds;
        Assignment = CommuterAssignment.Compute(world, Options);
        Reconcile();
    }

    /// <summary>The settings.</summary>
    public CommuterOptions Options { get; }

    /// <summary>The commuter groups, in ID order.</summary>
    public IReadOnlyList<Commuter> Commuters => _commuters;

    /// <summary>The last plan: who works where, and the employed and unemployed counts.</summary>
    public CommuterAssignment Assignment { get; private set; }

    /// <summary>The time since midnight of day 0, in seconds.</summary>
    public double ClockSeconds { get; private set; }

    /// <summary>The day number, counted from 0.</summary>
    public long Day => (long)Math.Floor(ClockSeconds / Options.DayLengthSeconds);

    /// <summary>The time of day, in seconds from midnight.</summary>
    public double TimeOfDaySeconds => ClockSeconds - (Day * Options.DayLengthSeconds);

    /// <summary>The time of day on a 24-hour clock: 7.5 is half past seven.</summary>
    public double TimeOfDayHours => TimeOfDaySeconds / Options.HourSeconds;

    /// <summary>A summary of the plan and where everyone is.</summary>
    public CommuterStatistics Statistics => new(
        Assignment.Residents,
        Assignment.Employed,
        Assignment.Unemployed,
        Assignment.UnconnectedResidents,
        Assignment.Jobs,
        Assignment.Vacancies,
        _commuters.Count,
        _commuters.Count(commuter => commuter.Leg == CommuterLeg.AtHome),
        _commuters.Count(commuter => commuter.Leg == CommuterLeg.AtWork),
        _commuters.Count(commuter => commuter.Agent is not null),
        Day,
        TimeOfDayHours)
    {
        Walk = _commuters.Count(commuter => commuter.Mode == TravelModes.Foot),
        Drive = _commuters.Count(commuter => commuter.Mode == TravelModes.Car),
        Ride = _commuters.Count(commuter => commuter.Mode == TravelModes.Bus),
    };

    /// <summary>
    /// Works out who works where again and brings the commuter groups in line. Groups that match a
    /// part of the new plan stay (and keep their IDs and their place in the day). Groups that don't are
    /// retired, and a retired group still at home is removed at once. Groups the plan has but there
    /// aren't yet are added at home. It is called by itself at the start of each day and when the
    /// world changes, so there is rarely a reason to call it.
    /// </summary>
    public void Replan()
    {
        Assignment = CommuterAssignment.Compute(_world, Options);
        Reconcile();
    }

    private void Reconcile()
    {
        _plannedDay = Day;
        _plannedVersion = (_world.Version, _world.TransitVersion);

        var wanted = new SortedDictionary<(int Home, int Work, int Chunk), int>();
        var flows = Assignment.Flows.ToDictionary(flow => (flow.Home.Value, flow.Work.Value));
        var costs = new Dictionary<(int, int), (double Drive, double Bus)>();
        foreach (CommuteFlow flow in Assignment.Flows)
        {
            int chunk = 0;
            for (int left = flow.Residents; left > 0; left -= Options.ResidentsPerAgent)
            {
                wanted[(flow.Home.Value, flow.Work.Value, chunk++)] = Math.Min(left, Options.ResidentsPerAgent);
            }
        }

        foreach (Commuter commuter in _commuters)
        {
            if (wanted.Remove((commuter.Home.Value, commuter.Work.Value, commuter.Chunk), out int residents))
            {
                commuter.Residents = residents;
                commuter.Retired = false;
            }
            else
            {
                commuter.Retired = true;
            }
        }

        RemoveGone(_commuters.Where(commuter => commuter.Retired && commuter.Leg == CommuterLeg.AtHome && commuter.Agent is null));

        // Those at home think again how to go; one that is away stays with how it went.
        foreach (Commuter commuter in _commuters.Where(commuter => commuter is { Leg: CommuterLeg.AtHome, Agent: null, Retired: false }))
        {
            commuter.Mode = ModeFor(commuter.Id, (commuter.Home.Value, commuter.Work.Value), flows, costs);
        }

        foreach (((int home, int work, int chunk), int residents) in wanted)
        {
            var id = new CommuterId(_nextId++);
            double spread = Options.DepartureSpreadHours * Options.HourSeconds;
            _commuters.Add(new Commuter(
                id,
                new BuildingId(home),
                new BuildingId(work),
                chunk,
                residents,
                (Options.MorningDepartureHour * Options.HourSeconds) + (Fraction(id.Value * 0.6180339887498949) * spread),
                (Options.EveningDepartureHour * Options.HourSeconds) + (Fraction(id.Value * 0.7548776662466927) * spread))
            {
                Mode = ModeFor(id, (home, work), flows, costs),
            });
        }
    }

    private TravelModes ModeFor(
        CommuterId id, (int Home, int Work) pair, Dictionary<(int, int), CommuteFlow> flows,
        Dictionary<(int, int), (double Drive, double Bus)> costs)
    {
        CommuteFlow flow = flows[pair];
        if (!costs.TryGetValue(pair, out (double Drive, double Bus) cost))
        {
            costs[pair] = cost = (DriveSeconds(flow, Assignment.WaysOf(flow).Drive), BusSeconds(flow));
        }

        bool hasCar = (Options.Modes & ~TravelModes.Car) == 0 || Fraction(id.Value * Math.Sqrt(2)) < Options.CarOwnership;
        return ModeChoice.Choose(cost.Drive, Assignment.WaysOf(flow).Walk, hasCar, Options, cost.Bus);
    }

    // What the way to work by bus costs; infinity unless there is one there and one back.
    private double BusSeconds(CommuteFlow flow)
    {
        if ((Options.Modes & TravelModes.Bus) == 0 || (Options.Modes & TravelModes.Foot) == 0 || _transit is null
            || AccessPoint(flow.Home, TravelModes.Foot) is not { } home || AccessPoint(flow.Work, TravelModes.Foot) is not { } work
            || _transit.Planner.Between(home, work, Agent.DefaultPersonSpeed) is not { } there
            || _transit.Planner.Between(work, home, Agent.DefaultPersonSpeed) is null)
        {
            return double.PositiveInfinity;
        }

        return there.Cost;
    }

    // The free-flow time of the drive: the quickest route's, scaled to the distance between the two points.
    private double DriveSeconds(CommuteFlow flow, double distance)
    {
        if (!double.IsFinite(distance)
            || AccessPoint(flow.Home, TravelModes.Car) is not { } from || AccessPoint(flow.Work, TravelModes.Car) is not { } to)
        {
            return double.PositiveInfinity;
        }

        double speed = Options.AgentSpeed ?? Agent.DefaultVehicleSpeed;
        RouteCost cost = RouteCost.TravelTime(Math.Max(speed, Agent.DefaultVehicleTopSpeed), speed);
        return PointRouting.Between(_world.Roads, from, to, cost, out _) is { TravelSeconds: { } seconds, TotalLength: > 0 } route
            ? seconds / route.TotalLength * distance
            : double.PositiveInfinity;
    }

    /// <summary>
    /// Moves the clock on and does what the schedule says. Call it once per tick after the agents have
    /// moved (<see cref="Simulation.Step"/> does). It never throws because roads or buildings changed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The time isn't a finite number of seconds, zero or more.</exception>
    public void Update(double deltaSeconds)
    {
        if (!double.IsFinite(deltaSeconds) || deltaSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds), "The time step must be a finite number of seconds, zero or more.");
        }

        ClockSeconds += deltaSeconds;
        if ((_world.Version, _world.TransitVersion) != _plannedVersion)
        {
            Replan();
        }
        else if (Day != _plannedDay)
        {
            // Who works where follows from the world alone, so it stands; only the groups are gone over again.
            Reconcile();
        }

        foreach (Commuter commuter in _commuters)
        {
            Process(commuter);
        }

        if (_gone.Count > 0)
        {
            RemoveGone(_commuters.Where(commuter => _gone.Contains(commuter.Id)));
        }
    }

    /// <summary>Takes every commuter's agent off the road and forgets the commuters. Used when commuting is switched off.</summary>
    internal void Stop()
    {
        RemoveGone([.. _commuters]);
    }

    private void RemoveGone(IEnumerable<Commuter> commuters)
    {
        foreach (Commuter commuter in commuters.ToArray())
        {
            if (commuter.Agent is { } agent)
            {
                _agents.RemoveAgent(agent);
                commuter.Agent = null;
            }

            _commuters.Remove(commuter);
        }

        _gone.Clear();
    }

    private void Process(Commuter commuter)
    {
        double timeOfDay = TimeOfDaySeconds;
        if (commuter.Agent is { } agent)
        {
            Travel(commuter, agent);
            return;
        }

        // Without an agent a commuter is at one of its two ends.
        if (commuter.Leg is CommuterLeg.ToWork or CommuterLeg.ToHome)
        {
            commuter.Leg = commuter.Leg == CommuterLeg.ToWork ? CommuterLeg.AtHome : CommuterLeg.AtWork;
        }

        if (!_world.Buildings.Contains(commuter.Home))
        {
            _gone.Add(commuter.Id);
            return;
        }

        if (commuter.Leg == CommuterLeg.AtHome)
        {
            if (commuter.Retired)
            {
                _gone.Add(commuter.Id);
            }
            else if (commuter.LastMorningDay < Day && timeOfDay >= commuter.MorningDeparture
                && timeOfDay < commuter.EveningDeparture && ClockSeconds >= commuter.RetryAt
                && !Depart(commuter, toWork: true))
            {
                commuter.RetryAt = ClockSeconds + Options.HourSeconds;
            }

            return;
        }

        bool due = commuter.Retired || (commuter.LastEveningDay < Day && timeOfDay >= commuter.EveningDeparture);
        if (!due || ClockSeconds < commuter.RetryAt || Depart(commuter, toWork: false))
        {
            return;
        }

        commuter.RetryAt = ClockSeconds + Options.HourSeconds;
        if (commuter.Retired || !_world.Buildings.Contains(commuter.Work))
        {
            SendHomeAtOnce(commuter);
        }
    }

    /// <summary>Puts a new agent at one end and sends it to the other. If that can't be done, nothing changes.</summary>
    private bool Depart(Commuter commuter, bool toWork)
    {
        BuildingId from = toWork ? commuter.Home : commuter.Work;
        BuildingId to = toWork ? commuter.Work : commuter.Home;
        if (commuter.Mode == TravelModes.None)
        {
            return false;
        }

        // If the way it usually goes has been cut, one that can walks, and one that walked drives.
        TravelModes mode = commuter.Mode;
        if (!TryStart(mode, from, to, commuter, out Agent? agent, out RoadPoint target))
        {
            mode = mode == TravelModes.Foot ? TravelModes.Car : TravelModes.Foot;
            if ((Options.Modes & mode) == 0 || !TryStart(mode, from, to, commuter, out agent, out target))
            {
                return false;
            }
        }

        commuter.Agent = agent;
        commuter.Target = target.PositionIn(_world.Roads);
        commuter.Leg = toWork ? CommuterLeg.ToWork : CommuterLeg.ToHome;
        commuter.TroubleSince = null;
        if (toWork)
        {
            commuter.LastMorningDay = Day;
        }
        else
        {
            commuter.LastEveningDay = Day;
        }

        return true;
    }

    private bool TryStart(
        TravelModes mode, BuildingId from, BuildingId to, Commuter commuter, [NotNullWhen(true)] out Agent? agent,
        out RoadPoint target)
    {
        agent = null;
        target = default;
        bool onFoot = mode != TravelModes.Car;
        TravelModes access = onFoot ? TravelModes.Foot : TravelModes.Car;
        if (AccessPoint(from, access) is not { } origin || AccessPoint(to, access) is not { } goal)
        {
            return false;
        }

        Agent added = _agents.AddAgent(
            _world, onFoot ? AgentKind.Person : AgentKind.Vehicle, origin,
            onFoot ? WalkingSpeed(commuter.Id) : Options.AgentSpeed);
        added.Size = commuter.Residents;
        if (!(mode == TravelModes.Bus && _transit is { } transit
            ? transit.Send(added, null, goal) : _agents.Send(_world, added, goal)))
        {
            _agents.RemoveAgent(added);
            return false;
        }

        (agent, target) = (added, goal);
        return true;
    }

    // People walk at their own pace, from 1.2 to 1.6 m/s.
    private static double WalkingSpeed(CommuterId id) => 1.2 + (0.4 * Fraction(id.Value * Math.Sqrt(3)));

    private void Travel(Commuter commuter, Agent agent)
    {
        switch (agent.State)
        {
            case AgentState.Travelling:
                commuter.TroubleSince = null;
                break;

            case AgentState.Arrived when IsAt(_world.Roads, agent, commuter.Target):
                _agents.RemoveAgent(agent);
                commuter.Agent = null;
                commuter.TroubleSince = null;
                commuter.Leg = commuter.Leg == CommuterLeg.ToWork ? CommuterLeg.AtWork : CommuterLeg.AtHome;
                if (commuter.Leg == CommuterLeg.AtHome && commuter.Retired)
                {
                    _gone.Add(commuter.Id);
                }

                break;

            case AgentState.Idle when agent.GaveUp:
                // Sending it straight back would rebuild the jam it left.
                _agents.RemoveAgent(agent);
                commuter.Agent = null;
                SendHomeAtOnce(commuter);
                break;

            default:
                Stuck(commuter, agent);
                break;
        }
    }

    /// <summary>
    /// The agent stopped short of where it was sent: its way was cut, or someone sent it elsewhere.
    /// Try its destination again, then home, then give up.
    /// </summary>
    private void Stuck(Commuter commuter, Agent agent)
    {
        double since = commuter.TroubleSince ??= ClockSeconds;
        if (ClockSeconds >= commuter.RetryAt)
        {
            commuter.RetryAt = ClockSeconds + Options.HourSeconds;
            if (commuter.Leg == CommuterLeg.ToWork && SendTo(commuter, agent, commuter.Work))
            {
                commuter.TroubleSince = null;
                return;
            }

            if (SendTo(commuter, agent, commuter.Home))
            {
                commuter.Leg = CommuterLeg.ToHome;
                commuter.TroubleSince = null;
                return;
            }
        }

        if (ClockSeconds - since >= GiveUpHours * Options.HourSeconds || !_world.Buildings.Contains(commuter.Home))
        {
            _agents.RemoveAgent(agent);
            commuter.Agent = null;
            SendHomeAtOnce(commuter);
        }
    }

    private void SendHomeAtOnce(Commuter commuter)
    {
        commuter.Leg = CommuterLeg.AtHome;
        commuter.TroubleSince = null;
        if (commuter.Retired || !_world.Buildings.Contains(commuter.Home))
        {
            _gone.Add(commuter.Id);
        }
    }

    private bool SendTo(Commuter commuter, Agent agent, BuildingId building)
    {
        TravelModes mode = agent.Kind == AgentKind.Person ? TravelModes.Foot : TravelModes.Car;
        if (AccessPoint(building, mode) is not { } point
            || !(commuter.Mode == TravelModes.Bus && agent.Kind == AgentKind.Person && _transit is { } transit
                ? transit.Send(agent, null, point) : _agents.Send(_world, agent, point)))
        {
            return false;
        }

        commuter.Target = point.PositionIn(_world.Roads);
        return true;
    }

    private RoadPoint? AccessPoint(BuildingId building, TravelModes mode) =>
        _world.Buildings.Contains(building) ? _world.AccessPointOf(building, Options.AccessDistance, mode) : null;

    // Beside the road at the place it was sent to, give or take the height change where a road was split.
    // A person stands on the pavement there, so it is the place on the road that is compared.
    private static bool IsAt(RoadNetwork roads, Agent agent, Point3 target) =>
        agent.At is { } at && roads.ContainsSegment(at.Segment) && at.PositionIn(roads).DistanceTo(target) <= 1;

    private static double Fraction(double value) => value - Math.Floor(value);
}
