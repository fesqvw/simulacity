using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// Review probes for vehicle spacing, speed limits and queueing (decisions 0021 to 0023). Probes that found no
/// bug stay as ordinary tests (they guard the behaviour), as do the ones that demonstrated a bug since fixed.
/// </summary>
public class AgentReviewProbeTests(ITestOutputHelper output)
{
    private const double Spacing = AgentOptions.DefaultVehicleLength + AgentOptions.DefaultMinimumGap;

    private static (World World, NodeId[] Nodes, SegmentId[] Segments) Street(params double[] lengths)
    {
        var world = new World(new LandGrid(80, 20, 10));
        double x = 10;
        var nodes = new List<NodeId> { world.Roads.AddNode(new Point3(x, 100, 0)).Id };
        var segments = new List<SegmentId>();
        foreach (double length in lengths)
        {
            x += length;
            nodes.Add(world.Roads.AddNode(new Point3(x, 100, 0)).Id);
            segments.Add(world.AddRoad(nodes[^2], nodes[^1]).Segments.Single().Id);
        }

        return (world, [.. nodes], [.. segments]);
    }

    private static Agent Drive(AgentTechnique technique, World world, NodeId from, NodeId to, double speed, double at, int step = 0)
    {
        Agent agent = technique.AddAgent(world, AgentKind.Vehicle, from, speed);
        Assert.True(technique.Send(world, agent, to));
        agent.StepIndex = step;
        agent.DistanceOnStep = at;
        return agent;
    }

    // Was a bug: a follower about to cross a node is processed before the leader that is already on the next
    // segment (the sort is by distance left on the *own* segment), so it sees the leader's position from the
    // start of the step. A convoy that is perfectly legal (10 m apart, same speed) is therefore held up at
    // every segment boundary, although within a lane the same gap flows freely.
    [Fact]
    public void A_convoy_with_a_legal_gap_is_not_slowed_when_it_crosses_a_node()
    {
        var (world, nodes, _) = Street(100, 100, 100);
        var technique = Instant.Technique();
        Agent leader = Drive(technique, world, nodes[1], nodes[3], 14, at: 5);
        Agent follower = Drive(technique, world, nodes[0], nodes[3], 14, at: 95);

        technique.Step(world, 1);

        output.WriteLine($"follower speed {follower.CurrentSpeed}, blocked {follower.IsBlocked}, leader speed {leader.CurrentSpeed}");
        // Gap is 10 m and both want 14 m/s: the gap stays 10 m, which is above the 6.5 m spacing.
        Assert.Equal(14, follower.CurrentSpeed, 6);
        Assert.False(follower.IsBlocked);
    }

    // The same gap within one lane flows freely: that is what makes the cross-node behaviour inconsistent.
    [Fact]
    public void The_same_gap_within_one_lane_flows_freely()
    {
        var (world, nodes, _) = Street(100, 100, 100);
        var technique = Instant.Technique();
        Drive(technique, world, nodes[0], nodes[3], 14, at: 30);
        Agent follower = Drive(technique, world, nodes[0], nodes[3], 14, at: 20);

        technique.Step(world, 1);

        Assert.Equal(14, follower.CurrentSpeed, 6);
        Assert.False(follower.IsBlocked);
    }

    // Was a bug: IsBlocked compares the room with the first segment's metre budget, but the budget changes
    // when the next segment has another limit (Walk rescales it). Fast to slow: reported blocked though the
    // vehicle travels exactly as far as it would with nobody there.
    [Fact]
    public void A_vehicle_entering_a_slow_segment_is_not_blocked_by_a_far_away_leader()
    {
        var (world, nodes, segments) = Street(100, 100, 100);
        world.Roads.SetSpeedLimit(segments[1], 2);
        var technique = Instant.Technique();
        Agent alone = Drive(technique, world, nodes[0], nodes[3], 14, at: 98);
        technique.Step(world, 1);
        double freeDistance = alone.Progress;
        Assert.False(alone.IsBlocked);

        var (world2, nodes2, segments2) = Street(100, 100, 100);
        world2.Roads.SetSpeedLimit(segments2[1], 2);
        var technique2 = Instant.Technique();
        // The leader is parked 8 m into the slow segment: 10 m of room, and the follower only wants ~3.7 m.
        Drive(technique2, world2, nodes2[1], nodes2[3], 0, at: 14.5, step: 0);
        Agent follower = Drive(technique2, world2, nodes2[0], nodes2[3], 14, at: 98);
        technique2.Step(world2, 1);

        Assert.Equal(freeDistance, follower.Progress, 6);
        Assert.False(follower.IsBlocked);
    }

