using Simulacity.Contracts;
using Simulacity.Core.Agents;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Moving agents between snapshots in the 3D renderer, fed by the real simulation.</summary>
public class AgentAnimatorTests() : InterpreterTest(50, 40, (_, _) => Task.CompletedTask, new AgentTechnique(new AgentOptions()))
{
    private const double Fps = 30;

    private sealed record Drawn(int Frame, double Time, AgentPose Pose);

    // A crossroads with signals: vehicles going straight on, left and right, and cross traffic.
    private async Task<List<SimulationSnapshot>> RunCrossroadsAsync()
    {
        await RunAllAsync(
            "road 20,200 480,200", "road 270,40 270,360", "signals 270,200 15",
            "agent vehicle 20,200", "send a1 480,200", "agent vehicle 20,200", "send a2 270,360",
            "agent vehicle 20,200", "send a3 270,40", "agent vehicle 270,360", "send a4 270,40",
            "agent vehicle 270,40", "send a5 480,200", "agent vehicle 480,200", "send a6 20,200");
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        await RunAllAsync("run 50 1");
        return _publisher.Published;
    }

    // Plays snapshots a second apart, as a run at speed 1 would send them.
    private static Dictionary<int, List<Drawn>> Play(IReadOnlyList<SimulationSnapshot> snapshots)
    {
        var tracker = new SnapshotTracker();
        var animator = new AgentAnimator();
        var drawn = new Dictionary<int, List<Drawn>>();
        int next = 0;
        for (int frame = 0; frame < (snapshots.Count + 1) * Fps; frame++)
        {
            double now = frame / Fps;
            if (next < snapshots.Count && next <= now)
            {
                animator.Apply(tracker.Next(new ReceivedSnapshot(snapshots[next], next, 0)), next);
                next++;
            }

            foreach (AgentPose pose in animator.Step(now))
            {
                if (!drawn.TryGetValue(pose.Id, out List<Drawn>? list))
                {
                    drawn[pose.Id] = list = [];
                }

                list.Add(new Drawn(frame, animator.TimeAt(now), pose));
            }
        }

        return drawn;
    }

    private static double Distance(Position a, Position b) =>
        Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    [Fact]
    public async Task Vehicles_move_without_jumping_or_backing_up()
    {
        Dictionary<int, List<Drawn>> drawn = Play(await RunCrossroadsAsync());

        foreach (List<Drawn> frames in drawn.Values)
        {
            for (int i = 1; i < frames.Count; i++)
            {
                AgentPose a = frames[i - 1].Pose, b = frames[i].Pose;
                double moved = Distance(a.Front, b.Front);

                // 50 km/h is under half a metre a frame; pulling over to park adds a little.
                Assert.True(moved < 1.1, $"a{b.Id} moved {moved:F2} m in a frame at {frames[i].Time:F2} s");
                double forward = ((b.Front.X - a.Front.X) * (a.Front.X - a.Back.X)) + ((b.Front.Y - a.Front.Y) * (a.Front.Y - a.Back.Y));
                Assert.True(forward > -0.01, $"a{b.Id} went backwards at {frames[i].Time:F2} s");
            }
        }
    }

    [Fact]
    public async Task On_straight_road_vehicles_are_where_the_simulation_has_them_in_the_right_hand_lane()
    {
        List<SimulationSnapshot> snapshots = await RunCrossroadsAsync();
        Dictionary<int, List<Drawn>> drawn = Play(snapshots);

        // a1 drives east all the way: its front is the simulation's distance along, 1.625 m south of the middle.
        int checkedTicks = 0;
        foreach (SimulationSnapshot snapshot in snapshots)
        {
            AgentSnapshot agent = snapshot.Agents.Single(a => a.Id == 1);
            // It sets off from beside the dead end, a car's length along, where the simulation soon passes it.
            if (agent.State == AgentSnapshotState.Travelling && agent.CurrentSpeed > 1 && agent.Position.X is (> 60 and < 250) or (> 295 and < 430))
            {
                AgentPose pose = drawn[1].MinBy(d => Math.Abs(d.Time - snapshot.Tick))!.Pose;
                Assert.Equal(agent.Position.X, pose.Front.X, 0.5);
                Assert.Equal(200 - AgentAnimator.LaneOffset, pose.Front.Y, 0.05);
                checkedTicks++;
            }
        }

        Assert.True(checkedTicks > 10);
    }

