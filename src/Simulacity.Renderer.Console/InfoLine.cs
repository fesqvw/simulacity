using System.Globalization;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Console;

/// <summary>The line of facts above the map: the time, the map's size and what's on it.</summary>
public static class InfoLine
{
    private const double StoppedSpeed = 0.1; // Metres per second. A held-up vehicle slower than this counts as stopped.

    /// <summary>Describes a snapshot, and the view onto it.</summary>
    /// <param name="snapshot">What's being drawn.</param>
    /// <param name="centreX">The world x of the middle of the view, in metres.</param>
    /// <param name="centreY">The world y of the middle of the view, in metres.</param>
    /// <param name="metresPerRow">The view's scale.</param>
    public static string Describe(SimulationSnapshot snapshot, double centreX, double centreY, double metresPerRow)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        LandSnapshot land = snapshot.Land;
        int travelling = snapshot.Agents.Count(agent => agent.State == AgentSnapshotState.Travelling);
        int heldUp = snapshot.Agents.Count(agent => agent.IsBlocked);
        int stopped = snapshot.Agents.Count(agent => agent.IsBlocked && agent.CurrentSpeed < StoppedSpeed);
        string clock = snapshot.Clock is { } time ? $"{FormatClock(time)}   " : string.Empty;

        string transit = snapshot.Transit is { Stops.Count: 0, Lines.Count: 0 }
            ? string.Empty
            : string.Create(
                CultureInfo.InvariantCulture,
                $"Waiting: {snapshot.Transit.Stops.Sum(stop => stop.Waiting)}   "
                + $"Riding: {snapshot.Agents.Where(agent => agent.Kind is AgentSnapshotKind.Bus or AgentSnapshotKind.Tram or AgentSnapshotKind.Train).Sum(agent => agent.Load)}   "
                + $"{LineCounts(snapshot.Transit)}Stops: {snapshot.Transit.Stops.Count}   ");

        // What changes comes first, because a narrow window cuts the end of the line off (decision 0029).
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{clock}Tick {snapshot.Tick}   Elapsed {FormatTime(snapshot.Tick * snapshot.TickSeconds)}   "
            + $"Agents: {snapshot.Agents.Count} ({travelling} travelling)   Held up: {heldUp} ({stopped} stopped)   "
            + $"Buildings: {snapshot.Buildings.Count}   "
            + $"{transit}"
            + $"Map {land.Width} × {land.Height} cells of {land.CellSize} m   "
            + $"Roads: {snapshot.Roads.Nodes.Count} nodes, {snapshot.Roads.Segments.Count} segments   "
            + $"View centre ({centreX:0}, {centreY:0}) m, {metresPerRow:0.##} m per row");
    }

    // How many lines there are of each kind, leaving those on rails out where there are none.
    private static string LineCounts(TransitSnapshot transit)
    {
        int trams = transit.Lines.Count(line => line.Mode == TransitModeSnapshot.Tram);
        string tramLines = trams == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"Tram lines: {trams}   ");
        int trains = transit.Lines.Count(line => line.Mode == TransitModeSnapshot.Train);
        string trainLines = trains == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"Train lines: {trains}   ");
        int metros = transit.Lines.Count(line => line.Mode == TransitModeSnapshot.Metro);
        string metroLines = metros == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"Metro lines: {metros}   ");
        return string.Create(CultureInfo.InvariantCulture, $"Bus lines: {transit.Lines.Count - trams - trains - metros}   ")
            + tramLines + trainLines + metroLines;
    }

    /// <summary>Writes the city's day and time of day, such as Day 0 07:30. Whole minutes, rounded down.</summary>
    public static string FormatClock(ClockSnapshot clock)
    {
        ArgumentNullException.ThrowIfNull(clock);

        // The small addition stops 7:30 reading 7:29 when the hours can't hold it exactly.
        long minutes = (long)Math.Floor((clock.Hour * 60) + 1e-6);
        return string.Create(CultureInfo.InvariantCulture, $"Day {clock.Day} {minutes / 60:00}:{minutes % 60:00}");
    }

    /// <summary>Writes simulated seconds as hours, minutes and seconds, such as 1:02:03. Whole seconds, rounded down.</summary>
    public static string FormatTime(double seconds)
    {
        long total = (long)Math.Floor(Math.Max(seconds, 0));
        return string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
    }
}