    // Was a bug: slow to fast. Held by the leader (room 7 m) although the vehicle wanted 10.4 m, but IsBlocked
    // is false because the 7 m is compared with the unscaled 5 m budget.
    [Fact]
    public void A_vehicle_entering_a_fast_segment_held_by_a_leader_is_blocked()
    {
        var (world, nodes, segments) = Street(100, 100, 100);
        world.Roads.SetSpeedLimit(segments[0], 5);
        var technique = Instant.Technique();
        Drive(technique, world, nodes[1], nodes[3], 0, at: 11);
        Agent follower = Drive(technique, world, nodes[0], nodes[3], 14, at: 98);

        technique.Step(world, 1);

        // 2 m to the node + (11 - 6.5) m of the next segment = 6.5 m of room, against ~10.4 m wanted.
        output.WriteLine($"moved {follower.CurrentSpeed}, blocked {follower.IsBlocked}");
        Assert.True(follower.CurrentSpeed < 10);
        Assert.True(follower.IsBlocked);
    }

    // Was a bug: a vehicle that crosses a node ahead of a slower vehicle still waiting on another feeder lands
    // closer than the minimum spacing in front of it (here 3.5 m, less than a vehicle length). The vehicle that
    // enters the lane only looks ahead along its own route, and the one waiting on the other feeder is
    // neither "ahead" of it nor in its lane yet. Decision 0021 says merging vehicles are ordered by distance,
    // and that vehicles which end up in one lane keep their spacing, but this ends up closer in the same lane.
    [Fact]
    public void A_vehicle_merging_in_front_of_a_slow_vehicle_on_another_feeder_keeps_the_spacing()
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId w = world.Roads.AddNode(new Point3(0, 400, 0)).Id;
        NodeId n = world.Roads.AddNode(new Point3(100, 500, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(100, 400, 0)).Id;
        NodeId e = world.Roads.AddNode(new Point3(300, 400, 0)).Id;
        world.AddRoad(w, c, pavements: Pavements.None);
        world.AddRoad(n, c, pavements: Pavements.None);
        world.AddRoad(c, e, pavements: Pavements.None);
        var technique = Instant.Technique();
        Agent slow = Drive(technique, world, w, e, 0.5, at: 98.5);   // 1.5 m before the node, crawling.
        Agent fast = Drive(technique, world, n, e, 12.5, at: 90);    // 10 m before the node.

        technique.Step(world, 1);

        // slow is in the junction, so fast waits short of it (decision 0031).
        Assert.Equal(0, fast.StepIndex);
        Assert.Equal(100 - AgentOptions.DefaultJunctionRadius, fast.DistanceOnStep, 6);
        Assert.True(fast.IsBlocked);
    }

