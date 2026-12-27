using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Lane-aware junction rules, left-turn stages and offsets (decision 0038).</summary>
public class SignalPhaseTests : RoadNetworkTest
{
    private NodeId _centre;

    // A crossroads at the origin with the given lanes each way, its arms in the order south, east, north, west.
    private (Junction Junction, JunctionArm[] Arms) Crossroads(int lanes = 1, double length = 100)
    {
        _centre = Node(0, 0);
        var arms = new List<JunctionArm>();
        foreach ((double x, double y) in new[] { (0.0, -1.0), (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0) })
        {
            SegmentId road = Segment(_centre, Node(x * length, y * length));
            _roads.SetLanes(road, lanes, lanes);
            arms.Add(new JunctionArm(road, true));
        }

        return (Junction.At(_roads, _centre)!, [.. arms]);
    }

    [Fact]
    public void With_one_lane_each_way_movements_conflict_as_they_did_without_lanes()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads();
        JunctionArm?[] ends = [null, .. arms];
        List<JunctionArm> order = [.. junction.Arms];

        foreach (Movement a in Movements(ends))
        {
            foreach (Movement b in Movements(ends))
            {
                Assert.Equal(Expected(a, b), junction.Conflicts(a, b));
            }
        }

        static IEnumerable<Movement> Movements(JunctionArm?[] ends) =>
            from i in ends from o in ends select new Movement(i, o);

