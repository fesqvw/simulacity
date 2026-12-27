using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Tests;

/// <summary>The words over the 3D renderer's picture.</summary>
public class HudTextTests
{
    private static SimulationSnapshot Snapshot(long tick = 0, params AgentSnapshot[] agents) =>
        new(tick, new LandSnapshot(1, 1, 10, [LandKind.Ground], [0, 0, 0, 0]), new RoadsSnapshot([], []))
        {
            Agents = agents,
        };

    private static AgentSnapshot Agent(AgentSnapshotKind kind, bool blocked = false, double speed = 0) =>
        new(1, kind, new Position(0, 0, 0), 0, AgentSnapshotState.Travelling) { IsBlocked = blocked, CurrentSpeed = speed };

    [Fact]
    public void Heading_is_the_day_and_time_or_else_the_elapsed_time()
    {
        Assert.Equal("Elapsed 1:02:03", HudText.Heading(Snapshot(3723)));
        Assert.Equal("Day 2  07:30", HudText.Heading(Snapshot() with { Clock = new ClockSnapshot(2, 7.5) }));
        Assert.Equal("Tick 90   Elapsed 0:01:30", HudText.Progress(Snapshot(90)));
    }

    [Fact]
    public void A_run_whose_next_frame_is_overdue_is_paused()
    {
        SimulationSnapshot running = Snapshot() with { PlaybackSpeed = 10 };

        Assert.Equal("Running at 10×", HudText.Playback(running, 0.5));
        Assert.Equal("Paused", HudText.Playback(running, 3));
        Assert.Equal("Paused", HudText.Playback(Snapshot(), 0));
        Assert.Equal("Running at 0.25×", HudText.Playback(Snapshot() with { PlaybackSpeed = 0.25 }, 6));
    }

    [Fact]
    public void Counts_tell_vehicles_from_people_and_stopped_from_held_up()
    {
        SimulationSnapshot snapshot = Snapshot(
            0,
            Agent(AgentSnapshotKind.Vehicle, blocked: true),
            Agent(AgentSnapshotKind.Vehicle, blocked: true, speed: 3),
            Agent(AgentSnapshotKind.Person));

        Assert.Equal(
            ["Agents: 3 (3 travelling)", "Vehicles: 2   People: 1", "Held up: 2 (1 stopped)", "Buildings: 0"],
            HudText.Counts(snapshot));
    }
}
