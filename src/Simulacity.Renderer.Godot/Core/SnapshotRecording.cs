using System.Globalization;
using System.Text.Json;
using Simulacity.Contracts;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// A file of snapshots and when each arrived, one per line: seconds since the first, a tab, the JSON.
/// </summary>
public static class SnapshotRecording
{
    public static string Line(double seconds, SimulationSnapshot snapshot) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds:F4}\t{JsonSerializer.Serialize(snapshot)}");

    public static List<(double At, SimulationSnapshot Snapshot)> Read(string path) =>
    [
        .. File.ReadLines(path)
            .Select(line => line.Split('\t', 2))
            .Where(parts => parts.Length == 2)
            .Select(parts => (
                double.Parse(parts[0], CultureInfo.InvariantCulture),
                JsonSerializer.Deserialize<SimulationSnapshot>(parts[1])!)),
    ];
}
