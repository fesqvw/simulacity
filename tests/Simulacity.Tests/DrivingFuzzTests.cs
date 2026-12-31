using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// Random networks, limits that change, signals and traffic: no vehicle ever brakes harder than it may, gets
/// closer than the spacing to the one ahead, or crosses a stop line on red that it could have stopped at, and
/// every trip ends (decision 0032). <see cref="JunctionFuzzTests"/> checks that crossing paths never meet.
/// </summary>
public class DrivingFuzzTests(ITestOutputHelper output)
{
    private const double Radius = AgentOptions.DefaultJunctionRadius;
    private const double Braking = AgentOptions.DefaultDeceleration;
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    [Theory]
    [InlineData(70, 1, 0)]
    [InlineData(25, 1, 0)] // The tight grid of decision 0034.
    [InlineData(70, 2, 0)]
    [InlineData(70, 3, 0)]
    [InlineData(25, 3, 0)]
    public void Braking_is_bounded_reds_are_kept_and_every_trip_ends(int pitch, int lanes, int hardStopsAllowed) =>
        Run(pitch, lanes, hardStopsAllowed, fast: false);

    // Vehicles that can do 130 km/h on limits up to that, over links from a few metres to 150 m (decisions 0044 and
    // 0047).
    [Theory]
    [InlineData(150, 1, 0)]
    [InlineData(25, 1, 0)]
    [InlineData(150, 3, 0)]
    [InlineData(25, 3, 0)]
    public void The_same_holds_at_high_speeds(int pitch, int lanes, int hardStopsAllowed) =>
        Run(pitch, lanes, hardStopsAllowed, fast: true);

    // With one vehicle in five a bus, 12 m long (decision 0050).
    [Theory]
    [InlineData(70, 1)]
    [InlineData(25, 1)]
    [InlineData(70, 3)]
    [InlineData(25, 3)]
    public void The_same_holds_with_buses_among_the_cars(int pitch, int lanes) =>
        Run(pitch, lanes, hardStopsAllowed: 0, fast: false, buses: true);

    // With track in every road and one vehicle in five a tram, which brakes no harder than 1.4 m/s².
    [Theory]
    [InlineData(70, 1)]
    [InlineData(150, 1)]
    [InlineData(70, 3)]
    public void The_same_holds_with_trams_among_the_cars(int pitch, int lanes) =>
        Run(pitch, lanes, hardStopsAllowed: 0, fast: false, trams: true);

    // Where a vehicle once replanned in behind one it could not stop for (decision 0063).
    [Fact]
    public void Taking_another_way_never_stops_a_vehicle_dead() =>
        Run(25, 3, hardStopsAllowed: 0, fast: false, seeds: [240, 324, 419, 440]);

