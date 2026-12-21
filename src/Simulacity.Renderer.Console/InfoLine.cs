using System.Globalization;
using Simulacity.Contracts;

namespace Simulacity.Renderer.Console;

/// <summary>The line of facts above the map: the simulated time, the map's size and what's on it.</summary>
public static class InfoLine
{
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
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Tick {snapshot.Tick}   Time {FormatTime(snapshot.Tick * snapshot.TickSeconds)}   Map {land.Width} × {land.Height} cells of {land.CellSize} m   "
            + $"Roads: {snapshot.Roads.Nodes.Count} nodes, {snapshot.Roads.Segments.Count} segments   "
            + $"Buildings: {snapshot.Buildings.Count}   Agents: {snapshot.Agents.Count} ({travelling} travelling)   "
            + $"View centre ({centreX:0}, {centreY:0}) m, {metresPerRow:0.##} m per row");
    }

    /// <summary>Writes simulated seconds as hours, minutes and seconds, such as 1:02:03. Whole seconds, rounded down.</summary>
    public static string FormatTime(double seconds)
    {
        long total = (long)Math.Floor(Math.Max(seconds, 0));
        return string.Create(CultureInfo.InvariantCulture, $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}");
    }
}