    [Fact]
    public void Two_feeders_into_one_lane_in_the_same_tick_keep_their_spacing()
    {
        var world = new World(new LandGrid(60, 60, 10));
        NodeId w = world.Roads.AddNode(new Point3(0, 400, 0)).Id;
        NodeId n = world.Roads.AddNode(new Point3(100, 500, 0)).Id;
        NodeId c = world.Roads.AddNode(new Point3(100, 400, 0)).Id;
        NodeId e = world.Roads.AddNode(new Point3(300, 400, 0)).Id;
        world.AddRoad(w, c);
        world.AddRoad(n, c);
        world.AddRoad(c, e);
        var technique = Instant.Technique();
        Agent a = Drive(technique, world, w, e, 14, at: 99.9);
        Agent b = Drive(technique, world, n, e, 14, at: 99.95);
        Agent d = Drive(technique, world, w, e, 14, at: 90);

        for (int i = 0; i < 30; i++)
        {
            technique.Step(world, 1);
            var travelling = new[] { a, b, d }.Where(x => x.State == AgentState.Travelling && x.StepIndex == 1).OrderBy(x => x.DistanceOnStep).ToList();
            for (int k = 1; k < travelling.Count; k++)
            {
                Assert.True(travelling[k].DistanceOnStep - travelling[k - 1].DistanceOnStep >= Spacing - 1e-6);
            }
        }
    }

