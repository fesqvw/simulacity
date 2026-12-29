using System.Globalization;
using Simulacity.Core.Maps;
using Simulacity.Import.Osm;

namespace Simulacity.Simulator;

// Importing OpenStreetMap files (decision 0055).
public sealed partial class CommandInterpreter
{
    private Outcome ImportMap(string[] arguments)
    {
        const string usage = "Usage: import <file.osm|file.osm.pbf> [bbox=<south>,<west>,<north>,<east>] [cell=<m>], with no spaces in the path.";
        if (arguments.Length < 1)
        {
            return Fail(usage);
        }

        GeoBox? box = null;
        double cellSize = 10;
        foreach (string argument in arguments[1..])
        {
            if (argument.StartsWith("bbox=", StringComparison.OrdinalIgnoreCase) && box is null)
            {
                double[] sides = [.. argument["bbox=".Length..].Split(',')
                    .Select(side => TryParseNumber(side, out double degrees) ? degrees : double.NaN)];
                if (sides is not [var south, var west, var north, var east] || !new GeoBox(south, west, north, east).IsValid)
                {
                    return Fail("Give the area as bbox=<south>,<west>,<north>,<east> in degrees.");
                }

                box = new GeoBox(south, west, north, east);
            }
            else if (argument.StartsWith("cell=", StringComparison.OrdinalIgnoreCase)
                && TryParseNumber(argument["cell=".Length..], out cellSize) && cellSize is >= MinCellSize and <= 1000)
            {
                continue;
            }
            else
            {
                return Fail(usage);
            }
        }

        return Import(arguments[0], box, cellSize);
    }

    private Outcome Import(string path, GeoBox? box, double cellSize)
    {
        try
        {
            ImportResult result = OsmImporter.Import(
                OsmReader.Read(path),
                new ImportOptions { Box = box, CellSize = cellSize, Source = Path.GetFileName(path) });
            Outcome loaded = Replace(result.Map, string.Create(CultureInfo.InvariantCulture, $"Imported {Path.GetFileName(path)}"));
            return loaded.Failed ? loaded : loaded with { Output = $"{loaded.Output}{Environment.NewLine}{result.Report}" };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or InvalidOperationException or NotSupportedException or MapRuleException)
        {
            return Fail($"Can't import '{path}': {exception.Message}");
        }
    }

    /// <summary>Imports an OpenStreetMap file, as the <c>import</c> command does, taking a path with spaces too.</summary>
    /// <param name="path">The file.</param>
    /// <param name="bbox">The area as south,west,north,east, or <see langword="null"/> for the file's own.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    public async Task<CommandResult> ImportAsync(string path, string? bbox, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        GeoBox? box = null;
        if (bbox is not null)
        {
            double[] sides = [.. bbox.Split(',').Select(side => TryParseNumber(side, out double degrees) ? degrees : double.NaN)];
            if (sides is not [var south, var west, var north, var east] || !new GeoBox(south, west, north, east).IsValid)
            {
                return new CommandResult("Give the area as <south>,<west>,<north>,<east> in degrees.", Succeeded: false);
            }

            box = new GeoBox(south, west, north, east);
        }

        Outcome outcome = Import(path, box, 10);
        if (outcome.Changed)
        {
            await PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return new CommandResult(outcome.Output, Succeeded: !outcome.Failed);
    }
}