    [Fact]
    public async Task Drawn_vehicles_never_overlap()
    {
        Dictionary<int, List<Drawn>> drawn = Play(await RunCrossroadsAsync());

        // The middles of two cars side by side are over 1.8 m apart, and in a queue 6.5 m.
        foreach (var moment in drawn.Values.SelectMany(frames => frames).GroupBy(d => d.Frame))
        {
            AgentPose[] cars = [.. moment.Select(d => d.Pose)];
            for (int i = 0; i < cars.Length; i++)
            {
                for (int j = i + 1; j < cars.Length; j++)
                {
                    double gap = Distance(Middle(cars[i]), Middle(cars[j]));
                    Assert.True(gap > 1.8, $"a{cars[i].Id} and a{cars[j].Id} are {gap:F2} m apart in frame {moment.Key}");
                }
            }
        }

        static Position Middle(AgentPose pose)
        {
            double length = Distance(pose.Front, pose.Back);
            return PolylinePath.Lerp(pose.Front, pose.Back, 2.25 / length);
        }
    }

    // Three set off from a dead end at once, wait at a junction for each other and arrive at another dead end.
    private async Task<List<SimulationSnapshot>> RunQueueAsync()
    {
        await RunAllAsync(
            "road 20,200 300,200", "road 150,100 150,300",
            "agent vehicle 20,200", "send a1 300,200", "agent vehicle 20,200", "send a2 300,200",
            "agent vehicle 20,200", "send a3 150,300", "agent vehicle 150,100", "send a4 150,300");
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        await RunAllAsync("run 60 1");
        return _publisher.Published;
    }

