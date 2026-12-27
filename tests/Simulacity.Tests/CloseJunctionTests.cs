using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;
using Xunit.Abstractions;

namespace Simulacity.Tests;

/// <summary>
/// Junctions close together: signalled ones joined by a short link, and small rings of road (decision 0034).
/// </summary>
public class CloseJunctionTests(ITestOutputHelper output)
{
    private const double Radius = AgentOptions.DefaultJunctionRadius;

    private readonly World _world = new(new LandGrid(200, 200, 10));

    private NodeId Node(double x, double y) => _world.Roads.AddNode(new Point3(x, y, 0)).Id;

    private SegmentId Road(NodeId from, NodeId to) => _world.AddRoad(from, to).Segments.Single().Id;

    private void Signal(params NodeId[] nodes)
    {
        foreach (NodeId node in nodes)
        {
            _world.Roads.SetSignal(node, new TrafficSignal(TrafficSignal.DefaultGreenSeconds));
        }
    }

    private NodeId Arm(NodeId hub, double x, double y)
    {
        NodeId end = Node(x, y);
        Road(end, hub);
        return end;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void Two_signalled_crossroads_close_together_do_not_jam(double apart)
    {
        NodeId a = Node(500, 500), b = Node(500 + apart, 500);
        Road(a, b);
        NodeId[] ends =
        [
            Arm(a, 300, 500), Arm(a, 500, 300), Arm(a, 500, 700),
            Arm(b, 700 + apart, 500), Arm(b, 500 + apart, 300), Arm(b, 500 + apart, 700),
        ];
        Signal(a, b);

        Outcome outcome = Run(ends, perHour: 350);

        Assert.Equal(0, outcome.GaveUp);
        Assert.Equal(outcome.Spawned, outcome.Arrived);
        Assert.True(outcome.LastArrival < 1300, $"the last arrived at {outcome.LastArrival}");
    }

    [Theory]
    [InlineData(9)]
    [InlineData(14)]
    public void A_signalled_crossing_of_two_dual_carriageways_does_not_lock(double apart)
    {
        NodeId sw = Node(500, 500), se = Node(500 + apart, 500), ne = Node(500 + apart, 500 + apart), nw = Node(500, 500 + apart);
        Road(sw, se);
        Road(se, ne);
        Road(ne, nw);
        Road(nw, sw);
        NodeId[] ends = [Arm(sw, 300, 500), Arm(se, 500 + apart, 300), Arm(ne, 700 + apart, 500 + apart), Arm(nw, 500, 700 + apart)];
        Signal(sw, se, ne, nw);

        Outcome outcome = Run(ends, perHour: 500);

        Assert.Equal(0, outcome.GaveUp);
        Assert.Equal(outcome.Spawned, outcome.Arrived);
        Assert.True(outcome.LastArrival < 1400, $"the last arrived at {outcome.LastArrival}");
    }

    [Theory]
    [InlineData(12, 4)]
    [InlineData(20, 4)]
    [InlineData(20, 8)]
    public void A_busy_one_way_roundabout_does_not_lock(double radius, int nodes)
    {
        (NodeId[] ring, NodeId[] ends) = Roundabout(radius, nodes);

        Outcome outcome = Run(ends, perHour: 700, ring);

        // More than one lane can take, so some give up, but traffic never stops.
        Assert.True(outcome.LongestGap < 60, $"nothing arrived for {outcome.LongestGap} s");
        Assert.True(outcome.Arrived > outcome.Spawned * 0.9, $"{outcome.Arrived} of {outcome.Spawned} arrived");
    }

    [Fact]
    public void The_same_traffic_gives_the_same_result()
    {
        (NodeId[] ring, NodeId[] ends) = Roundabout(20, 4);

        Outcome first = Run(ends, perHour: 700, ring);
        Outcome second = Run(ends, perHour: 700, ring);

        Assert.Equal(first, second);
    }

    [Fact]
    public void A_short_road_between_signalled_junctions_is_never_red()
    {
        NodeId a = Node(500, 500), b = Node(520, 500), c = Node(560, 500);
        SegmentId link = Road(a, b), longer = Road(b, c);
        Arm(a, 500, 300);
        Arm(a, 500, 700);
        Arm(b, 520, 300);
        Arm(c, 560, 300);
        Arm(c, 560, 700);
        Signal(a, b, c);
        var signal = new TrafficSignal(TrafficSignal.DefaultGreenSeconds);

        var reds = new HashSet<SegmentId>();
        for (int second = 0; second < 100; second++)
        {
            foreach (NodeId node in (NodeId[])[a, b, c])
            {
                Junction junction = Junction.At(_world.Roads, node)!;
                reds.UnionWith(junction.Arms.Where(arm => !junction.IsGreen(arm, signal, second)).Select(arm => arm.Segment));
                Assert.DoesNotContain(junction.Arms, arm => arm.Segment == link && junction.IsAmber(arm, signal, second));
            }
        }

        Assert.DoesNotContain(link, reds);
        Assert.Contains(longer, reds);

        // Without signals at the other end it is like any other road.
        _world.Roads.SetSignal(a, null);
        Junction alone = Junction.At(_world.Roads, b)!;
        Assert.Contains(
            Enumerable.Range(0, 100), second => alone.Arms.Any(arm => arm.Segment == link && !alone.IsGreen(arm, signal, second)));
    }

    [Theory]
    [InlineData(2, true)] // It stays on for two roads of the ring.
    [InlineData(1, false)] // It turns off at the next node.
    public void No_more_vehicles_are_let_into_a_ring_that_is_full(int roadsOfIt, bool kept)
    {
        (NodeId[] ring, NodeId[] ends) = Roundabout(14, 4); // 79 m round, so room for three.
        var technique = new AgentTechnique(Instant.Options);
        Agent Put(NodeId[] through, double speed)
        {
            Agent agent = technique.AddAgent(_world, AgentKind.Vehicle, through[0], speed);
            Assert.True(technique.Send(_world, agent, through[1]));
            Follow(agent, through);
            return agent;
        }

        // Three that stand on the ring, away from where the next one wants to go.
        for (int i = 1; i < 4; i++)
        {
            Agent standing = Put([ring[i], ring[(i + 1) % 4], ring[(i + 2) % 4]], speed: 0);
            standing.DistanceOnStep = 10;
        }

        Agent coming = Put([ends[0], .. ring.Take(roadsOfIt + 1), ends[roadsOfIt]], speed: 10);
        coming.DistanceOnStep = 195;

        for (int tick = 0; tick < 20; tick++)
        {
            technique.Step(_world, 1);
        }

        Assert.Equal(kept, coming.State == AgentState.Travelling && coming.StepIndex == 0);
        if (kept)
        {
            Assert.Equal(200 - Radius, coming.DistanceOnStep, 6);
        }
    }

    // A ring of roads round (1000, 1000) with an approach at each quarter. Eight nodes have a separate way in
    // and way out, as a roundabout with splitter islands is drawn.
    private (NodeId[] Ring, NodeId[] Ends) Roundabout(double radius, int nodes)
    {
        NodeId[] ring = [.. Enumerable.Range(0, nodes).Select(i =>
            Node(1000 + (radius * Math.Cos(2 * Math.PI * i / nodes)), 1000 + (radius * Math.Sin(2 * Math.PI * i / nodes))))];
        for (int i = 0; i < nodes; i++)
        {
            Road(ring[i], ring[(i + 1) % nodes]);
        }

        var ends = new NodeId[4];
        for (int i = 0; i < 4; i++)
        {
            double angle = Math.PI / 2 * i;
            ends[i] = Node(1000 + ((radius + 200) * Math.Cos(angle)), 1000 + ((radius + 200) * Math.Sin(angle)));
            foreach (int at in nodes == 4 ? [i] : (int[])[2 * i, (2 * i) + 1])
            {
                Road(ends[i], ring[at]);
            }
        }

        return (ring, ends);
    }

    // Gives a vehicle a route along the given nodes, one road at a time.
    private void Follow(Agent agent, IReadOnlyList<NodeId> nodes) =>
        agent.Route = new Route(
            nodes[0], [.. nodes.Zip(nodes.Skip(1)).Select(pair => Router.FindRoute(_world.Roads, pair.First, pair.Second)!.Steps.Single())]);

    // There are no one-way roads yet, so vehicles are made to go round the ring the one way.
    private void GoRound(Agent agent, NodeId[] ring, NodeId from, NodeId to)
    {
        IReadOnlyList<RouteStep> direct = agent.Route!.Steps;
        int i = Array.IndexOf(ring, direct[0].To), last = Array.IndexOf(ring, direct[^1].From);
        List<NodeId> nodes = [from, ring[i]];
        while (i != last)
        {
            i = (i + 1) % ring.Length;
            nodes.Add(ring[i]);
        }

        nodes.Add(to);
        Follow(agent, nodes);
    }

    private sealed record Outcome(int Spawned, int Arrived, int GaveUp, int LastArrival, int LongestGap);

    // Vehicles set off from every end at a steady rate for 900 s, each to another end picked at random, and the
    // run goes on until the road is empty. Also checks that no two are ever closer than the spacing.
    private Outcome Run(NodeId[] ends, int perHour, NodeId[]? ring = null)
    {
        // Rerouting would send vehicles the wrong way round a one-way ring.
        var technique = new AgentTechnique(
            ring is null ? null : new AgentOptions { RerouteAfterSeconds = double.PositiveInfinity });
        var random = new Random(1);
        var live = new List<Agent>();
        var spacing = new VehicleQueueTests.SpacingChecker(technique.Options.MinimumSpacing);
        double[] due = [.. ends.Select(_ => random.NextDouble())];
        int spawned = 0, arrived = 0, gaveUp = 0, lastArrival = 0, longestGap = 0;
        for (int tick = 0; tick < 900 || live.Count > 0; tick++)
        {
            Assert.True(tick < 6000, $"{live.Count} still travelling");
            for (int i = 0; tick < 900 && i < ends.Length; i++)
            {
                due[i] += perHour / 3600.0;
                if (due[i] < 1)
                {
                    continue;
                }

                due[i]--;
                int to = random.Next(ends.Length - 1);
                to += to >= i ? 1 : 0;
                Agent agent = technique.AddAgent(_world, AgentKind.Vehicle, ends[i]);
                Assert.True(technique.Send(_world, agent, ends[to]));
                if (ring is not null)
                {
                    GoRound(agent, ring, ends[i], ends[to]);
                }

                live.Add(agent);
                spawned++;
            }

            technique.Step(_world, 1);
            spacing.Observe(live, _world.Roads);
            foreach (Agent agent in live.Where(a => a.State != AgentState.Travelling).ToList())
            {
                if (agent.GaveUp)
                {
                    gaveUp++;
                }
                else
                {
                    arrived++;
                    longestGap = Math.Max(longestGap, tick - lastArrival);
                    lastArrival = tick;
                }

                live.Remove(agent);
                technique.RemoveAgent(agent);
            }
        }

        output.WriteLine($"{arrived} of {spawned} arrived, {gaveUp} gave up, the last at {lastArrival} s, longest gap {longestGap} s");
        return new Outcome(spawned, arrived, gaveUp, lastArrival, longestGap);
    }
}
