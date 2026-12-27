using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>Where the 3D renderer draws vehicles on roads with more than one lane.</summary>
public class RendererLaneDrawingTests
{
    private const double Fps = 30;

    private static readonly LandSnapshot Land =
        new(60, 40, 10, [.. Enumerable.Repeat(LandKind.Ground, 2400)], [.. new double[61 * 41]]);

    private static readonly Guid World = Guid.NewGuid();

    // One road east along y = 200 with three lanes each way.
    private static readonly RoadsSnapshot Roads = MakeRoads();

    private static RoadsSnapshot MakeRoads()
    {
        Position[] points = [new(0, 200, 0), new(600, 200, 0)];
        return new(
            [new(1, points[0]), new(2, points[1])],
            [new RoadSegmentSnapshot(1, 1, 2, points, [new(RoadLevelKind.Ground, points)]) { LanesForward = 3, LanesBackward = 3 }]);
    }

    private static SimulationSnapshot At(int tick, double x, int lane, double speed) => new(tick, Land, Roads)
    {
        PlaybackSpeed = 1,
        Revisions = new(World, 1, 1, 1),
        Agents =
        [
            new AgentSnapshot(1, AgentSnapshotKind.Vehicle, new(x, 200, 0), 0, AgentSnapshotState.Travelling)
            {
                CurrentSpeed = speed,
                OnRoad = new RoadLocationSnapshot(1, true, x) { Lane = lane, IsLast = true },
            },
        ],
    };

    private static List<AgentPose> Play(IReadOnlyList<SimulationSnapshot> snapshots)
    {
        var tracker = new SnapshotTracker();
        var animator = new AgentAnimator();
        var drawn = new List<AgentPose>();
        for (int frame = 0; frame < (snapshots.Count + 1) * Fps; frame++)
        {
            double now = frame / Fps;
            if (frame % (int)Fps == 0 && frame / (int)Fps < snapshots.Count)
            {
                animator.Apply(tracker.Next(new ReceivedSnapshot(snapshots[frame / (int)Fps], now, 0)), now);
            }

            drawn.Add(Assert.Single(animator.Step(now)));
        }

        return drawn;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void A_vehicle_is_drawn_in_the_middle_of_its_lane(int lane)
    {
        List<AgentPose> drawn = Play([.. Enumerable.Range(0, 5).Select(t => At(t, 100 + (10 * t), lane, 10))]);

        Assert.All(drawn, pose => Assert.Equal(200 - RoadDimensions.LaneCentre(lane), pose.Front.Y, 3));
        Assert.All(drawn, pose => Assert.Equal(pose.Front.Y, pose.Back.Y, 3));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public void A_change_of_lane_is_drawn_as_a_move_across_that_takes_a_while(double speed)
    {
        // In lane 0 for three ticks, then in lane 1.
        List<AgentPose> drawn = Play(
            [.. Enumerable.Range(0, 8).Select(t => At(t, 100 + (speed * t), t < 3 ? 0 : 1, speed))]);

        double from = 200 - RoadDimensions.LaneCentre(0), to = 200 - RoadDimensions.LaneCentre(1);
        Assert.Equal(from, drawn[0].Front.Y, 3);
        Assert.Equal(to, drawn[^1].Front.Y, 3);
        for (int i = 1; i < drawn.Count; i++)
        {
            Assert.InRange(drawn[i - 1].Front.Y - drawn[i].Front.Y, -0.001, 0.15);

            // It stays where the data has it along the road.
            Assert.InRange(drawn[i].Front.X - drawn[i - 1].Front.X, -0.001, (speed / Fps) + 0.001);
        }

        int moving = drawn.Count(pose => pose.Front.Y < from - 0.01 && pose.Front.Y > to + 0.01);
        Assert.InRange(moving, Fps, 2 * Fps);
    }

    [Fact]
    public void A_parked_vehicle_stands_off_the_kerb_of_a_wide_road()
    {
        SimulationSnapshot parked = new(0, Land, Roads)
        {
            Agents = [new AgentSnapshot(1, AgentSnapshotKind.Vehicle, new(0, 200, 0), 0, AgentSnapshotState.Idle)],
        };

        AgentPose pose = Assert.Single(Play([parked]).Take(1));

        Assert.True(Math.Abs(200 - pose.Front.Y) > RoadDimensions.OuterHalfWidthFor(3) - 0.001, $"at y {pose.Front.Y:F2}");
    }

    [Fact]
    public void A_turn_leaves_from_its_lane_and_ends_in_the_next_one()
    {
        Position node = new(300, 200, 0);
        Position[] west = [new(0, 200, 0), node], south = [node, new(300, 0, 0)];
        var roads = new RoadsSnapshot(
            [new(1, west[0]), new(2, node), new(3, south[1])],
            [
                new RoadSegmentSnapshot(1, 1, 2, west, [new(RoadLevelKind.Ground, west)]) { LanesForward = 3 },
                new RoadSegmentSnapshot(2, 2, 3, south, [new(RoadLevelKind.Ground, south)]) { LanesForward = 2 },
            ]);
        var network = new LaneNetwork(roads, new TerrainSurface(Land));
        double into = RoadDimensions.LaneCentre(2), onto = RoadDimensions.LaneCentre(1);
        var track = new LaneTrack(network, [new Leg(1, true), new Leg(2, true)], [into, onto]);

        // Where vehicles wait, it is as far along as the simulation has it, give or take the start of the turn.
        Assert.Equal(296, track.At(296).X, 1.0);
        Position before = track.At(250), after = track.At(350);
        Assert.Equal(200 - into, before.Y, 3);
        Assert.Equal(300 - onto, after.X, 3);
        Position last = before;
        for (double d = 250.5; d <= 350; d += 0.5)
        {
            Position point = track.At(d);
            Assert.True(point.X >= last.X - 0.01 || point.X >= 300 - onto - 0.5, $"turns back at {d}: x {point.X:F2}");
            Assert.True(point.Y <= last.Y + 0.01, $"turns back at {d}: y {point.Y:F2}");
            last = point;
        }
    }
}
