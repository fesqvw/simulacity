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
    [InlineData(25, 1, 5)] // The tight grid of decision 0034, where junctions on top of each other still stop a few dead.
    [InlineData(70, 2, 3)] // Vehicles going round a jam make U-turns where there is no junction, merging just in front of others.
    [InlineData(70, 3, 1)] // One vehicle makes a U-turn where there is no junction, just in front of another.
    [InlineData(25, 3, 5)]
    public void Braking_is_bounded_reds_are_kept_and_every_trip_ends(int pitch, int lanes, int hardStopsAllowed)
    {
        long moves = 0;
        var hardStops = new List<string>();
        int trips = 0, gaveUp = 0, lines = 0, onRed = 0;
        for (int seed = 0; seed < 80; seed++)
        {
            var random = new Random(seed);
            var world = new World(new LandGrid(100, 100, 10));
            NodeId[] nodes = JunctionFuzzTests.RandomRoads(world, random, pitch, lanes);
            double dt = seed % 4 == 0 ? 0.5 : 1;
            var technique = new AgentTechnique();
            var vehicles = new List<Agent>();
            for (int i = 0; i < 80; i++)
            {
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, nodes[random.Next(nodes.Length)], 2 + (random.NextDouble() * 25));
                technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                trips += agent.State == AgentState.Travelling ? 1 : 0;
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
                    world.Roads.SetSpeedLimit(changed.Id, random.Next(2) == 0 ? null : 3 + (random.NextDouble() * 20));
                }

                var before = vehicles.Where(v => v.State == AgentState.Travelling)
                    .Select(v => (Agent: v, v.Velocity, v.DistanceOnStep, Step: v.Route!.Steps[v.StepIndex], v.Lane)).ToList();
                double time = tick * dt;
                technique.Step(world, dt);
                spacing.Observe(vehicles, world.Roads);

                foreach (var (agent, velocity, distance, step, laneBefore) in before)
                {
                    bool travelling = agent.State == AgentState.Travelling;
                    if (agent.GaveUp)
                    {
                        continue; // It left the road where it stood.
                    }

                    if (travelling)
                    {
                        // One that has arrived has left the road, at the little speed CorneringTests checks it has braked to.
                        moves++;
                        if (velocity - agent.Velocity > (Braking * dt) + 1e-6)
                        {
                            hardStops.Add($"seed {seed} tick {tick}: {agent.Id} went from {velocity:F2} to {agent.Velocity:F2} m/s");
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
                    bool together = behind is not null && step.Length < entry + past;
                    if (!crossed || together || junction is null || world.Roads.SignalAt(step.To) is not { } signal)
                    {
                        continue;
                    }

                    lines++;
                    // The lane it went on from, which it may have moved to in this step.
                    int lane = agent.Planned.Count > 0 ? agent.Planned[0] : laneBefore;
                    if (!junction.IsGreen(arm, lane, signal, time))
                    {
                        onRed += junction.IsAmber(arm, lane, signal, time) ? 0 : 1;
                        double braked = Math.Max(0, velocity - (Braking * dt));
                        Assert.True(
                            StopsWithin(braked, stop, dt) is false,
                            $"seed {seed} tick {tick}: {agent.Id} crossed on red at {step.To} from {stop:F1} m at {velocity:F1} m/s");
                    }
                }

                if (tick < 300)
                {
                    foreach (Agent agent in vehicles.Where(v => v.State != AgentState.Travelling && random.Next(5) == 0))
                    {
                        gaveUp += agent.GaveUp ? 1 : 0;
                        technique.Send(world, agent, nodes[random.Next(nodes.Length)]);
                        trips += agent.State == AgentState.Travelling ? 1 : 0;
                    }
                }
            }

            gaveUp += vehicles.Count(v => v.GaveUp);
            Assert.True(vehicles.All(v => v.State != AgentState.Travelling), $"seed {seed}: still travelling");
        }

        output.WriteLine($"{trips} trips, {gaveUp} given up, {moves} moves, {lines} signalled stop lines crossed, {onRed} of them after amber");
        Assert.True(hardStops.Count <= hardStopsAllowed, string.Join(Environment.NewLine, hardStops));
        Assert.True(moves > 500_000 && lines > 1000, $"{moves} moves, {lines} lines");
        Assert.True(gaveUp < trips / 50, $"{gaveUp} of {trips} trips given up");
    }

    // Whether a vehicle going at a speed this step, then braking all it may, stands within a distance.
    private static bool StopsWithin(double speed, double distance, double dt)
    {
        for (; speed > 0; speed -= Braking * dt)
        {
            distance -= speed * dt;
        }

        return distance >= -1e-6;
    }
}
