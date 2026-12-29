using System.Globalization;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Geometry;

/// <summary>
/// The words a 3D renderer puts over its picture: the same facts as the console renderer's info line
/// (decision 0029), from one snapshot.
/// </summary>
public static class HudText
{
    private const double StoppedSpeed = 0.1; // Metres per second. A held-up vehicle slower than this counts as stopped.

    /// <summary>The city's day and time, such as Day 0  07:30, or the time passed if the city has no clock.</summary>
    public static string Heading(SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Clock is not { } clock)
        {
            return $"Elapsed {Time(snapshot.Tick * snapshot.TickSeconds)}";
        }

        // The small addition stops 7:30 reading 7:29 when the hours can't hold it exactly.
        long minutes = (long)Math.Floor((clock.Hour * 60) + 1e-6);
        return string.Create(CultureInfo.InvariantCulture, $"Day {clock.Day}  {minutes / 60:00}:{minutes % 60:00}");
    }

    /// <summary>The tick and the simulated time passed.</summary>
    public static string Progress(SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Tick {snapshot.Tick}   Elapsed {Time(snapshot.Tick * snapshot.TickSeconds)}");
    }

    /// <summary>Whether the simulator is running by itself, and how fast.</summary>
    /// <param name="snapshot">The latest snapshot.</param>
    /// <param name="age">
    /// Real seconds since it arrived. The last frame of a <c>run</c> still says how fast it played, so a run whose
    /// next frame is overdue has stopped.
    /// </param>
    public static string Playback(SimulationSnapshot snapshot, double age)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.PlaybackSpeed is { } speed && speed > 0 && age <= Math.Max(2, (2 * snapshot.TickSeconds / speed) + 1)
            ? string.Create(CultureInfo.InvariantCulture, $"Running at {speed:0.##}×")
            : "Paused";
    }

    /// <summary>The counts of agents, held-up vehicles and buildings, one line each.</summary>
    public static IReadOnlyList<string> Counts(SimulationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        int vehicles = snapshot.Agents.Count(agent => agent.Kind == AgentSnapshotKind.Vehicle);
        int buses = snapshot.Agents.Count(agent => agent.Kind == AgentSnapshotKind.Bus);
        int trams = snapshot.Agents.Count(agent => agent.Kind == AgentSnapshotKind.Tram);
        int trains = snapshot.Agents.Count(agent => agent.Kind == AgentSnapshotKind.Train);
        int travelling = snapshot.Agents.Count(agent => agent.State == AgentSnapshotState.Travelling);
        int heldUp = snapshot.Agents.Count(agent => agent.IsBlocked);
        int stopped = snapshot.Agents.Count(agent => agent.IsBlocked && agent.CurrentSpeed < StoppedSpeed);
        string[] transit = snapshot.Transit.Lines.Count == 0 ? [] :
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"Waiting {(snapshot.Transit.Stops.Any(stop => stop.Mode != TransitModeSnapshot.Bus) ? "at stops" : "for buses")}: {snapshot.Transit.Stops.Sum(stop => stop.Waiting)}   Riding: {snapshot.Agents.Where(agent => agent.Kind is AgentSnapshotKind.Bus or AgentSnapshotKind.Tram or AgentSnapshotKind.Train).Sum(agent => agent.Load)}"),
        ];
        return
        [
            string.Create(CultureInfo.InvariantCulture, $"Agents: {snapshot.Agents.Count} ({travelling} travelling)"),
            string.Create(CultureInfo.InvariantCulture, $"Vehicles: {vehicles}   People: {snapshot.Agents.Count - vehicles - buses - trams - trains}{(buses > 0 ? $"   Buses: {buses}" : string.Empty)}{(trams > 0 ? $"   Trams: {trams}" : string.Empty)}{(trains > 0 ? $"   Trains: {trains}" : string.Empty)}"),
            string.Create(CultureInfo.InvariantCulture, $"Held up: {heldUp} ({stopped} stopped)"),
            string.Create(CultureInfo.InvariantCulture, $"Buildings: {snapshot.Buildings.Count}"),
            .. transit,
        ];
    }

    // Hours, minutes and seconds, such as 1:02:03. Whole seconds, rounded down.
    private static string Time(double seconds)
    {
        long total = (long)Math.Floor(Math.Max(seconds, 0));
        return string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
    }
}
