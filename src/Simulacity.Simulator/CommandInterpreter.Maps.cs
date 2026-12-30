using Simulacity.Core;
using Simulacity.Core.Maps;

namespace Simulacity.Simulator;

// Saved maps (decisions 0053 and 0054).
public sealed partial class CommandInterpreter
{
    private Outcome SaveMap(string[] arguments)
    {
        if (arguments.Length != 1)
        {
            return Fail($"Usage: save <file{MapFile.Extension}>, with no spaces in the path.");
        }

        string path = arguments[0];
        string part = path + ".part";
        try
        {
            MapData map = World.Export();
            using (FileStream stream = File.Create(part))
            {
                MapFile.Write(stream, map);
            }

            // Whole or not at all, so that a failure never leaves half a map over a good one.
            File.Move(part, path, overwrite: true);
            return Ok($"Saved the map to {path}: {Count(map)}.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DeletePart(part);
            return Fail($"Can't save '{path}': {exception.Message}");
        }
    }

    // What a failed save wrote is of no use. That it can't be removed either isn't worth a second message.
    private static void DeletePart(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
    }

    // Whether a file is a saved map rather than a script of commands. Unreadable files are left to the script loader.
    private static bool IsSavedMap(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return MapFile.LooksLikeOne(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private Outcome LoadSavedMap(string path)
    {
        try
        {
            MapData map;
            using (FileStream stream = File.OpenRead(path))
            {
                map = MapFile.Read(stream);
            }

            return Replace(map, $"Loaded {path}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or InvalidOperationException or NotSupportedException or MapRuleException)
        {
            return Fail($"Can't load '{path}': {exception.Message}");
        }
    }

    // Starts the simulation again on a whole map, which must be small enough to send to renderers (decision 0027).
    private Outcome Replace(MapData map, string done)
    {
        if (map.Land.Width > MaxCellsAcross || map.Land.Height > MaxCellsAcross || (long)map.Land.Width * map.Land.Height > MaxMapCells)
        {
            return Fail($"A map of {map.Land.Width} × {map.Land.Height} cells is too big to send to a renderer. The map is unchanged.");
        }

        World world = World.Load(map, out IReadOnlyList<MapIssue> warnings);
        Simulation = NewSimulation(world);
        string text = $"{done}: {Count(map)}.";
        if (warnings.Count > 0)
        {
            text += Environment.NewLine + $"{warnings.Count} warning(s). The first: {warnings[0].Message}";
        }

        if (map.Info is { } info)
        {
            text += Environment.NewLine + info.Attribution;
        }

        return Ok(text, changed: true);
    }

    private static string Count(MapData map) =>
        $"{map.Land.Width} × {map.Land.Height} cells, {map.Nodes.Count} nodes, {map.Segments.Count} segments, "
        + $"{map.Buildings.Count} buildings";
}