    [Fact]
    public void Speed_limit_changes_between_segments_never_leave_a_vehicle_closer_than_the_spacing()
    {
        // Fuzz: random street of short and long segments, random limits, random speeds (some zero), random steps.
        for (int seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            double[] choices = [0.5, 1, 2, 3, 4, 7, 20, 60, 150];
            double[] lengths = [.. Enumerable.Range(0, 20).Select(_ => choices[random.Next(choices.Length)])];
            var (world, nodes, segments) = Street(lengths);
            foreach (SegmentId segment in segments)
            {
                if (random.Next(2) == 0)
                {
                    world.Roads.SetSpeedLimit(segment, 1 + (random.NextDouble() * 20));
                }
            }

            var technique = Instant.Technique();
            var vehicles = new List<Agent>();
            var taken = new List<double>();
            for (int attempts = 0; attempts < 200 && vehicles.Count < 25; attempts++)
            {
                double speed = random.Next(8) == 0 ? 0 : 1 + (random.NextDouble() * 25);
                int from = random.Next(nodes.Length - 1);
                int to = from + 1 + random.Next(nodes.Length - from - 1);
                double x = world.Roads.GetNode(nodes[from]).Position.X + (random.NextDouble() * world.Roads.LengthOf(segments[from]));
                if (taken.Any(t => Math.Abs(t - x) < Spacing + 0.5))
                {
                    continue;
                }

                taken.Add(x);
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, nodes[from], speed);
                technique.Send(world, agent, nodes[to]);
                agent.DistanceOnStep = x - world.Roads.GetNode(nodes[from]).Position.X;
                vehicles.Add(agent);
            }

            var checker = new Checker(Spacing);
            checker.Observe(world.Roads, vehicles, seed, 0);
            for (int tick = 1; tick <= 300; tick++)
            {
                double dt = random.Next(4) switch { 0 => 0.1, 1 => 0.5, 2 => 1, _ => 3 };
                technique.Step(world, dt);
                checker.Observe(world.Roads, vehicles, seed, tick);
                foreach (Agent v in vehicles.Where(v => v.State != AgentState.Travelling))
                {
                    int from = Array.IndexOf(nodes, v.Node ?? nodes[0]);
                    int to = random.Next(nodes.Length);
                    technique.Send(world, v, nodes[to]);
                }
            }
        }
    }

    [Fact]
    public void Grid_with_mixed_limits_short_blocks_and_junction_merges_keeps_spacing_and_never_goes_backwards()
    {
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(1000 + seed);
            var world = new World(new LandGrid(80, 80, 10));
            const int size = 5;
            double[] xs = new double[size], ys = new double[size];
            double[] choices = [2, 3, 5, 40, 90, 150];
            xs[0] = ys[0] = 20;
            for (int i = 1; i < size; i++)
            {
                xs[i] = xs[i - 1] + choices[random.Next(choices.Length)];
                ys[i] = ys[i - 1] + choices[random.Next(choices.Length)];
            }

            var grid = new NodeId[size, size];
            for (int i = 0; i < size; i++)
            {
                for (int j = 0; j < size; j++)
                {
                    grid[i, j] = world.Roads.AddNode(new Point3(xs[i], ys[j], 0)).Id;
                }
            }

            for (int i = 0; i < size; i++)
            {
                for (int j = 0; j < size; j++)
                {
                    foreach ((int di, int dj) in new[] { (1, 0), (0, 1) })
                    {
                        if (i + di < size && j + dj < size && random.Next(6) != 0)
                        {
                            RoadSegment seg = world.AddRoad(grid[i, j], grid[i + di, j + dj]).Segments.Single();
                            if (random.Next(2) == 0)
                            {
                                world.Roads.SetSpeedLimit(seg.Id, 1 + (random.NextDouble() * 20));
                            }
                        }
                    }
                }
            }

            NodeId[] nodes = [.. world.Roads.Nodes.Select(n => n.Id).OrderBy(id => id.Value)];
            var technique = Instant.Technique();
            var vehicles = new List<Agent>();
            var occupied = new List<(int Segment, bool Forward, double At)>();
            for (int attempts = 0; attempts < 300 && vehicles.Count < 40; attempts++)
            {
                double speed = random.Next(10) == 0 ? 0 : 1 + (random.NextDouble() * 25);
                NodeId from = nodes[random.Next(nodes.Length)];
                Agent agent = technique.AddAgent(world, AgentKind.Vehicle, from, speed);
                if (!technique.Send(world, agent, nodes[random.Next(nodes.Length)]) || agent.State != AgentState.Travelling)
                {
                    technique.RemoveAgent(agent);
                    continue;
                }

                RouteStep step = agent.Route!.Steps[0];
                double at = random.NextDouble() * step.Length;
                if (occupied.Any(o => o.Segment == step.Segment.Value && o.Forward == step.Forward && Math.Abs(o.At - at) < Spacing + 0.5))
                {
                    technique.RemoveAgent(agent);
                    continue;
                }

                occupied.Add((step.Segment.Value, step.Forward, at));
                agent.DistanceOnStep = at;
                vehicles.Add(agent);
            }

            var checker = new Checker(Spacing, output);
            checker.Observe(world.Roads, vehicles, 1000 + seed, 0);
            var lastProgress = new Dictionary<int, (Route Route, double Progress)>();
            for (int tick = 1; tick <= 300; tick++)
            {
                double dt = random.Next(4) switch { 0 => 0.1, 1 => 0.5, 2 => 1, _ => 3 };
                technique.Step(world, dt);
                checker.Observe(world.Roads, vehicles, 1000 + seed, tick);
                foreach (Agent v in vehicles.Where(v => v.State == AgentState.Travelling))
                {
                    if (lastProgress.TryGetValue(v.Id.Value, out var before) && ReferenceEquals(before.Route, v.Route))
                    {
                        Assert.True(v.Progress >= before.Progress - 1e-9, $"seed {seed} tick {tick}: {v.Id} went backwards");
                        Assert.True(v.Progress - before.Progress <= (v.Speed * dt) + 1e-6, $"seed {seed} tick {tick}: {v.Id} moved too far");
                    }

                    lastProgress[v.Id.Value] = (v.Route!, v.Progress);
                }

                foreach (Agent v in vehicles.Where(v => v.State != AgentState.Travelling))
                {
                    technique.Send(world, v, nodes[random.Next(nodes.Length)]);
                }
            }
        }
    }

    /// <summary>Distance along b's route from b to the leader, or NaN if the leader's lane isn't ahead of b on its route.</summary>
    private static double RouteGap((Route Route, int Step, double At) b, (Route Route, int Step, double At) leader)
    {
        RouteStep leaderStep = leader.Route.Steps[leader.Step];
        double offset = -b.At;
        for (int i = b.Step; i < b.Route.Steps.Count; i++)
        {
            RouteStep st = b.Route.Steps[i];
            if (st.Segment == leaderStep.Segment && st.Forward == leaderStep.Forward)
            {
                double gap = offset + leader.At;
                if (i > b.Step || gap >= 0)
                {
                    return gap;
                }
            }

            offset += st.Length;
        }

        return double.NaN;
    }

    // Checks, for every vehicle, the gap to the vehicle ahead on its route (same lane, or the rearmost vehicle of the next lane that has one).
    private sealed class Checker(double spacing, ITestOutputHelper? output = null)
    {
        private Dictionary<int, (Route Route, int Step, double At)> _previous = [];
        public int Exempt;

        public void Observe(RoadNetwork roads, List<Agent> agents, int seed, int tick)
        {
            List<Agent> travelling = [.. agents.Where(a => a.State == AgentState.Travelling && TrafficChecks.IsOnTheRoad(roads, a))];
            var lanes = travelling.GroupBy(a => (a.Route!.Steps[a.StepIndex].Segment.Value, a.Route.Steps[a.StepIndex].Forward)).ToDictionary(g => g.Key, g => g.ToList());
            foreach (Agent b in travelling)
            {
                Assert.True(double.IsFinite(b.Position.X) && double.IsFinite(b.Position.Y) && double.IsFinite(b.CurrentSpeed), $"seed {seed} tick {tick}: non-finite state");
                RouteStep step = b.Route!.Steps[b.StepIndex];
                Assert.InRange(b.DistanceOnStep, 0, step.Length);

                Agent? leader = null;
                double gap = double.NaN;
                Agent? same = lanes[(step.Segment.Value, step.Forward)].Where(o => o != b && (o.DistanceOnStep > b.DistanceOnStep || (o.DistanceOnStep == b.DistanceOnStep && o.Id.Value < b.Id.Value))).OrderBy(o => o.DistanceOnStep).ThenByDescending(o => o.Id.Value).FirstOrDefault();
                if (same is not null)
                {
                    gap = same.DistanceOnStep - b.DistanceOnStep;
                    leader = same;
                }
                else
                {
                    double offset = step.Length - b.DistanceOnStep;
                    for (int i = b.StepIndex + 1; i < b.Route.Steps.Count && leader is null; i++)
                    {
                        RouteStep next = b.Route.Steps[i];
                        if (lanes.TryGetValue((next.Segment.Value, next.Forward), out List<Agent>? list))
                        {
                            leader = list.OrderBy(o => o.DistanceOnStep).ThenByDescending(o => o.Id.Value).First();
                            gap = offset + leader.DistanceOnStep;
                        }

                        offset += next.Length;
                    }
                }

                if (leader is null || gap >= spacing - 1e-6)
                {
                    continue;
                }

                double before = double.NaN;
                if (_previous.TryGetValue(b.Id.Value, out var pb) && _previous.TryGetValue(leader.Id.Value, out var pl))
                {
                    // A detour round a jam (decision 0028) can show a standing vehicle closer on the new route
                    // than on the old one, so measure both ticks along the new one.
                    if (!ReferenceEquals(pb.Route, b.Route) && b.StepIndex == 0 && pb.Route.Steps[pb.Step].Segment == step.Segment)
                    {
                        pb = (b.Route, 0, pb.At);
                    }

                    before = RouteGap(pb, pl);
                }

                if (double.IsNaN(before))
                {
                    Exempt++; // New to the road, or it came off another feeder this tick (see the cut-in probe).
                    continue;
                }

                if (gap < Math.Min(spacing, before) - 1e-6)
                {
                    output?.WriteLine($"FOLLOWER a{b.Id} step {b.StepIndex} d {b.DistanceOnStep:F3} spd {b.Speed:F2}; LEADER a{leader.Id} step {leader.StepIndex} d {leader.DistanceOnStep:F3} spd {leader.Speed:F2}; before {before:F3}");
                    Assert.Fail($"seed {seed} tick {tick}: vehicle {b.Id} is {gap:F3} m behind {leader.Id} (it was {before:F3} m)");
                }
            }

            _previous = travelling.ToDictionary(a => a.Id.Value, a => (a.Route!, a.StepIndex, a.DistanceOnStep));
        }
    }
}