        // Decision 0031's rule: each arm has one point for leaving and then one for arriving.
        bool Expected(Movement a, Movement b)
        {
            if (a.In == b.In)
            {
                return false;
            }

            if (a.In is not { } aIn || a.Out is not { } aOut || b.In is not { } bIn || b.Out is not { } bOut
                || aIn == aOut || bIn == bOut || aOut == bOut)
            {
                return true;
            }

            int start = (2 * order.IndexOf(aIn)) + 1, end = 2 * order.IndexOf(aOut);
            bool Between(int point) => point > Math.Min(start, end) && point < Math.Max(start, end);
            return Between((2 * order.IndexOf(bIn)) + 1) != Between(2 * order.IndexOf(bOut));
        }
    }

    [Fact]
    public void Lanes_conflict_where_their_paths_cross_or_end_in_the_same_lane()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        (JunctionArm s, JunctionArm e, JunctionArm n, JunctionArm w) = (arms[0], arms[1], arms[2], arms[3]);

        // Two lanes side by side going straight on don't touch, but do if they end in one lane or swap over.
        Assert.False(junction.Conflicts(new(w, e, 0, 0), new(w, e, 1, 1)));
        Assert.True(junction.Conflicts(new(w, e, 0, 0), new(w, e, 1, 0)));
        Assert.True(junction.Conflicts(new(w, e, 0, 1), new(w, e, 1, 0)));

        // In one lane they follow each other, wherever they are going.
        Assert.False(junction.Conflicts(new(w, n, 1, 0), new(w, s, 1, 0)));

        // Turning right from the left lane across one turning left from the right lane.
        Assert.True(junction.Conflicts(new(w, s, 0, 0), new(w, n, 1, 0)));
        Assert.False(junction.Conflicts(new(w, n, 0, 0), new(w, s, 1, 1)));

        // Opposing double left turns pass each other.
        Assert.False(junction.Conflicts(new(w, n, 0, 0), new(e, s, 0, 0)));
        Assert.False(junction.Conflicts(new(w, n, 1, 1), new(e, s, 1, 1)));

        // A right turn into the kerb lane and a left turn into the other lane of the same road don't meet.
        Assert.False(junction.Conflicts(new(w, s, 1, 1), new(e, s, 0, 0)));
        Assert.True(junction.Conflicts(new(w, s, 1, 0), new(e, s, 0, 0)));
    }

    [Fact]
    public void Left_turn_lanes_get_a_stage_of_their_own_before_their_roads()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        var signal = new TrafficSignal(10, 4);
        _roads.SetSignal(_centre, signal);
        (JunctionArm south, JunctionArm west) = (arms[0], arms[3]);

        // North and south: left 0-9, through 9-24. East and west: left 24-33, through 33-48.
        Assert.Equal(2, junction.LeftStageCount(signal));
        Assert.Equal(48, junction.CycleSeconds(signal));
        for (int t = 0; t < 96; t++)
        {
            int into = t % 48;
            Assert.Equal(into < 4, junction.IsGreen(south, 0, signal, t));
            Assert.Equal(into is >= 4 and < 7, junction.IsAmber(south, 0, signal, t));
            Assert.Equal(into is >= 9 and < 19, junction.IsGreen(south, 1, signal, t));
            Assert.Equal(into is >= 9 and < 19, junction.IsGreen(south, signal, t));
            Assert.Equal(into is >= 19 and < 22, junction.IsAmber(south, 1, signal, t));
            Assert.Equal(into is >= 24 and < 28, junction.IsGreen(west, 0, signal, t));
            Assert.Equal(into is >= 33 and < 43, junction.IsGreen(west, 1, signal, t));
        }
    }

    [Fact]
    public void A_left_turn_stage_nobody_calls_for_goes_to_traffic_going_straight_on()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        var signal = new TrafficSignal(10, 4);
        _roads.SetSignal(_centre, signal);
        LeftStage first = Assert.Single(junction.LeftStagesStarting(signal, 0, 0));
        junction.CallLeftStage(first, []);
        (JunctionArm south, JunctionArm north) = (arms[0], arms[2]);

        for (int t = 0; t < 48; t++)
        {
            foreach (JunctionArm arm in new[] { south, north })
            {
                Assert.False(junction.IsGreen(arm, 0, signal, t) || junction.IsAmber(arm, 0, signal, t));
                Assert.Equal(t < 19, junction.IsGreen(arm, 1, signal, t));
                Assert.Equal(t is >= 19 and < 22, junction.IsAmber(arm, 1, signal, t));
            }
        }

        // The call was for that turn of the cycle only: the next has the programmed stages.
        Assert.True(junction.IsGreen(south, 0, signal, 48));
        Assert.False(junction.IsGreen(south, 1, signal, 48));
        Assert.Equal(48, junction.CycleSeconds(signal));
    }

    [Fact]
    public void A_left_turn_stage_called_for_by_one_side_lets_that_side_go_ahead_of_the_other()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        var signal = new TrafficSignal(10, 4);
        _roads.SetSignal(_centre, signal);
        (JunctionArm south, JunctionArm north) = (arms[0], arms[2]);
        junction.CallLeftStage(Assert.Single(junction.LeftStagesStarting(signal, 0, 0)), [south]);

        for (int t = 0; t < 24; t++)
        {
            Assert.Equal(t < 4, junction.IsGreen(south, 0, signal, t));
            Assert.Equal(t is >= 4 and < 7, junction.IsAmber(south, 0, signal, t));
            Assert.Equal(t < 19, junction.IsGreen(south, 1, signal, t));
            Assert.False(junction.IsGreen(north, 0, signal, t));
            Assert.Equal(t is >= 9 and < 19, junction.IsGreen(north, 1, signal, t));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Whatever_is_called_for_no_left_turn_is_green_with_traffic_it_crosses(bool southCalls, bool northCalls)
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        var signal = new TrafficSignal(10, 4);
        _roads.SetSignal(_centre, signal);
        junction.CallLeftStage(
            Assert.Single(junction.LeftStagesStarting(signal, 0, 0)),
            arms.Where((_, i) => (i == 0 && southCalls) || (i == 2 && northCalls)));
        junction.CallLeftStage(
            Assert.Single(junction.LeftStagesStarting(signal, 1, 24)),
            arms.Where((_, i) => (i == 1 && southCalls) || (i == 3 && northCalls)));

        var movements =
            from i in arms
            from o in arms
            where i != o
            from lane in junction.InLanes(new Movement(i, o))
            select new Movement(i, o, lane, junction.OutLane(new Movement(i, o), lane));
        foreach (int t in Enumerable.Range(0, 48))
        {
            Movement[] lit = [.. movements.Where(m =>
                junction.IsGreen(m.In!.Value, m.InLane, signal, t) || junction.IsAmber(m.In!.Value, m.InLane, signal, t))];

            // Right turns, and left turns from a shared lane, give way as always. A lane only for turning left
            // never has to: nothing lit crosses it or ends where it does.
            Assert.All(
                lit.Where(m => junction.ArrowsAt(m.In!.Value)[m.InLane] == TurnArrows.Left),
                left => Assert.All(lit, other => Assert.False(
                    other.In != left.In && junction.TurnOf(other.In!.Value, other.Out!.Value) == TurnArrows.Through
                        && junction.Conflicts(left, other))));
        }
    }

    [Fact]
    public void Without_a_left_only_lane_the_left_time_changes_nothing()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads();
        var signal = new TrafficSignal(20, 8);

        Assert.Equal(0, junction.LeftStageCount(signal));
        Assert.Equal(50, junction.CycleSeconds(signal));
        Assert.All(Enumerable.Range(0, 100), t => Assert.All(arms, arm =>
            Assert.Equal(junction.IsGreen(arm, new TrafficSignal(20), t), junction.IsGreen(arm, 0, signal, t))));
    }

    [Fact]
    public void The_offset_shifts_the_cycle_later()
    {
        (Junction junction, JunctionArm[] arms) = Crossroads(2);
        var signal = new TrafficSignal(10, 4);
        var later = signal with { OffsetSeconds = 100 };

        for (int t = 0; t < 100; t++)
        {
            Assert.All(arms, arm =>
            {
                Assert.Equal(junction.IsGreen(arm, 0, signal, t), junction.IsGreen(arm, 0, later, t + 100));
                Assert.Equal(junction.IsGreen(arm, 1, signal, t + 48 - (100 % 48)), junction.IsGreen(arm, 1, later, t));
                Assert.Equal(junction.IsAmber(arm, signal, t), junction.IsAmber(arm, later, t + 100));
            });
        }
    }

    [Fact]
    public void A_short_link_is_never_red_in_any_lane()
    {
        (_, JunctionArm[] arms) = Crossroads(2, length: 20);
        NodeId south = _roads.GetSegment(arms[0].Segment).End;
        Segment(south, Node(-100, -20));
        Segment(south, Node(100, -20));
        var signal = new TrafficSignal(10, 4);
        _roads.SetSignal(_centre, signal);
        _roads.SetSignal(south, signal);
        Junction junction = Junction.At(_roads, _centre)!;

        Assert.All(Enumerable.Range(0, 60), t =>
        {
            Assert.True(junction.IsGreen(arms[0], 0, signal, t) && junction.IsGreen(arms[0], 1, signal, t));
            Assert.False(junction.IsAmber(arms[0], 0, signal, t));
        });
    }
}
