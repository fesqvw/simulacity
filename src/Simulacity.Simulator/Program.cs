using Simulacity.Core;
using Simulacity.Core.Land;
using Simulacity.Simulator;
using Simulacity.Transport.NamedPipes;

// The simulator: reads commands, owns and runs the simulation, and sends its state to renderers
// (decisions 0004 and 0005). Start the renderer by hand in another terminal to watch it.
//
// It starts with the starting map (decision 0013). Pass --map <file> to load another map script or a
// saved map, --import <file> [--bbox s,w,n,e] to import OpenStreetMap data, or --empty to start with an empty 64 × 32 map.

const string usage = "Usage: Simulacity.Simulator [--map <script or saved map> | --import <file> [--bbox s,w,n,e] | --empty]";
string? mapPath = Path.Combine(AppContext.BaseDirectory, "maps", "starter.txt");
(string? importPath, string? importBox) = (null, null);
switch (args)
{
    case []:
        break;
    case ["--empty"]:
        mapPath = null;
        break;
    case ["--map", string path]:
        mapPath = path;
        break;
    case ["--import", string path]:
        (mapPath, importPath) = (null, path);
        break;
    case ["--import", string path, "--bbox", string box]:
        (mapPath, importPath, importBox) = (null, path, box);
        break;
    default:
        Console.Error.WriteLine(usage);
        return 2;
}

// Before loading anything, so that a second simulator stops straight away (decision 0076).
NamedPipeStatePublisher pipe;
try
{
    pipe = new NamedPipeStatePublisher();
}
catch (IOException exception)
{
    Console.Error.WriteLine($"The simulator can't start. {exception.Message}");
    return 1;
}

await using NamedPipeStatePublisher publisher = pipe;
publisher.ListenFailed += reason => Console.Error.WriteLine($"No more renderers can connect for now. {reason}");
publisher.SnapshotDropped += reason => Console.Error.WriteLine($"The renderer wasn't updated. {reason}");
var interpreter = new CommandInterpreter(
    CommandInterpreter.NewSimulation(new World(new LandGrid(64, 32, 10))), publisher);

Console.WriteLine("Simulacity simulator. Type 'help' for the list of commands.");
Console.WriteLine("Run the renderer in another terminal to watch the simulation.");

if (mapPath is not null)
{
    try
    {
        ScriptResult result = await interpreter.LoadFileAsync(mapPath);
        Console.WriteLine(result.Succeeded ? $"Loaded the map: {result.Message}" : $"The map didn't load completely. {result.Message}");
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        Console.Error.WriteLine($"Can't read the map '{mapPath}': {exception.Message}");
        return 1;
    }
}

if (importPath is not null)
{
    CommandResult result = await interpreter.ImportAsync(importPath, importBox);
    Console.WriteLine(result.Output);
    if (!result.Succeeded)
    {
        return 1;
    }
}

await interpreter.PublishAsync();

// Ctrl+C stops a 'run' that is in progress (decision 0019). At the prompt it exits, as usual.
CancellationTokenSource? running = null;
Console.CancelKeyPress += (_, e) =>
{
    CancellationTokenSource? current = Volatile.Read(ref running);
    if (current is null)
    {
        return;
    }

    e.Cancel = true;
    try
    {
        current.Cancel();
    }
    catch (ObjectDisposedException)
    {
        // The run finished just now.
    }
};

while (true)
{
    Console.Write("> ");
    string? line = Console.ReadLine();
    if (line is null)
    {
        break; // End of input.
    }

    using var stop = new CancellationTokenSource();
    Volatile.Write(ref running, stop);
    CommandResult result;
    try
    {
        result = await interpreter.ExecuteAsync(line, stop.Token);
    }
    finally
    {
        Volatile.Write(ref running, null);
    }

    if (result.Output.Length > 0)
    {
        Console.WriteLine(result.Output);
    }

    if (result.Quit)
    {
        break;
    }
}

return 0;