    private void Run(
        int pitch, int lanes, int hardStopsAllowed, bool fast, bool buses = false, bool trams = false, int[]? seeds = null)
    {
        long moves = 0;
        var found = new SortedDictionary<int, List<string>>();
        int trips = 0, gaveUp = 0, lines = 0, onRed = 0;
        Seeds.Run(seeds ?? [.. Enumerable.Range(0, fast ? 40 : 80)], seed =>
        {
            // This seed's share of the totals, added to them at the end.
            long moved = 0;
            var stopped = new List<string>();
            int sent = 0, lost = 0, crossings = 0, amber = 0;
            var random = new Random(seed);
            var world = new World(new LandGrid(100, 100, 10));
            NodeId[] nodes = JunctionFuzzTests.RandomRoads(world, random, pitch, lanes);
            double dt = seed % 4 == 0 ? 0.5 : 1;
            if (fast)
            {
                foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
                {
                    world.Roads.SetSpeedLimit(segment.Id, random.Next(4) == 0 ? null : 14 + (random.NextDouble() * 24));
                }
            }

            if (trams)
            {
                foreach (RoadSegment segment in world.Roads.Segments.OrderBy(s => s.Id.Value).ToList())
                {
                    world.SetTram(segment.Id, true);
                }
            }

            var technique = new AgentTechnique();
            var vehicles = new List<Agent>();
            for (int i = 0; i < 80; i++)
            {
                double? speed = fast ? null : 2 + (random.NextDouble() * 25);
                AgentKind kind = i % 5 != 0 ? AgentKind.Vehicle : buses ? AgentKind.Bus : trams ? AgentKind.Tram : AgentKind.Vehicle;
                Agent agent = technique.AddAgent(world, kind, nodes[random.Next(nodes.Length)], speed);
                technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                sent += agent.State == AgentState.Travelling ? 1 : 0;
                vehicles.Add(agent);
            }

            // The roads keep their shape and lanes throughout, so each junction is worked out once.
            Dictionary<NodeId, Junction?> junctions = world.Roads.Nodes.ToDictionary(n => n.Id, n => Junction.At(world.Roads, n.Id));
            var spacing = new VehicleQueueTests.SpacingChecker(Spacing);
            spacing.Observe(vehicles, world.Roads);
            for (int tick = 0; tick < 8000 && vehicles.Any(v => v.State == AgentState.Travelling); tick++)
            {
                if (tick % 97 == 50)
                {
                    RoadSegment changed = world.Roads.Segments.OrderBy(s => s.Id.Value).ElementAt(random.Next(world.Roads.Segments.Count));
                    world.Roads.SetSpeedLimit(changed.Id, random.Next(2) == 0 ? null : 3 + (random.NextDouble() * (fast ? 35 : 20)));
                }

                var before = vehicles.Where(v => v.State == AgentState.Travelling)
                    .Select(v => (Agent: v, v.Velocity, v.DistanceOnStep, Step: v.Route!.Steps[v.StepIndex], v.Lane, v.Route)).ToList();
                double time = tick * dt;
                technique.Step(world, dt);
                spacing.Observe(vehicles, world.Roads);

                foreach (var (agent, velocity, distance, step, laneBefore, routeBefore) in before)
                {
                    bool travelling = agent.State == AgentState.Travelling;
                    if (agent.GaveUp)
                    {
                        continue; // It left the road where it stood.
                    }

                    if (travelling && distance == 0 && velocity == 0 && agent.Route!.Start == step.From
                        && agent.Route.Steps[0].Segment != step.Segment)
                    {
                        continue; // Not on the road yet, it chose another way to start (decision 0044).
                    }

                    if (travelling)
                    {
                        // One that has arrived has left the road, at the little speed CorneringTests checks it has braked to.
                        moved++;

                        // One whose way changed with a limit can find itself right behind a standing vehicle, the
                        // exception the technique allows for. With cars alone these seeds happen not to.
                        bool rerouted = (buses || trams) && tick % 97 == 50 && agent.Route != routeBefore;
                        if (!rerouted && velocity - agent.Velocity > (BrakingOf(agent) * dt) + 1e-6)
                        {
                            stopped.Add($"seed {seed} tick {tick} dt {dt}: {agent.Id} {agent.Kind} went from {velocity:F2} to {agent.Velocity:F2} m/s at step {agent.StepIndex} d {agent.DistanceOnStep:F2} was {distance:F2} len {step.Length:F1} seg {step.Segment} node {step.To} lane {laneBefore}; holds {string.Join(",", agent.Holds.Select(h => $"{h.Node}:{h.ToNode:F1}"))}; near " + string.Join(" | ", vehicles.Where(o => o != agent && o.State == AgentState.Travelling && o.Position.DistanceTo(agent.Position) < 45).Select(o => $"{o.Id} {o.Kind} v {o.Velocity:F2} seg {o.Route!.Steps[o.StepIndex].Segment}{(o.Route.Steps[o.StepIndex].Forward ? "f" : "b")} d {o.DistanceOnStep:F1}/{o.Route.Steps[o.StepIndex].Length:F1} holds {string.Join(",", o.Holds.Select(h => $"{h.Node}:{h.ToNode:F1}"))}")) + $" my way {(step.Forward ? "f" : "b")} next {(agent.StepIndex + 1 < agent.Route!.Steps.Count ? agent.Route.Steps[agent.StepIndex+1].Segment.ToString() : "-")}");
                        }
                    }

                    // The stop line at the end of the segment it was on, if the step took it over. It is farther back
                    // at a wide junction (decision 0040).
                    var arm = new JunctionArm(step.Segment, AtStart: !step.Forward);
                    Junction? junction = junctions[step.To];
                    double entry = junction?.StopDistance(arm, Radius) ?? Radius;
                    double stop = step.Length - entry - distance;
                    bool crossed = stop >= -1e-6 && (!travelling || agent.Route!.Steps[agent.StepIndex].Segment != step.Segment || agent.DistanceOnStep - distance > stop + 1e-6);
                    // Junctions too close to stop between are taken together, on the first one's light.
                    Junction? behind = junctions[step.From];
                    double past = behind?.StopDistance(new JunctionArm(step.Segment, AtStart: step.Forward), Radius) ?? 0;
                    bool together = behind is not null && step.Length < entry + past + (agent.Length - AgentOptions.DefaultVehicleLength);
                    if (!crossed || together || junction is null || world.Roads.SignalAt(step.To) is not { } signal)
                    {
                        continue;
                    }

                    crossings++;
                    // The lane it went on from, which it may have moved to in this step.
                    int lane = agent.Planned.Count > 0 ? agent.Planned[0] : laneBefore;
                    if (!junction.IsGreen(arm, lane, signal, time))
                    {
                        amber += junction.IsAmber(arm, lane, signal, time) ? 0 : 1;
                        double braked = Math.Max(0, velocity - (BrakingOf(agent) * dt));
                        Assert.True(
                            StopsWithin(braked, stop, dt, BrakingOf(agent)) is false,
                            $"seed {seed} tick {tick}: {agent.Id} crossed on red at {step.To} from {stop:F1} m at {velocity:F1} m/s");
                    }
                }

                if (tick < 300)
                {
                    foreach (Agent agent in vehicles.Where(v => v.State != AgentState.Travelling && random.Next(5) == 0))
                    {
                        lost += agent.GaveUp ? 1 : 0;
                        technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                        sent += agent.State == AgentState.Travelling ? 1 : 0;
                    }
                }
            }

            lost += vehicles.Count(v => v.GaveUp);
            Assert.True(vehicles.All(v => v.State != AgentState.Travelling), $"seed {seed}: still travelling");

            lock (found)
            {
                moves += moved;
                trips += sent;
                gaveUp += lost;
                lines += crossings;
                onRed += amber;
                if (stopped.Count > 0)
                {
                    found[seed] = stopped;
                }
            }
        });

        var hardStops = found.Values.SelectMany(stops => stops).ToList();
        output.WriteLine($"{trips} trips, {gaveUp} given up, {moves} moves, {lines} signalled stop lines crossed, {onRed} of them after amber");
        Assert.True(hardStops.Count <= hardStopsAllowed, string.Join(Environment.NewLine, hardStops));
        Assert.True(seeds is not null || (moves > 500_000 && lines > 1000), $"{moves} moves, {lines} lines");
        Assert.True(gaveUp < trips / 50, $"{gaveUp} of {trips} trips given up");
    }

    private static double BrakingOf(Agent agent) =>
        agent.Kind == AgentKind.Tram ? AgentOptions.DefaultTramDeceleration : Braking;

    // Whether a vehicle going at a speed this step, then braking all it may, stands within a distance.
    private static bool StopsWithin(double speed, double distance, double dt, double braking)
    {
        for (; speed > 0; speed -= braking * dt)
        {
            distance -= speed * dt;
        }

        return distance >= -1e-6;
    }
}
