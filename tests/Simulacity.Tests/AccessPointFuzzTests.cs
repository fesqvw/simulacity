using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// Trips from and to places along random roads (decision 0045): no vehicle gets closer than the spacing to the one
/// ahead, or brakes harder than it may, and every trip ends where it was sent.
/// </summary>
public class AccessPointFuzzTests(ITestOutputHelper output)
{
    private const double Braking = AgentOptions.DefaultDeceleration;
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    [Theory]
    [InlineData(70, 1, 0)]
    [InlineData(70, 2, 0)]
    [InlineData(70, 3, 0)]
    [InlineData(40, 1, 0)]
    public void Pulling_out_and_arriving_keep_the_spacing_and_bound_the_braking(int pitch, int lanes, int hardStopsAllowed)
    {
        var found = new SortedDictionary<int, List<string>>();
        int trips = 0, gaveUp = 0, atPoint = 0;
        long moves = 0;
        Seeds.Run(Enumerable.Range(0, 40), seed =>
        {
            // This seed's share of the totals, added to them at the end.
            var stopped = new List<string>();
            int sent = 0, lost = 0, there = 0;
            long moved = 0;
            var random = new Random(seed);
            var world = new World(new LandGrid(100, 100, 10));
            JunctionFuzzTests.RandomRoads(world, random, pitch, lanes);
            RoadPoint[] places = [.. Places(world.Roads, random)];
            var technique = new AgentTechnique();
            var vehicles = new List<Agent>();
            var goals = new Dictionary<Agent, RoadPoint>();
            void Send(Agent agent)
            {
                RoadPoint to = places[random.Next(places.Length)];
                if (technique.Send(world, agent, to))
                {
                    sent++;
                    goals[agent] = to;
                }
            }

            for (int i = 0; i < 80; i++)
            {
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, places[random.Next(places.Length)], 2 + (random.NextDouble() * 25));
                Send(agent);
                vehicles.Add(agent);
            }

            var spacing = new VehicleQueueTests.SpacingChecker(Spacing);
            for (int tick = 0; tick < 8000 && vehicles.Any(v => v.State == AgentState.Travelling); tick++)
            {
                var before = vehicles.Where(v => v.State == AgentState.Travelling && !v.IsPullingOut)
                    .Select(v => (Agent: v, v.Velocity)).ToList();
                Agent[] waiting = [.. vehicles.Where(v => v.IsPullingOut)];
                technique.Step(world, 1);
                spacing.Observe(vehicles, world.Roads);
                // Nobody pulls out on top of another.
                foreach (Agent agent in waiting.Where(v => !v.IsPullingOut && v.State == AgentState.Travelling))
                {
                    RouteStep on = agent.Route!.Steps[agent.StepIndex];
                    foreach (Agent other in vehicles.Where(v => v != agent && v.State == AgentState.Travelling && !v.IsPullingOut))
                    {
                        RouteStep theirs = other.Route!.Steps[other.StepIndex];
                        Assert.False(
                            theirs.Segment == on.Segment && theirs.Forward == on.Forward && other.Lane == agent.Lane
                                && Math.Abs(other.DistanceOnStep - agent.DistanceOnStep) < Spacing - 1e-6,
                            $"seed {seed} tick {tick}: {agent.Id} pulled out beside {other.Id}");
                    }
                }

                foreach ((Agent agent, double velocity) in before)
                {
                    if (agent.State == AgentState.Travelling)
                    {
                        moved++;
                        if (velocity - agent.Velocity > Braking + 1e-6)
                        {
                            stopped.Add($"seed {seed} tick {tick}: {agent.Id} went from {velocity:F2} to {agent.Velocity:F2} m/s");
                        }
                    }
                }

                foreach (Agent agent in vehicles.Where(v => v.State != AgentState.Travelling))
                {
                    if (goals.Remove(agent, out RoadPoint goal))
                    {
                        if (agent.GaveUp)
                        {
                            lost++;
                        }
                        else
                        {
                            Assert.Equal(AgentState.Arrived, agent.State);
                            Assert.Equal(goal, agent.At);
                            Assert.True(agent.Position.DistanceTo(goal.PositionIn(world.Roads)) < 1e-6);
                            there++;
                        }
                    }

                    if (tick < 300 && random.Next(5) == 0)
                    {
                        Send(agent);
                    }
                }
            }

            Assert.True(vehicles.All(v => v.State != AgentState.Travelling), $"seed {seed}: still travelling");

            lock (found)
            {
                trips += sent;
                gaveUp += lost;
                atPoint += there;
                moves += moved;
                if (stopped.Count > 0)
                {
                    found[seed] = stopped;
                }
            }
        });

        var hardStops = found.Values.SelectMany(stops => stops).ToList();
        output.WriteLine($"{trips} trips, {atPoint} arrived, {gaveUp} given up, {moves} moves, {hardStops.Count} hard stops");
        Assert.True(hardStops.Count <= hardStopsAllowed, string.Join(Environment.NewLine, hardStops.Take(20)));
        Assert.True(atPoint > 5000, $"{atPoint} arrived");
        Assert.True(gaveUp < trips / 100, $"{gaveUp} of {trips} trips given up");
    }

    // A few places on each road, clear of its ends as access points are.
    private static IEnumerable<RoadPoint> Places(RoadNetwork roads, Random random)
    {
        foreach (RoadSegment segment in roads.Segments.OrderBy(s => s.Id.Value))
        {
            double length = roads.LengthOf(segment.Id);
            double low = Clear(segment.Start, true), high = length - Clear(segment.End, false);
            for (int i = 0; i < 2 && high > low; i++)
            {
                yield return new RoadPoint(segment.Id, low + (random.NextDouble() * (high - low)));
            }

            double Clear(NodeId node, bool atStart) => Spacing
                + (Junction.At(roads, node)?.StopDistance(new JunctionArm(segment.Id, atStart), AgentOptions.DefaultJunctionRadius) ?? 0);
        }
    }
}