    [Fact]
    public async Task Every_vehicle_is_drawn_in_every_frame_without_overlapping()
    {
        Dictionary<int, List<Drawn>> drawn = Play(await RunQueueAsync());

        Assert.Equal(4, drawn.Count);
        Assert.All(drawn.Values, frames => Assert.Equal((int)(62 * Fps), frames.Count));
        foreach (var moment in drawn.Values.SelectMany(frames => frames).GroupBy(d => d.Frame))
        {
            AgentPose[] cars = [.. moment.Select(d => d.Pose)];
            for (int i = 0; i < cars.Length; i++)
            {
                for (int j = i + 1; j < cars.Length; j++)
                {
                    double gap = Distance(cars[i].Front, cars[j].Front);
                    Assert.True(gap > 1.8, $"a{cars[i].Id} and a{cars[j].Id} are {gap:F2} m apart in frame {moment.Key}");
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Arriving_vehicles_follow_the_simulation_to_the_end_and_roll_into_their_spot(bool queue)
    {
        List<SimulationSnapshot> snapshots = queue ? await RunQueueAsync() : await RunCrossroadsAsync();
        Dictionary<int, List<Drawn>> drawn = Play(snapshots);

        foreach ((int id, List<Drawn> frames) in drawn)
        {
            AgentSnapshot[] states = [.. snapshots.Select(s => s.Agents.Single(a => a.Id == id))];
            int arrival = Array.FindIndex(states, a => a.State == AgentSnapshotState.Arrived);
            Assert.True(arrival > 4);
            long arrives = snapshots[arrival].Tick;
            Position end = states[arrival].Position;

            // Braking for the end of the route is the simulation's: the front is where it has it, plus its lane.
            for (int i = arrival - 4; i < arrival; i++)
            {
                Position front = frames.MinBy(d => Math.Abs(d.Time - snapshots[i].Tick))!.Pose.Front;
                Assert.InRange(Distance(front, states[i].Position), 0, AgentAnimator.LaneOffset + 1);
                double ahead = ((front.X - states[i].Position.X) * Math.Cos(states[i].Heading))
                    + ((front.Y - states[i].Position.Y) * Math.Sin(states[i].Heading));
                Assert.InRange(ahead, -1, 1);
            }

            // Then, at no more than the speed it turns off at, gently to a stand past the node.
            var speeds = new List<double>();
            Position[] after = [.. frames.Where(d => d.Time >= arrives).Select(d => d.Pose.Front)];
            for (int i = 10; i < after.Length; i += 10)
            {
                speeds.Add(Distance(after[i - 10], after[i]) * Fps / 10);
            }

            Assert.All(speeds, speed => Assert.InRange(speed, 0, 4.5));
            Assert.All(speeds.Zip(speeds.Skip(1)), pair => Assert.True(pair.First - pair.Second < 1.3, $"a{id} stops dead from {pair.First:F1} m/s"));
            Assert.Equal(0, speeds[^1], 0.01);
            Assert.InRange(Distance(after[^1], end), 5, 40);
        }
    }

    [Fact]
    public async Task One_pulling_out_beside_a_standing_queue_is_not_held_by_those_behind_it()
    {
        // Eastbound vehicles queue at a red light, and then one sets off eastward from the junction itself,
        // out of a spot beside the queue. The simulation has them all behind it.
        await RunAllAsync(
            "road 20,200 300,200", "road 150,100 150,300", "signals 150,200 45",
            "agent vehicle 150,100", "send a1 150,300",
            "agent vehicle 20,200", "send a2 300,200", "agent vehicle 20,200", "send a3 300,200");
        _publisher.Published.Clear();
        await RunAllAsync("run 25 1", "agent vehicle 150,200", "send a4 300,200", "run 12 1");
        List<SimulationSnapshot> snapshots = _publisher.Published;
        Dictionary<int, List<Drawn>> drawn = Play(snapshots);

        SimulationSnapshot last = snapshots[^1];
        AgentSnapshot simulated = last.Agents.Single(a => a.Id == 4);
        Assert.True(simulated.Position.X > 200, $"the simulation has it at {simulated.Position.X:F0}");
        Assert.Contains(last.Agents, a => a.Id == 2 && a.Position.X < 150 && a.CurrentSpeed < 0.1);
        Assert.InRange(simulated.Position.X - drawn[4][^1].Pose.Front.X, -2, 2);
    }

    [Fact]
    public async Task One_first_out_of_a_dead_end_row_is_not_held_by_those_pulling_out_ahead_of_it()
    {
        // Four set off from one dead end at once on a slow road. They wait in a row beside it with the first to
        // go at the back, so the others must stay in their spots until those in front have come by.
        await RunAllAsync(
            "road 100,200 300,200 limit=10",
            "agent vehicle 100,200", "send a1 300,200", "agent vehicle 100,200", "send a2 300,200",
            "agent vehicle 100,200", "send a3 300,200", "agent vehicle 100,200", "send a4 300,200");
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        await RunAllAsync("run 40 1");
        List<SimulationSnapshot> snapshots = _publisher.Published;
        Dictionary<int, List<Drawn>> drawn = Play(snapshots);

        foreach (SimulationSnapshot snapshot in snapshots.Where(s => s.Tick >= 8))
        {
            double simulated = snapshot.Agents.Single(a => a.Id == 1).Position.X;
            double front = drawn[1].MinBy(d => Math.Abs(d.Time - snapshot.Tick))!.Pose.Front.X;
            Assert.InRange(front - simulated, -1.5, 1.5);
        }

        foreach (var moment in drawn.Values.SelectMany(frames => frames).GroupBy(d => d.Frame))
        {
            AgentPose[] cars = [.. moment.Select(d => d.Pose)];
            for (int i = 0; i < cars.Length; i++)
            {
                for (int j = i + 1; j < cars.Length; j++)
                {
                    bool overlap = Math.Abs(cars[i].Front.X - cars[j].Front.X) < 4.4
                        && Math.Abs(cars[i].Front.Y - cars[j].Front.Y) < 1.75;
                    Assert.False(overlap, $"a{cars[i].Id} and a{cars[j].Id} overlap in frame {moment.Key}");
                }
            }
        }
    }

    [Fact]
    public async Task A_turn_is_drawn_from_where_it_starts()
    {
        List<SimulationSnapshot> snapshots = await RunCrossroadsAsync();
        Dictionary<int, List<Drawn>> drawn = Play(snapshots);

        // a3 turns right, south, at (270, 200). It never strays past the lane it turns into or goes back to it.
        Assert.Contains(snapshots.SelectMany(s => s.Agents), a => a.Id == 3 && a.OnRoad is { Next: not null });
        // Not looking at its end, where it turns round at the dead end.
        Assert.All(drawn[3].Where(d => d.Pose.Front.Y > 80), d => Assert.True(d.Pose.Front.X < 270 - AgentAnimator.LaneOffset + 0.3, $"at x {d.Pose.Front.X:F2}"));
    }

    [Fact]
    public async Task At_a_dead_end_vehicles_wait_and_park_beside_the_road_not_past_its_end()
    {
        // Five set off from one end of a road and park at the other.
        var commands = new List<string> { "road 100,200 300,200" };
        for (int i = 1; i <= 5; i++)
        {
            commands.AddRange(["agent vehicle 100,200", $"send a{i} 300,200"]);
        }

        await RunAllAsync([.. commands]);
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        await RunAllAsync("run 90 1");
        Dictionary<int, List<Drawn>> drawn = Play(_publisher.Published);

        foreach (Drawn d in drawn.Values.SelectMany(frames => frames))
        {
            // A turn begun late swings a little past the end.
            Assert.InRange(d.Pose.Front.X, 99.9, 305);
            Assert.InRange(d.Pose.Back.X, 99.9, 305);
        }

        foreach (List<Drawn> frames in drawn.Values)
        {
            // Waiting and parked: beside the road, clear of its lanes, facing the way out.
            Assert.True(frames[0].Pose.Front.Y < 200 - RoadDimensions.HalfWidth, $"waits at y {frames[0].Pose.Front.Y:F2}");
            AgentPose parked = frames[^1].Pose;
            Assert.True(parked.Front.Y > 200 + RoadDimensions.HalfWidth, $"parks at y {parked.Front.Y:F2}");
            Assert.True(parked.Front.X < parked.Back.X);
        }

        AssertApart([.. drawn.Values.Select(frames => frames[^1].Pose)]);
    }

    [Fact]
    public async Task Opposite_left_turns_pass_each_other()
    {
        await RunAllAsync(
            "road 100,200 400,200", "road 250,50 250,350",
            "agent vehicle 100,200", "send a1 250,350", "agent vehicle 400,200", "send a2 250,50");
        _publisher.Published.Clear();
        await _interpreter.PublishAsync();
        await RunAllAsync("run 40 1");
        Dictionary<int, List<Drawn>> drawn = Play(_publisher.Published);

        foreach (var moment in drawn.Values.SelectMany(frames => frames).GroupBy(d => d.Frame))
        {
            AssertApart([.. moment.Select(d => d.Pose)]);
        }
    }

    // No two vehicles' middles come within a car's width of each other.
    private static void AssertApart(AgentPose[] cars)
    {
        for (int i = 0; i < cars.Length; i++)
        {
            for (int j = i + 1; j < cars.Length; j++)
            {
                double gap = Distance(
                    PolylinePath.Lerp(cars[i].Front, cars[i].Back, 0.75), PolylinePath.Lerp(cars[j].Front, cars[j].Back, 0.75));
                Assert.True(gap > 1.75, $"a{cars[i].Id} and a{cars[j].Id} are {gap:F2} m apart");
            }
        }
    }

    [Fact]
    public async Task A_step_is_shown_at_once()
    {
        await RunAllAsync("road 20,200 480,200", "agent vehicle 20,200", "send a1 480,200");
        var tracker = new SnapshotTracker();
        var animator = new AgentAnimator();
        await RunAllAsync("step 2");
        animator.Apply(tracker.Next(new ReceivedSnapshot(_publisher.Published[^1], 0, 0)), 0);
        await RunAllAsync("step 10");
        animator.Apply(tracker.Next(new ReceivedSnapshot(_publisher.Published[^1], 1, 0)), 1);

        AgentPose pose = Assert.Single(animator.Step(1));

        Assert.Equal(_publisher.Published[^1].Agents[0].Position.X, pose.Front.X, 0.01);
    }

    [Fact]
    public void A_place_on_a_road_travelled_backwards_is_measured_from_its_end()
    {
        Position[] points = [new(0, 0, 0), new(10, 0, 0), new(40, 0, 0)];
        var roads = new RoadsSnapshot(
            [new(1, points[0]), new(2, points[2])],
            [new RoadSegmentSnapshot(1, 1, 2, points, [new(RoadLevelKind.Ground, points)])]);
        var land = new LandSnapshot(5, 1, 10, [.. Enumerable.Repeat(LandKind.Ground, 5)], [.. new double[12]]);
        var network = new LaneNetwork(roads, new TerrainSurface(land));

        Position point = network.LanePoint(new Leg(1, Forward: false), 5, 1.625);

        Assert.Equal(35, point.X, 0.001);
        Assert.Equal(1.625, point.Y, 0.001);
    }

    [Fact]
    public void The_playback_clock_never_stops_or_jumps_when_snapshots_arrive_unevenly()
    {
        var clock = new PlaybackClock();
        clock.Reset(0, 0);
        double[] arrivals = [0.1, 0.22, 0.31, 0.45, 0.52, 0.65];
        int next = 0;
        double last = 0;
        for (double now = 0; now < 0.66; now += 1.0 / 120)
        {
            while (next < arrivals.Length && arrivals[next] <= now)
            {
                clock.Add(next + 1, arrivals[next], 0.1);
                next++;
            }

            double time = clock.TimeAt(now);
            Assert.InRange(time - last, 0, 0.25);
            last = time;
        }

        Assert.Equal(5, last, 1.0);
    }
}
