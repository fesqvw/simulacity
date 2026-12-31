using System.Globalization;
using System.Text;
using Simulacity.Contracts;
using Simulacity.Core;
using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;
using Simulacity.Core.Routing;

namespace Simulacity.Simulator;

/// <summary>The result of running one command line.</summary>
/// <param name="Output">Text to show the user. May be empty.</param>
/// <param name="Quit">Whether the simulator should exit.</param>
/// <param name="Succeeded">Whether the command did what it was asked. A refused or mistyped command didn't.</param>
public readonly record struct CommandResult(string Output, bool Quit = false, bool Succeeded = true);

/// <summary>The result of running a map script (decision 0013).</summary>
/// <param name="Succeeded">Whether every command in it succeeded.</param>
/// <param name="Commands">How many commands ran successfully.</param>
/// <param name="Message">A summary, or which line failed and why.</param>
public readonly record struct ScriptResult(bool Succeeded, int Commands, string Message);

/// <summary>
/// Runs the simulator's commands (decision 0004). This is the only place the simulation changes,
/// and every change is published to the renderers.
/// </summary>
/// <param name="simulation">The simulation to run.</param>
/// <param name="publisher">Where the state is sent after every change.</param>
/// <param name="delay">
/// How <c>run</c> waits between frames. It defaults to <see cref="Task.Delay(TimeSpan, CancellationToken)"/>;
/// tests pass one that returns at once.
/// </param>
public sealed partial class CommandInterpreter(
    Simulation simulation, IStatePublisher publisher, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>The most cells <c>new</c> allows in all, so that a snapshot of the map can always be sent (decision 0027).</summary>
    public const int MaxMapCells = 1_000_000;

    /// <summary>Every command, leaving out the aliases <c>?</c> and <c>exit</c>. Only these are run, and each is in <see cref="HelpText"/>.</summary>
    public static IReadOnlyList<string> CommandNames { get; } =
    [
        "step", "run", "status", "new", "load", "save", "import", "node", "road", "footpath", "tramway", "rail", "tram", "pavements", "crossing", "limit", "lanes", "oneway", "turnlanes", "signals", "greenwave", "remove", "roads", "crossings", "building", "remove-building",
        "buildings", "stop", "station", "remove-stop", "stops", "line", "remove-line", "lines", "agent", "remove-agent", "agents", "send", "commuters", "land", "height", "hill", "help", "quit",
    ];

    /// <summary>The help text listing the available commands.</summary>
    public const string HelpText =
        """
        Commands:
          step [n]                     advance the simulation by n steps of 1 s each (default 1,
                                       at most 86400)
          run <seconds> [speed]        run for that many simulated seconds in real time, or
                                       speed times faster (default 1). Ctrl+C stops it
          status                       show the current state
          new <width> <height> [cell]  start an empty map of width × height cells
                                       (cell size in metres, 1 to 1000, default 10), with up to
                                       4000 cells each way and 1000000 in all
          load <file>                  run the commands in a map script, or load a saved map
          save <file.smap>             save the map (not what is happening on it) to load later
          import <file> [bbox=<s>,<w>,<n>,<e>] [cell=<m>]
                                       replace the map with the roads and paths of an OpenStreetMap
                                       file, .osm or .osm.pbf, on flat ground. bbox= takes that area
                                       (in degrees), else the file's own bounds. It says what it left
                                       out or changed
          node <x> <y> [z]             add a road node at a world position, in metres
                                       (z defaults to the ground height there)
          road <from> <to> [x,y[,z]]… [limit=<km/h>] [lanes=<n>[/<back>]] [pavements=<sides>] [oneway]
                                       add a road, optionally through points. The ends are
                                       nodes such as n1, or points x,y[,z], which use the node
                                       there or add one. It joins roads it crosses at the same height.
                                       With limit=, vehicles drive at that speed on it, up to 130.
                                       With lanes=, it has n lanes each way (default 1), or
                                       n from <from> to <to> and <back> the other way. With
                                       oneway, or 0 lanes one way, vehicles go from <from> to <to>
                                       It has a pavement on both sides; pavements=none, left
                                       or right says otherwise, seen from <from>
          footpath <from> <to> [x,y[,z]]…
                                       add a path for people only, like a road. Vehicles never
                                       use it, and it has no lanes or limit
          pavements <segment> <none|left|right|both>
                                       set which sides of a road have a pavement, seen from its
                                       start node
          crossing <node>|<x,y> [zebra|signals|off]
                                       mark a crossing where vehicles stop for people, with signals
                                       a push-button light. A point on a road splits it there
          limit <segment> <km/h|none>  set, or with none clear, a road segment's speed limit for vehicles
          lanes <segment> <n> [<back>]
                                       set a road segment's lanes: n from its start to its end
                                       and back the other way (n too if not given). 0 one way
                                       makes it one-way
          oneway <segment> [reverse|off]
          oneway <from node> <to node> [off]
                                       make a road one-way, from its start to its end, the other
                                       way with reverse, or from <from> to <to>; or two-way again.
                                       People walk both ways. Buses and trams go with the traffic
          turnlanes <segment>|<from node> <toward node> <arrows>|auto
                                       set the turn arrows of the lanes leading to that end of
                                       the segment, leftmost lane first, such as l,t,tr
                                       (l left, t through, r right)
          signals <node> [<s>|off] [left=<s>] [offset=<s>]
                                       put traffic signals on a junction, green for s seconds
                                       at a time (default 20, 5 to 45), or take them off. With
                                       left=, lanes only for turning left get a stage of their
                                       own, 3 to 20 s (default 0, none), where the road is one
                                       of an opposite pair. offset= starts the cycle that late
          greenwave <node> <node>… [<km/h>]
                                       time the signals along a corridor so that traffic going
                                       from the first node on to the others finds them green, at
                                       that speed (default: what a vehicle does on those roads).
                                       All get the green and left times of the first node that
                                       has signals. Write nodes here as n1 or x,y
          tramway <from> <to> [x,y[,z]]… [limit=<km/h>] [pavements=…]
                                       add track of its own for trams, one each way, which no
                                       other vehicle may use
          rail <from> <to> [x,y[,z]]…
                                       add railway, one track each way. It joins railway it
                                       crosses at the same height. A road or footpath it crosses
                                       there gets a level crossing with barriers, at 30° or
                                       more, with 40 m of road each side (70 m of tram track,
                                       10 m of footpath). No bend or turn sharper than 45°
          tram <segment> <on|off>      lay tram track in a road, or take it up. 'road … tram'
                                       adds a road with track in it
          remove <segment>             remove a road segment (its nodes stay)
          roads                        list the road nodes and segments, with their speed limits,
                                       lanes, turn arrows, pavements and footpaths
          crossings                    list the level crossings and what their barriers are doing
          building <type> <x> <y>      add a residential, commercial or industrial building
                                       on a land cell
          remove-building <building>   remove a building
          buildings                    list the buildings
          stop <name> <x,y[,z]> [both] [mode=bus|tram|train|metro]
                                       add a stop on the road, tramway or railway by the point,
                                       on that side of it (traffic keeps right); with both, one
                                       each side
          station <name> <x,y[,z]> [mode=train|metro]
                                       add a station on the railway by the point, with a platform
                                       for each track, within 100 m of a pavement or footpath;
                                       a metro station (90 m platforms, not 60) if underground
          remove-stop <name>           remove the stops of that name
          stops                        list the stops
          line <bus|tram|train|metro> <name> <stop> <stop>… [return|loop] [every=<s>] [capacity=<n>]
                                       run buses, trams or trains along stops of their kind, one every
                                       s seconds (default 300, 180 on a metro), each holding n
                                       (default 70 on a bus, 200 on a tram, 400 on a train, 600
                                       on a metro). With return they also come back; with loop
                                       they go on from the last to the first
          remove-line <name>           remove a line and its vehicles
          lines                        list the lines and their vehicles
          agent <person|vehicle|bus|tram> <node>
                                       put an agent on a road node: n1, or a point x,y[,z]
          remove-agent <agent>         take an agent off the map (not a commuter's)
          agents                       list the agents, what they are doing and where
          send <agent> <node>          send an agent to a road node by the shortest route
          commuters [on|off]           send residents from homes to jobs and back each day, or
                                       show the statistics (a day is 2 simulated hours,
                                       and starts at 06:45)
          land <type> <x> <y> [<x2> <y2>]
                                       set a land cell, or a rectangle of cells, to ground or water
          height <i> <j> [<i2> <j2>] <z>
                                       set the ground height at a cell corner, or a rectangle
                                       of corners, in metres
          hill <x> <y> <radius> <height>
                                       raise a smooth hill (or, with a negative height, a valley)
                                       centred on a world position, in metres
          help                         show this list
          quit                         exit the simulator

        Water can only be crossed on a bridge or in a tunnel: a road more than 1 m above
        or below the ground or water. Roads become bridges and tunnels by their height.
        A building takes one cell of dry ground, and no road can run through it at ground level.
        A speed limit sets how fast vehicles drive (50 km/h with none; people on foot ignore it). Splitting a road keeps it.
        Splitting keeps lanes too. Lanes are 3.25 m wide, and a direction with more than one can't reach into a building.
        Agents move along roads, one second of simulated time per step. Vehicles queue behind each other and people pass through each other.
        At a junction (three or more roads), vehicles whose paths cross take turns and keep to the right. Without
        signals the faster road goes first, then the one that carries straight on, then those not turning left.
        Nodes are written n1, n2…, segments s1, s2…, buildings b1, b2… and agents a1, a2… (the letter is optional).
        An agent command can name a node by its position instead, as x,y[,z], where a node already is.
        'run' only works when typed, not in a map script. Map scripts shouldn't 'step' either, so the city starts at tick 0.
        Land cells and corners are counted from 0 at the south-west corner of the map.
        Numbers of metres can be up to 10000000 either way, and speed limits are 0.1 to 500 km/h. Roads,
        paths and railways can reach 1000 m beyond the edges of the map, at heights up to 10000 m either way.
        In a map script, each line is a command. A # at the start of a line or after a space starts a comment.
        """;

    private const int MaxScriptDepth = 8;
    private const double MaxRunSeconds = 86400;
    private const double MinRunSpeed = 0.001; // Slower, and the wait between frames is more than a timer can hold.
    private const double MaxRunSpeed = 1000;
    private const double MinSpeedLimitKmh = 0.1;
    private const double MaxSpeedLimitKmh = 500;
    private const double MaxNumber = 1e7; // Keeps lengths, heights and interpolation between them finite (decision 0027).
    private const int MaxCellsAcross = 4000;
    private const double MinCellSize = 1;
    private const double FrameSeconds = 0.1; // How often 'run' sends a frame at the most, in real time.

    private int _scriptDepth;

    /// <summary>The simulation being run. The <c>new</c> command replaces it.</summary>
    public Simulation Simulation { get; private set; } = simulation ?? throw new ArgumentNullException(nameof(simulation));

    private World World => Simulation.World;

    /// <summary>Runs one command line typed by the user, and publishes the state if it changed.</summary>
    public async Task<CommandResult> ExecuteAsync(string line, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(line);

        // 'run' waits between steps, so it's the one command that can't be run by the synchronous Execute.
        string[] words = Words(line);
        if (words.Length > 0 && words[0].Equals("run", StringComparison.OrdinalIgnoreCase))
        {
            return await RunAsync(words[1..], cancellationToken).ConfigureAwait(false);
        }

        (Outcome outcome, bool quit) = Execute(line);
        if (outcome.Changed)
        {
            await PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return new CommandResult(outcome.Output, quit, !outcome.Failed);
    }

    /// <summary>
    /// Runs a map script: one command per line, with <c>#</c> starting a comment (decision 0013). It
    /// stops at the first command that fails, keeping what the earlier ones did. The state is
    /// published once at the end.
    /// </summary>
    /// <param name="lines">The script's lines.</param>
    /// <param name="source">What to call the script in messages, such as its file name.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    public async Task<ScriptResult> RunScriptAsync(IEnumerable<string> lines, string source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(source);

        (ScriptResult result, bool changed) = RunScript(lines, source);
        if (changed)
        {
            await PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Loads a map script or a saved map, whichever the file is, as the simulator does when it starts.</summary>
    /// <exception cref="IOException">A script can't be read.</exception>
    public async Task<ScriptResult> LoadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!IsSavedMap(path))
        {
            string[] lines = await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false);
            return await RunScriptAsync(lines, Path.GetFileName(path), cancellationToken).ConfigureAwait(false);
        }

        Outcome outcome = NotingLines(() => LoadSavedMap(path));
        if (outcome.Changed)
        {
            await PublishAsync(cancellationToken).ConfigureAwait(false);
        }

        return new ScriptResult(!outcome.Failed, outcome.Failed ? 0 : 1, outcome.Output);
    }

    /// <summary>Sends the current state to the renderers.</summary>
    public Task PublishAsync(CancellationToken cancellationToken = default) => PublishAsync(null, cancellationToken);

    // A frame of a run says how fast it is playing, so renderers can move things between frames.
    private Task PublishAsync(double? playbackSpeed, CancellationToken cancellationToken) =>
        publisher.PublishAsync(SnapshotBuilder.From(Simulation, playbackSpeed), cancellationToken);

    private (Outcome Outcome, bool Quit) Execute(string line)
    {
        string[] words = Words(line);
        if (words.Length == 0)
        {
            return (Ok(string.Empty), false);
        }

        string command = words[0].ToLowerInvariant();
        command = command switch { "?" => "help", "exit" => "quit", _ => command };
        if (!CommandNames.Contains(command))
        {
            return (Unknown(words[0]), false);
        }

        try
        {
            return (NotingLines(() => Dispatch(command, words[1..])), command == "quit");
        }
#pragma warning disable CA1031 // No command input may end the simulator (decision 0027).
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // The command may have got part of the way, so send the state as it is now.
            return (new Outcome($"The command failed unexpectedly: {exception.Message}", Changed: true, Failed: true), false);
        }
    }

    private static Outcome Unknown(string word) => Fail($"Unknown command '{word}'. Type 'help' for the list of commands.");

    private Outcome Dispatch(string command, string[] arguments) =>
        command switch
        {
            "step" => Step(arguments),
            "run" => Fail("'run' only works when typed at the prompt, not in a map script."),
            "status" => Ok(Status()),
            "new" => NewMap(arguments),
            "load" => Load(arguments),
            "save" => SaveMap(arguments),
            "import" => ImportMap(arguments),
            "node" => AddNode(arguments),
            "road" => AddRoad(arguments),
            "footpath" => AddRoad(arguments, RoadKind.Footpath),
            "tramway" => AddRoad(arguments, RoadKind.Tramway),
            "rail" => AddRoad(arguments, RoadKind.Rail),
            "tram" => SetTram(arguments),
            "pavements" => SetPavements(arguments),
            "crossing" => SetCrossing(arguments),
            "limit" => SetLimit(arguments),
            "lanes" => SetLanes(arguments),
            "oneway" => SetOneWay(arguments),
            "turnlanes" => SetTurnLanes(arguments),
            "signals" => SetSignals(arguments),
            "greenwave" => GreenWave(arguments),
            "remove" => RemoveRoad(arguments),
            "roads" => Ok(ListRoads()),
            "crossings" => Ok(ListLevelCrossings()),
            "building" => AddBuilding(arguments),
            "remove-building" => RemoveBuilding(arguments),
            "buildings" => Ok(ListBuildings()),
            "stop" => AddStop(arguments),
            "station" => AddStation(arguments),
            "remove-stop" => RemoveStop(arguments),
            "stops" => Ok(ListStops()),
            "line" => AddLine(arguments),
            "remove-line" => RemoveLine(arguments),
            "lines" => Ok(ListLines()),
            "agent" => AddAgent(arguments),
            "remove-agent" => RemoveAgent(arguments),
            "agents" => Ok(ListAgents()),
            "send" => SendAgent(arguments),
            "commuters" => Commuters(arguments),
            "land" => PaintLand(arguments),
            "height" => SetHeight(arguments),
            "hill" => RaiseHill(arguments),
            "help" => Ok(HelpText),
            "quit" => Ok(string.Empty),
            _ => Unknown(command),
        };

    private (ScriptResult Result, bool Changed) RunScript(IEnumerable<string> lines, string source)
    {
        if (_scriptDepth >= MaxScriptDepth)
        {
            return (new ScriptResult(false, 0, $"{source}: scripts load each other more than {MaxScriptDepth} deep."), false);
        }

        _scriptDepth++;
        try
        {
            int number = 0, commands = 0;
            bool changed = false;
            foreach (string line in lines)
            {
                number++;
                (Outcome outcome, bool quit) = Execute(line);
                changed |= outcome.Changed;
                if (outcome.Failed)
                {
                    return (new ScriptResult(false, commands, $"{source}, line {number}: {outcome.Output}"), changed);
                }

                if (quit)
                {
                    return (new ScriptResult(false, commands, $"{source}, line {number}: a map script can't quit the simulator."), changed);
                }

                if (outcome.Output.Length > 0)
                {
                    commands++;
                }
            }

            return (new ScriptResult(true, commands, $"Ran {commands} commands from {source}."), changed);
        }
        finally
        {
            _scriptDepth--;
        }
    }

    private Outcome Step(string[] arguments)
    {
        long steps = 1;
        if (arguments.Length > 1
            || (arguments.Length == 1
                && (!long.TryParse(arguments[0], NumberStyles.None, CultureInfo.InvariantCulture, out steps) || steps < 1 || steps > MaxRunSeconds)))
        {
            // Ctrl+C doesn't stop 'step', so it has a limit: a day, as for 'run'.
            return Fail($"Usage: step [n], where n is a whole number from 1 to {MaxRunSeconds}.");
        }

        for (long i = 0; i < steps; i++)
        {
            Simulation.Step();
        }

        return Ok(Status(), changed: true);
    }

    /// <summary>
    /// Steps for a number of simulated seconds, at a speed relative to real time (decision 0019). It
    /// publishes a frame after every few steps, never more than about ten times a second, and once at the end.
    /// Cancelling the token stops it early, which is not a failure.
    /// </summary>
    private async Task<CommandResult> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        double speed = 1;
        if (arguments.Length is < 1 or > 2
            || !TryParseNumber(arguments[0], out double seconds)
            || seconds is <= 0 or > MaxRunSeconds
            || (arguments.Length == 2 && (!TryParseNumber(arguments[1], out speed) || speed is < MinRunSpeed or > MaxRunSpeed)))
        {
            return new CommandResult(
                $"Usage: run <seconds> [speed], with up to {MaxRunSeconds} seconds of simulated time and a speed from {MinRunSpeed.ToString(CultureInfo.InvariantCulture)} to {MaxRunSpeed}.",
                Succeeded: false);
        }

        long ticks = (long)Math.Ceiling(seconds / Simulation.TickSeconds);
        long perFrame = Math.Max(1, (long)Math.Round(speed * FrameSeconds / Simulation.TickSeconds));
        TimeSpan frameTime = TimeSpan.FromSeconds(perFrame * Simulation.TickSeconds / speed);
        Func<TimeSpan, CancellationToken, Task> wait = delay ?? Task.Delay;
        long start = Simulation.Tick;
        bool stopped = false;

        try
        {
            for (long done = 0; done < ticks;)
            {
                long frame = Math.Min(perFrame, ticks - done);
                for (long i = 0; i < frame; i++)
                {
                    Simulation.Step();
                }

                done += frame;
                await PublishAsync(speed, cancellationToken).ConfigureAwait(false);
                if (done < ticks)
                {
                    await wait(frameTime, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            stopped = true;
            await PublishAsync(CancellationToken.None).ConfigureAwait(false); // Whatever was stepped but not yet sent.
        }
#pragma warning disable CA1031 // No command input may end the simulator (decision 0027).
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return new CommandResult($"The run failed unexpectedly: {exception.Message} {Status()}", Succeeded: false);
        }

        double simulated = (Simulation.Tick - start) * Simulation.TickSeconds;
        return new CommandResult($"{(stopped ? "Stopped after" : "Ran")} {Format(simulated)} s of simulated time. {Status()}");
    }

    private string Status()
    {
        int agents = Simulation.Agents.Count;
        return $"Tick {Simulation.Tick} ({Format(Simulation.ElapsedSeconds)} s), {agents} {(agents == 1 ? "agent" : "agents")}";
    }

    private Outcome NewMap(string[] arguments)
    {
        double cellSize = 10;
        if (arguments.Length is < 2 or > 3
            || !TryParseInt(arguments[0], out int width)
            || !TryParseInt(arguments[1], out int height)
            || (arguments.Length == 3 && !TryParseNumber(arguments[2], out cellSize))
            || width is < 1 or > MaxCellsAcross
            || height is < 1 or > MaxCellsAcross
            || cellSize is < MinCellSize or > 1000)
        {
            return Fail($"Usage: new <width> <height> [cell size], with 1 to {MaxCellsAcross} cells each way and cells of {MinCellSize} to 1000 m.");
        }

        if ((long)width * height > MaxMapCells)
        {
            return Fail(
                $"A map of {width} × {height} cells is too big to send to a renderer. "
                + $"Use at most {MaxMapCells} cells in all, such as 1000 × 1000. The map is unchanged.");
        }

        Simulation = NewSimulation(new World(new LandGrid(width, height, cellSize)));
        return Ok(
            $"Started an empty map of {width} × {height} cells of {Format(cellSize)} m "
            + $"({Format(width * cellSize)} m × {Format(height * cellSize)} m).",
            changed: true);
    }

    private Outcome Load(string[] arguments)
    {
        if (arguments.Length != 1)
        {
            return Fail("Usage: load <file>, with no spaces in the path.");
        }

        if (IsSavedMap(arguments[0]))
        {
            return LoadSavedMap(arguments[0]);
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(arguments[0]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail($"Can't read '{arguments[0]}': {exception.Message}");
        }

        (ScriptResult result, bool changed) = RunScript(lines, arguments[0]);
        return new Outcome(result.Message, changed, !result.Succeeded);
    }

    private Outcome AddNode(string[] arguments)
    {
        const string usage = "Usage: node <x> <y> [z], in metres.";
        if (arguments.Length is < 2 or > 3
            || !TryParseNumber(arguments[0], out double x)
            || !TryParseNumber(arguments[1], out double y))
        {
            return Fail(usage);
        }

        double z;
        if (arguments.Length == 3)
        {
            if (!TryParseNumber(arguments[2], out z))
            {
                return Fail(usage);
            }
        }
        else if (!World.Land.TryGetGroundElevation(new Point3(x, y, 0), out z))
        {
            return Fail($"({Format(x)}, {Format(y)}) is off the map, so there is no ground height there. Give a z.");
        }

        var position = new Point3(x, y, z);
        if (World.Roads.TryFindNode(position, out RoadNode? existing))
        {
            return Fail($"Node {existing.Id} is already at {FormatPoint(existing.Position)}. Two nodes in the same place can't be joined by a road (decision 0016).");
        }

        RoadNode node;
        try
        {
            node = World.AddNode(position);
        }
        catch (ArgumentException exception)
        {
            return Fail(exception.Message);
        }

        return Ok($"Added node {node.Id} at {FormatPoint(node.Position)}.", changed: true);
    }

    private Outcome Commuters(string[] arguments)
    {
        const string usage = "Usage: commuters [on|off]. With no argument it shows the statistics.";
        if (arguments.Length > 1)
        {
            return Fail(usage);
        }

        string mode = arguments.Length == 0 ? "show" : arguments[0].ToLowerInvariant();
        switch (mode)
        {
            case "on":
                Simulation.EnableCommuters();
                return Ok($"Commuters are on. {DescribeCommuters()}", changed: true);
            case "off":
                if (Simulation.Commuters is null)
                {
                    return Ok("Commuters were already off.");
                }

                Simulation.DisableCommuters();
                Simulation.Transit?.Tidy();
                return Ok("Commuters are off.", changed: true);
            case "show":
                return Ok(DescribeCommuters());
            default:
                return Fail(usage);
        }
    }

    private string DescribeCommuters()
    {
        if (Simulation.Commuters is not { } system)
        {
            return "Commuters are off. Type 'commuters on' to send residents to work and back.";
        }

        Core.Demand.CommuterStatistics s = system.Statistics;
        return $"Day {s.Day}, {Format(s.TimeOfDayHours)} h. Residents {s.Residents}: {s.Employed} employed, {s.Unemployed} unemployed " +
               $"({s.UnconnectedResidents} not on a road). Jobs {s.Jobs}, {s.Vacancies} vacant. " +
               $"{s.Commuters} commuter groups: {s.AtHome} at home, {s.AtWork} at work, {s.Travelling} travelling. " +
               $"{s.Walk} walk, {s.Drive} drive and {s.Ride} take {(HasTramLines ? "public transport" : "the bus")}.";
    }

    private Outcome SetTram(string[] arguments)
    {
        const string usage = "Usage: tram <segment> <on|off>, such as tram s3 on.";
        if (arguments.Length != 2 || !TryParseId(arguments[0], 's', out int value)
            || arguments[1].ToLowerInvariant() is not (("on" or "off") and var word))
        {
            return Fail(usage);
        }

        var id = new SegmentId(value);
        if (!World.Roads.ContainsSegment(id))
        {
            return Fail($"There is no road {id}. Type 'roads' to list them.");
        }

        bool track = word == "on";
        if (World.Roads.GetSegment(id) is { Kind: RoadKind.Road } road && road.HasTram == track)
        {
            return Ok($"Road {id} already has {(track ? "tram track" : "no tram track")}.");
        }

        try
        {
            World.SetTram(id, track);
        }
        catch (InvalidOperationException exception)
        {
            return Fail(exception.Message);
        }

        Simulation.Transit?.Tidy();
        return Ok(track ? $"Laid tram track in road {id}." : $"Took the tram track out of road {id}.", changed: true);
    }

    private bool HasTramLines => World.Transit.Lines.Any(line => line.Mode != TransitMode.Bus);

    private Outcome AddRoad(string[] arguments, RoadKind kind = RoadKind.Road)
    {
        string usage = kind switch
        {
            RoadKind.Footpath => "Usage: footpath <from> <to> [x,y[,z]]…, where <from> and <to> are nodes such as n1, or points x,y[,z].",
            RoadKind.Rail => "Usage: rail <from> <to> [x,y[,z]]…, where <from> and <to> are nodes such as n1, or points x,y[,z].",
            RoadKind.Tramway => "Usage: tramway <from> <to> [x,y[,z]]… [limit=<km/h>] [pavements=none|left|right|both], where <from> and <to> are nodes such as n1, or points x,y[,z].",
            _ => "Usage: road <from> <to> [x,y[,z]]… [limit=<km/h>] [lanes=<n>[/<back>]] [pavements=none|left|right|both] [tram] [oneway], where <from> and <to> are nodes such as n1, or points x,y[,z].",
        };
        if (arguments.Length < 2)
        {
            return Fail(usage);
        }

        double? speedLimit = null;
        (int Forward, int Backward)? lanes = null;
        Pavements? pavements = null;
        bool track = false, oneWay = false;
        var points = new List<Point3>();
        foreach (string argument in arguments[2..])
        {
            if (kind == RoadKind.Road && !track && argument.Equals("tram", StringComparison.OrdinalIgnoreCase))
            {
                track = true;
                continue;
            }

            if (kind == RoadKind.Road && !oneWay && argument.Equals("oneway", StringComparison.OrdinalIgnoreCase))
            {
                oneWay = true;
                continue;
            }

            if (kind == RoadKind.Tramway && argument.StartsWith("lanes=", StringComparison.OrdinalIgnoreCase))
            {
                return Fail($"A tramway has one track each way. {usage}");
            }

            if (kind == RoadKind.Footpath && argument.Contains('=', StringComparison.Ordinal))
            {
                return Fail($"A footpath has no limit, lanes or pavements. {usage}");
            }

            if (kind == RoadKind.Rail && argument.Contains('=', StringComparison.Ordinal))
            {
                return Fail($"A railway has no limit, lanes or pavements. {usage}");
            }

            if (argument.StartsWith("pavements=", StringComparison.OrdinalIgnoreCase))
            {
                if (pavements is not null || !TryParseName(argument["pavements=".Length..], out Pavements sides))
                {
                    return Fail("Give the pavements once, as pavements=none, left, right or both.");
                }

                pavements = sides;
                continue;
            }

            if (argument.StartsWith("limit=", StringComparison.OrdinalIgnoreCase))
            {
                if (speedLimit is not null || !TryParseSpeedLimit(argument["limit=".Length..], out double limit))
                {
                    return Fail($"Give the limit once, as limit=<km/h>, from {Format(MinSpeedLimitKmh)} up to {MaxSpeedLimitKmh} km/h.");
                }

                speedLimit = limit;
                continue;
            }

            if (argument.StartsWith("lanes=", StringComparison.OrdinalIgnoreCase))
            {
                string[] counts = argument["lanes=".Length..].Split('/');
                if (lanes is not null || counts.Length > 2 || !TryParseLanes(counts[0], out int forward)
                    || !TryParseLanes(counts[^1], out int back) || (forward == 0 && back == 0))
                {
                    return Fail($"Give the lanes once, as lanes=<n> or lanes=<n>/<back>, with whole numbers up to {RoadSegment.MaxLanes}, not both 0.");
                }

                lanes = (forward, back);
                continue;
            }

            if (!TryParsePoint(argument, out Point3 point, out string? error))
            {
                return Fail(error);
            }

            points.Add(point);
        }

        if (oneWay && lanes is { Forward: 0 })
        {
            return Fail("With oneway vehicles go from <from> to <to>, so give lanes that way.");
        }

        if (oneWay)
        {
            // From <from> to <to>: the lanes that way, one if none were given.
            lanes = (lanes is { Forward: > 0 } asked ? asked.Forward : 1, 0);
        }

        var addedNodes = new List<RoadNode>();
        NodeId start = default, end = default;
        RoadAddition? addition = null;
        try
        {
            Outcome? failure = FindNode(arguments[0], out start, addedNodes);
            failure ??= FindNode(arguments[1], out end, addedNodes);
            if (failure is { } failed)
            {
                return failed;
            }

            if (start == end)
            {
                return Fail("A road must join two different nodes.");
            }

            try
            {
                addition = World.AddRoad(
                    start, end, new PolylineShape(points), lanes?.Forward ?? 1, lanes?.Backward ?? 1,
                    kind, pavements ?? Pavements.Both, track);
            }
            catch (ArgumentException exception)
            {
                return Fail(exception.Message);
            }

            if (speedLimit is { } limit)
            {
                foreach (RoadSegment segment in addition.Segments)
                {
                    World.Roads.SetSpeedLimit(segment.Id, limit);
                }
            }
        }
        finally
        {
            // Take back the nodes this command added for its ends, so a failed road leaves nothing behind.
            if (addition is null)
            {
                foreach (RoadNode node in addedNodes.Where(node => World.Roads.SegmentsAt(node.Id).Count == 0))
                {
                    World.Roads.RemoveNode(node.Id);
                }
            }
        }

        var text = new StringBuilder();
        foreach (RoadNode node in addedNodes)
        {
            text.Append(CultureInfo.InvariantCulture, $"Added node {node.Id} at {FormatPoint(node.Position)}.").AppendLine();
        }

        text.Append(DescribeAddition(start, end, addition, kind.ToString().ToLowerInvariant()));
        if (track)
        {
            text.AppendLine().Append("The new road has tram track.");
        }
        if (pavements is { } given && given != Pavements.Both)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"Pavements of the new road: {given.ToString().ToLowerInvariant()}.");
        }
        if (speedLimit is { } set)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"Speed limit {FormatLimit(set)} for vehicles on the new road.");
        }

        if (lanes is (var there, var back2) && (there, back2) != (1, 1))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"The new road has {there} lane(s) from {start} to {end} and {back2} back.");
        }

        return Ok(text.ToString(), changed: true);
    }

    private string DescribeAddition(NodeId start, NodeId end, RoadAddition addition, string noun)
    {
        RoadNetwork roads = World.Roads;
        double length = addition.Segments.Sum(segment => roads.LengthOf(segment.Id));
        var text = new StringBuilder();
        text.Append(addition.Segments.Count == 1
            ? $"Added {noun} {addition.Segments[0].Id} from {start} to {end}, {Format(length)} m long."
            : $"Added {noun} from {start} to {end} as {JoinIds(addition.Segments)}, {Format(length)} m long.");

        foreach (RoadNode node in addition.NewNodes)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"Added junction {node.Id} at {FormatPoint(node.Position)}.");
        }

        foreach (RoadSplit split in addition.Splits)
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"Split road {split.Removed} into {JoinIds(split.Pieces)}.");
        }

        return text.ToString();
    }

    private static string JoinIds(IReadOnlyList<RoadSegment> segments) =>
        segments.Count == 2
            ? $"{segments[0].Id} and {segments[1].Id}"
            : string.Join(", ", segments.Select(segment => segment.Id));

    private Outcome RemoveRoad(string[] arguments)
    {
        if (arguments.Length != 1 || !TryParseId(arguments[0], 's', out int value))
        {
            return Fail("Usage: remove <segment>, such as remove s1.");
        }

        var id = new SegmentId(value);
        return World.Roads.RemoveSegment(id)
            ? Ok($"Removed road {id}.", changed: true)
            : Fail($"There is no road {id}. Type 'roads' to list them.");
    }

    private Outcome SetLimit(string[] arguments)
    {
        const string usage = "Usage: limit <segment> <km/h|none>, such as limit s3 30.";
        if (arguments.Length != 2 || !TryParseId(arguments[0], 's', out int value))
        {
            return Fail(usage);
        }

        double? limit = null;
        if (!arguments[1].Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseSpeedLimit(arguments[1], out double parsed))
            {
                return Fail($"{usage} The limit is from {Format(MinSpeedLimitKmh)} up to {MaxSpeedLimitKmh} km/h.");
            }

            limit = parsed;
        }

        var id = new SegmentId(value);
        if (!World.Roads.ContainsSegment(id))
        {
            return Fail($"There is no road {id}. Type 'roads' to list them.");
        }

        if (RefuseFootpath(id) is { } refusal)
        {
            return refusal;
        }

        if (World.Roads.SpeedLimitOf(id) == limit)
        {
            return Ok(limit is { } same ? $"Road {id} already has a speed limit of {FormatLimit(same)}." : $"Road {id} has no speed limit.");
        }

        World.Roads.SetSpeedLimit(id, limit);
        return Ok(
            limit is { } now ? $"Set the speed limit of road {id} to {FormatLimit(now)}." : $"Cleared the speed limit of road {id}.",
            changed: true);
    }

    private static bool TryParseLanes(string text, out int lanes) => TryParseInt(text, out lanes) && lanes is >= 0 and <= RoadSegment.MaxLanes;

    private Outcome SetLanes(string[] arguments)
    {
        const string usage = "Usage: lanes <segment> <n> [<back>], with whole numbers up to 100, not both 0, such as lanes s3 2 1.";
        int backward = 0;
        if (arguments.Length is < 2 or > 3
            || !TryParseId(arguments[0], 's', out int value)
            || !TryParseLanes(arguments[1], out int forward)
            || (arguments.Length == 3 && !TryParseLanes(arguments[2], out backward)))
        {
            return Fail(usage);
        }

        if (arguments.Length == 2)
        {
            backward = forward;
        }

        if (forward == 0 && backward == 0)
        {
            return Fail(usage);
        }

        var id = new SegmentId(value);
        if (!World.Roads.ContainsSegment(id))
        {
            return Fail($"There is no road {id}. Type 'roads' to list them.");
        }

        if (RefuseFootpath(id) is { } refusal)
        {
            return refusal;
        }

        RoadSegment segment = World.Roads.GetSegment(id);
        if (segment.LanesForward == forward && segment.LanesBackward == backward)
        {
            return Ok($"Road {id} already has {forward} lane(s) from {segment.Start} to {segment.End} and {backward} back.");
        }

        return Change<InvalidOperationException>(() =>
        {
            World.SetLanes(id, forward, backward);
            return $"Road {id} now has {forward} lane(s) from {segment.Start} to {segment.End} and {backward} back."
                + DescribeCutOff();
        });
    }

    private Outcome SetTurnLanes(string[] arguments)
    {
        const string usage = "Usage: turnlanes <segment>|<from node> <toward node> <arrows>|auto, with arrows for each lane "
            + "from the leftmost, made of l, t and r, such as turnlanes s3 n2 l,t,tr or turnlanes 100,0 200,0 lt,r.";
        if (arguments.Length != 3)
        {
            return Fail(usage);
        }

        SegmentId id;
        NodeId toward;
        if (TryParseId(arguments[0], 's', out int value))
        {
            id = new SegmentId(value);
            if (!World.Roads.ContainsSegment(id))
            {
                return Fail($"There is no road {id}. Type 'roads' to list them.");
            }

            if (FindNode(arguments[1], out toward) is { } failure)
            {
                return failure;
            }
        }
        else
        {
            // The road named by the nodes at its ends.
            NodeId from = default;
            toward = default;
            if ((FindNode(arguments[0], out from) ?? FindNode(arguments[1], out toward)) is { } failure)
            {
                return failure;
            }

            if (RoadBetween(from, toward, out id) is { } none)
            {
                return none;
            }
        }

        if (RefuseFootpath(id) is { } refusal)
        {
            return refusal;
        }

        RoadSegment segment = World.Roads.GetSegment(id);
        if (toward != segment.Start && toward != segment.End)
        {
            return Fail($"Road {id} runs from {segment.Start} to {segment.End}, so it doesn't lead to {toward}.");
        }

        var arm = new JunctionArm(id, segment.End != toward);
        TurnArrows[]? arrows = null;
        if (!arguments[2].Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            string[] lanes = arguments[2].Split(',');
            arrows = new TurnArrows[lanes.Length];
            for (int lane = 0; lane < lanes.Length; lane++)
            {
                if (!TryParseArrows(lanes[lane], out arrows[lane]))
                {
                    return Fail(usage);
                }
            }

            int count = World.Roads.LanesInto(arm);
            if (arrows.Length != count)
            {
                return Fail($"Road {id} has {count} lane(s) toward {toward}, so give arrows for each of them.");
            }
        }

        long before = World.RoadsVersion;
        World.Roads.SetTurnArrows(arm, arrows);
        return Ok(
            arrows is null
                ? $"The arrows of road {id} toward {toward} are automatic."
                : $"Set the arrows of road {id} toward {toward} to {FormatArrows(arrows)}.",
            changed: World.RoadsVersion != before);
    }

    private static bool TryParseArrows(string text, out TurnArrows arrows)
    {
        arrows = TurnArrows.None;
        foreach (char letter in text)
        {
            TurnArrows arrow = char.ToLowerInvariant(letter) switch
            {
                'l' => TurnArrows.Left,
                't' => TurnArrows.Through,
                'r' => TurnArrows.Right,
                _ => TurnArrows.None,
            };
            if (arrow == TurnArrows.None || (arrows & arrow) != 0)
            {
                return false;
            }

            arrows |= arrow;
        }

        return arrows != TurnArrows.None;
    }

    private static string FormatArrows(IEnumerable<TurnArrows> arrows) =>
        string.Join(',', arrows.Select(lane =>
            ((lane & TurnArrows.Left) != 0 ? "l" : string.Empty)
            + ((lane & TurnArrows.Through) != 0 ? "t" : string.Empty)
            + ((lane & TurnArrows.Right) != 0 ? "r" : string.Empty)));

    // Lanes are only listed where there is more than one each way, and arrows where there is something to say.
    private string DescribeLanes(RoadSegment segment)
    {
        var text = new StringBuilder();
        if (segment.IsOneWay)
        {
            text.Append(CultureInfo.InvariantCulture, $", one-way to {(segment.CanDrive(true) ? segment.End : segment.Start)}");
        }

        if (!World.Roads.LeadsBack(segment.Id) && segment.Kind == RoadKind.Road)
        {
            text.Append(", no way there and back");
        }

        if (segment.LanesForward > 1 || segment.LanesBackward > 1)
        {
            text.Append(CultureInfo.InvariantCulture, $", lanes {segment.LanesForward}/{segment.LanesBackward}");
        }

        foreach ((bool atStart, NodeId node) in (ReadOnlySpan<(bool, NodeId)>)[(false, segment.End), (true, segment.Start)])
        {
            var arm = new JunctionArm(segment.Id, atStart);
            bool set = World.Roads.TurnArrowsSetAt(arm) is not null;
            if (set || (World.Roads.LanesInto(arm) > 1 && Junction.At(World.Roads, node) is not null))
            {
                text.Append(CultureInfo.InvariantCulture, $", to {node}: {FormatArrows(World.Roads.TurnArrowsAt(arm))}");
                text.Append(set ? " (set)" : string.Empty);
            }
        }

        return text.ToString();
    }

    private Outcome SetSignals(string[] arguments)
    {
        string usage = $"Usage: signals <node> [<green seconds>|off] [left=<seconds>] [offset=<seconds>], with "
            + $"{Format(TrafficSignal.MinGreenSeconds)} to {Format(TrafficSignal.MaxGreenSeconds)} seconds of green, left 0 or "
            + $"{Format(TrafficSignal.MinLeftSeconds)} to {Format(TrafficSignal.MaxLeftSeconds)} and an offset of 0 or more, "
            + "such as signals n3 20 left=8.";
        if (arguments.Length == 0)
        {
            return Fail(usage);
        }

        TrafficSignal? signal = new(TrafficSignal.DefaultGreenSeconds);
        List<string> options = [.. arguments.Skip(1)];
        if (options.Count == 1 && options[0].Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            signal = null;
            options.Clear();
        }
        else if (options.Count > 0 && !options[0].Contains('=', StringComparison.Ordinal))
        {
            if (!TryParseNumber(options[0], out double green)
                || green is not (>= TrafficSignal.MinGreenSeconds and <= TrafficSignal.MaxGreenSeconds))
            {
                return Fail(usage);
            }

            signal = new TrafficSignal(green);
            options.RemoveAt(0);
        }

        var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string option in options)
        {
            string[] parts = option.Split('=', 2);
            if (parts.Length != 2 || !given.Add(parts[0]) || !TryParseNumber(parts[1], out double value) || value < 0)
            {
                return Fail(usage);
            }

            if (parts[0].Equals("left", StringComparison.OrdinalIgnoreCase)
                && (value == 0 || value is >= TrafficSignal.MinLeftSeconds and <= TrafficSignal.MaxLeftSeconds))
            {
                signal = signal! with { LeftSeconds = value };
            }
            else if (parts[0].Equals("offset", StringComparison.OrdinalIgnoreCase))
            {
                signal = signal! with { OffsetSeconds = value };
            }
            else
            {
                return Fail(usage);
            }
        }

        if (FindNode(arguments[0], out NodeId node) is { } failure)
        {
            return failure;
        }

        if (World.Roads.SignalAt(node) == signal)
        {
            return Ok(signal is null ? $"Node {node} has no signals." : $"Node {node} already has those signals.");
        }

        if (signal is null)
        {
            World.Roads.SetSignal(node, null);
            return Ok($"Took the signals off node {node}.", changed: true);
        }

        if (Junction.At(World.Roads, node) is not { } junction)
        {
            return Fail($"Node {node} isn't a junction: signals need at least {Junction.MinArms} roads to meet there.");
        }

        World.Roads.SetSignal(node, signal);
        var text = new StringBuilder(
            $"Put signals on node {node}: {junction.PhaseCount} {(junction.PhaseCount == 1 ? "phase" : "phases")}, "
            + $"each green for {Format(signal.GreenSeconds)} s with {Format(TrafficSignal.AllRedSeconds)} s all red between.");
        if (signal.LeftSeconds > 0)
        {
            int stages = junction.LeftStageCount(signal);
            text.Append(stages == 0
                ? " No opposite roads here have a lane only for turning left, so there is no left-turn stage."
                : $" Left turns go first for {Format(signal.LeftSeconds)} s in {stages} {(stages == 1 ? "phase" : "phases")}.");
        }

        if (signal.OffsetSeconds > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" The cycle is offset by {Format(signal.OffsetSeconds)} s.");
        }

        return Ok(text.ToString(), changed: true);
    }

    private Outcome GreenWave(string[] arguments)
    {
        const string usage = "Usage: greenwave <node> <node>… [<km/h>], with nodes written as n1 or x,y, such as greenwave n1 n2 n3 50.";

        // Nodes need their letter here, so that a bare number at the end can only be the speed.
        static bool NamesNode(string word) => word.StartsWith('n') || word.StartsWith('N') || word.Contains(',', StringComparison.Ordinal);

        string[] names = arguments;
        double? speed = null;
        if (names.Length > 0 && !NamesNode(names[^1]))
        {
            if (!TryParseSpeedLimit(names[^1], out double given))
            {
                return Fail(usage);
            }

            speed = given;
            names = names[..^1];
        }

        if (names.Length < 2 || !names.All(NamesNode))
        {
            return Fail(usage);
        }

        RoadNetwork roads = World.Roads;
        var nodes = new NodeId[names.Length];
        var junctions = new Junction[names.Length];
        for (int k = 0; k < names.Length; k++)
        {
            if (FindNode(names[k], out nodes[k]) is { } failure)
            {
                return failure;
            }

            if (Array.IndexOf(nodes, nodes[k], 0, k) >= 0)
            {
                return Fail($"Node {nodes[k]} is listed twice.");
            }

            if (Junction.At(roads, nodes[k]) is not { } junction)
            {
                return Fail($"Node {nodes[k]} isn't a junction: signals need at least {Junction.MinArms} roads to meet there.");
            }

            junctions[k] = junction;
        }

        TrafficSignal timing = nodes.Select(roads.SignalAt).FirstOrDefault(signal => signal is not null)
            ?? new TrafficSignal(TrafficSignal.DefaultGreenSeconds);
        double cycle = junctions[0].CycleSeconds(timing);
        for (int k = 1; k < nodes.Length; k++)
        {
            double other = junctions[k].CycleSeconds(timing);
            if (Math.Abs(other - cycle) > 1e-9)
            {
                return Fail(
                    $"Node {nodes[k]} would have a cycle of {Format(other)} s and node {nodes[0]} one of {Format(cycle)} s. "
                    + "A green wave needs junctions with the same number of phases and left-turn stages.");
            }
        }

        // The quickest way from each node to the next.
        var legs = new Route[nodes.Length - 1];
        for (int k = 0; k < legs.Length; k++)
        {
            var cost = speed is { } given
                ? RouteCost.TravelTime(given)
                : RouteCost.TravelTime(Agent.DefaultVehicleTopSpeed, Agent.DefaultVehicleSpeed);
            if (Router.FindRoute(roads, nodes[k], nodes[k + 1], cost) is not { } route)
            {
                return Fail($"There is no way by road from {nodes[k]} to {nodes[k + 1]}.");
            }

            legs[k] = route;
        }

        // The corridor's arm is the one it leaves the first node by, and the one it comes in to each other by.
        // The first node keeps its offset, and the others are timed from it.
        var offsets = new double[nodes.Length];
        offsets[0] = roads.SignalAt(nodes[0])?.OffsetSeconds ?? 0;
        RouteStep first = legs[0].Steps[0];
        double start = offsets[0] + junctions[0].GreenStartsAt(new JunctionArm(first.Segment, first.Forward), timing);
        double travel = 0;
        for (int k = 1; k < nodes.Length; k++)
        {
            RouteStep last = legs[k - 1].Steps[^1];
            travel += legs[k - 1].TravelSeconds!.Value;
            double offset = start + travel - junctions[k].GreenStartsAt(new JunctionArm(last.Segment, !last.Forward), timing);
            offsets[k] = Math.Round(((offset % cycle) + cycle) % cycle) % cycle;
        }

        bool changed = false;
        for (int k = 0; k < nodes.Length; k++)
        {
            TrafficSignal signal = timing with { OffsetSeconds = offsets[k] };
            changed |= roads.SignalAt(nodes[k]) != signal;
            roads.SetSignal(nodes[k], signal);
        }

        string at = speed is { } wave ? $"at {FormatLimit(wave)}" : "at vehicles' own speed";
        return Ok(
            $"Green wave {at}, cycle {Format(cycle)} s: "
            + string.Join(", ", nodes.Select((node, k) => $"{node} offset {Format(offsets[k])} s")) + ".",
            changed);
    }

    /// <summary>Parses a speed limit in km/h into metres per second.</summary>
    private static bool TryParseSpeedLimit(string text, out double metresPerSecond)
    {
        metresPerSecond = 0;
        if (!TryParseNumber(text, out double kmh) || kmh < MinSpeedLimitKmh || kmh > MaxSpeedLimitKmh)
        {
            return false;
        }

        metresPerSecond = SpeedLimits.FromKilometresPerHour(kmh);
        return true;
    }

    private static string FormatLimit(double metresPerSecond) => $"{Format(SpeedLimits.ToKilometresPerHour(metresPerSecond))} km/h";

    private string ListLevelCrossings()
    {
        RoadNetwork roads = World.Roads;
        if (roads.LevelCrossings.Count == 0)
        {
            return "There are no level crossings. A road or footpath drawn across a railway at its height makes one.";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Level crossings ({roads.LevelCrossings.Count}):");
        foreach (LevelCrossing crossing in roads.LevelCrossings)
        {
            string barriers = (Simulation.Technique as AgentTechnique)?.LevelCrossingStateOf(roads, crossing) switch
            {
                LevelCrossingState.Warning => "lights flashing",
                LevelCrossingState.Closed => "barriers down",
                _ => "open",
            };
            string what = roads.GetSegment(crossing.Road).Kind == RoadKind.Footpath ? "Footpath" : "Road";
            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"  {what} {crossing.Road} over railway {crossing.Rail} at {FormatPoint(crossing.Position)}: {barriers}");
        }

        return text.ToString();
    }

    private string ListRoads()
    {
        RoadNetwork roads = World.Roads;
        if (roads.Nodes.Count == 0)
        {
            return "There are no roads yet. Add nodes with 'node' and join them with 'road'.";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Nodes ({roads.Nodes.Count}):");
        foreach (RoadNode node in roads.Nodes.OrderBy(node => node.Id.Value))
        {
            string signals = roads.SignalAt(node.Id) is { } signal ? DescribeSignal(node.Id, signal) : string.Empty;
            string crossing = roads.CrossingAt(node.Id) is { } marked ? $", {Describe(marked.Kind)}" : string.Empty;
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"  {node.Id} at {FormatPoint(node.Position)}{signals}{crossing}");
        }

        text.AppendLine().Append(CultureInfo.InvariantCulture, $"Roads ({roads.Segments.Count}):");
        foreach (RoadSegment segment in roads.Segments.OrderBy(segment => segment.Id.Value))
        {
            string limit = segment.SpeedLimit is { } speed ? $", limit {FormatLimit(speed)}" : string.Empty;
            string kind = segment.Kind == RoadKind.Road
                ? segment.HasTram ? ", tram track" : string.Empty
                : ", " + segment.Kind.ToString().ToLowerInvariant();
            string lanes = segment.Kind == RoadKind.Road ? DescribeLanes(segment) : string.Empty;
            string pavements = segment.Kind is RoadKind.Road or RoadKind.Tramway && segment.Pavements != Pavements.Both
                ? $", pavements {segment.Pavements.ToString().ToLowerInvariant()}"
                : string.Empty;
            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"  {segment.Id} from {segment.Start} to {segment.End}, {Format(roads.LengthOf(segment.Id))} m{kind}{limit}{lanes}{pavements}");
        }

        return text.ToString();
    }

    private string DescribeSignal(NodeId node, TrafficSignal signal)
    {
        string left = signal.LeftSeconds > 0 ? $", {Format(signal.LeftSeconds)} s left" : string.Empty;
        string offset = signal.OffsetSeconds > 0 ? $", offset {Format(signal.OffsetSeconds)} s" : string.Empty;
        string cycle = Junction.At(World.Roads, node) is { } junction ? $", cycle {Format(junction.CycleSeconds(signal))} s" : string.Empty;
        return $", signals ({Format(signal.GreenSeconds)} s green{left}{offset}){cycle}";
    }

    private Outcome AddBuilding(string[] arguments)
    {
        const string usage = "Usage: building <residential|commercial|industrial> <x> <y>, where x and y are cell numbers.";
        if (arguments.Length != 3
            || !TryParseName(arguments[0], out BuildingType type)
            || !TryParseInt(arguments[1], out int x)
            || !TryParseInt(arguments[2], out int y))
        {
            return Fail(usage);
        }

        LandGrid land = World.Land;
        if (!land.Contains(x, y))
        {
            return Fail($"The map's cells go from (0, 0) to ({land.Width - 1}, {land.Height - 1}).");
        }

        return Change<ArgumentException>(() =>
        {
            Building building = World.AddBuilding(type, x, y);
            return $"Added {type.ToString().ToLowerInvariant()} building {building.Id} on cell ({x}, {y}).";
        });
    }

    private Outcome RemoveBuilding(string[] arguments)
    {
        if (arguments.Length != 1 || !TryParseId(arguments[0], 'b', out int value))
        {
            return Fail("Usage: remove-building <building>, such as remove-building b1.");
        }

        var id = new BuildingId(value);
        return World.RemoveBuilding(id)
            ? Ok($"Removed building {id}.", changed: true)
            : Fail($"There is no building {id}. Type 'buildings' to list them.");
    }

    private string ListBuildings()
    {
        BuildingRegistry buildings = World.Buildings;
        if (buildings.Count == 0)
        {
            return "There are no buildings yet. Add one with 'building'.";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Buildings ({buildings.Count}):");
        foreach (Building building in buildings.All.OrderBy(building => building.Id.Value))
        {
            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"  {building.Id} {building.Type.ToString().ToLowerInvariant()} on cell ({building.X}, {building.Y}), {Describe(building)}");
        }

        return text.ToString();
    }

    private static string Describe(Building building) =>
        building.Residents > 0 ? $"{building.Residents} residents" : $"{building.Jobs} jobs";

    private Outcome AddAgent(string[] arguments)
    {
        const string usage = "Usage: agent <person|vehicle|bus|tram> <node>, where the node is such as n1, or a point x,y[,z] where a node is.";
        if (arguments.Length != 2
            || !TryParseName(arguments[0], out AgentKind kind))
        {
            return Fail(usage);
        }

        if (kind == AgentKind.Train)
        {
            return Fail("Trains are run by lines: add stations and a train line.");
        }

        if (FindNode(arguments[1], out NodeId at) is { } failure)
        {
            return failure;
        }

        Agent agent = Simulation.AddAgent(kind, at);
        return Ok($"Added {KindName(agent)} agent {agent.Id} at node {at}.", changed: true);
    }

    private Outcome RemoveAgent(string[] arguments)
    {
        if (arguments.Length != 1 || !TryParseId(arguments[0], 'a', out int value))
        {
            return Fail("Usage: remove-agent <agent>, such as remove-agent a1.");
        }

        var id = new AgentId(value);
        if (Simulation.Agents.FirstOrDefault(candidate => candidate.Id == id) is not { } agent)
        {
            return NoAgent(id);
        }

        // The commuter system owns its agents and would wait for ever for one taken from under it (decision 0029).
        if (Simulation.Commuters?.Commuters.Any(commuter => commuter.Agent == agent) == true)
        {
            return Fail($"Agent {id} is a commuter on a trip, so it can't be removed. 'commuters off' removes them all.");
        }

        if (OwnedByLine(agent) is { } owned)
        {
            return owned;
        }

        ((AgentTechnique)Simulation.Technique).RemoveAgent(agent);
        Simulation.Transit?.Tidy();
        return Ok($"Removed {KindName(agent)} agent {id}.", changed: true);
    }

    private static Outcome NoAgent(AgentId id) => Fail($"There is no agent {id}. Type 'agents' to list them.");

    private Outcome SendAgent(string[] arguments)
    {
        if (arguments.Length != 2 || !TryParseId(arguments[0], 'a', out int value))
        {
            return Fail("Usage: send <agent> <node>, such as send a1 n3, or a point x,y[,z] where a node is.");
        }

        var id = new AgentId(value);
        if (Simulation.Agents.FirstOrDefault(candidate => candidate.Id == id) is not { } agent)
        {
            return NoAgent(id);
        }

        if (OwnedByLine(agent) is { } owned)
        {
            return owned;
        }

        if (FindNode(arguments[1], out NodeId destination) is { } failure)
        {
            return failure;
        }

        // People take a bus where that is quicker than walking.
        bool sent = agent.Kind == AgentKind.Person && Simulation.Transit is { } transit
            ? transit.Send(agent, destination, point: null)
            : Simulation.SendAgent(agent, destination);
        if (!sent)
        {
            return Fail(agent.Kind == AgentKind.Person
                ? $"There is no way on foot for {id} to {destination}."
                : $"There is no road route for {id} to {destination}.");
        }

        return Ok(
            agent.State == AgentState.Travelling
                ? agent.Kind == AgentKind.Person
                    ? Simulation.Transit?.Passengers.Contains(agent) == true
                        ? $"Sent person {id} to node {destination} by {(HasTramLines ? "public transport" : "bus")}."
                        : $"Sent person {id} to node {destination}, {Format(agent.Walk!.TotalLength)} m on foot."
                    : $"Sent {KindName(agent)} {id} to node {destination}, {Format(agent.Route!.TotalLength)} m by road."
                : $"Agent {id} is already at node {destination}.",
            changed: true);
    }

    private string ListAgents()
    {
        IReadOnlyList<Agent> agents = Simulation.Agents;
        if (agents.Count == 0)
        {
            return "There are no agents yet. Add one with 'agent'.";
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Agents ({agents.Count}):");
        foreach (Agent agent in agents.OrderBy(agent => agent.Id.Value))
        {
            string what = agent.Line is { } line && World.Transit.Find(line) is { } on
                ? $"of line {on.Name} {(agent.IsAtStop ? "waiting at" : "on its way to")} {Simulation.Transit?.StopOf(agent)?.Name ?? "a stop"}, now at {FormatPoint(agent.Position)}"
                : DescribeActivity(agent);
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"  {agent.Id} {KindName(agent)} {what}");
        }

        return text.ToString();
    }

    private string DescribeActivity(Agent agent) => agent.State switch
    {
        AgentState.Travelling when agent.RidingIn is { Line: { } on } bus =>
            $"riding {KindName(bus)} {bus.Id} of line {World.Transit.Find(on)?.Name} to node {agent.Destination}",
        AgentState.Travelling when agent.WaitingAt is { } stop =>
            $"waiting at {World.Transit.Find(stop)?.Name} for a {ModeName(World.Transit.Find(stop)?.Mode)} to node {agent.Destination}",
        AgentState.Travelling when Simulation.Transit?.StationOf(agent) is { } station =>
            $"on the stairs at {station.Name} to node {agent.Destination}",
        AgentState.Travelling =>
            $"travelling to node {agent.Destination}, {Format(agent.Progress)} of {Format(agent.Route?.TotalLength ?? agent.Walk!.TotalLength)} m, now at {FormatPoint(agent.Position)}",
        AgentState.Arrived when agent.Node is { } node => $"arrived at node {node}",
        _ when agent.Node is { } node => $"idle at node {node}",
        _ => $"idle off the roads at {FormatPoint(agent.Position)}",
    };

    private static string KindName(Agent agent) => agent.Kind.ToString().ToLowerInvariant();

    /// <summary>Finds the node a road end or an agent command names: a node ID, or a point where a node is.</summary>
    /// <param name="text">The node ID or point, as typed.</param>
    /// <param name="id">The node found.</param>
    /// <param name="addedNodes">
    /// For a road end, where to list the node that is added at a point with none. Null never adds nodes.
    /// </param>
    /// <returns>A failure, or null if the node was found.</returns>
    private Outcome? FindNode(string text, out NodeId id, List<RoadNode>? addedNodes = null)
    {
        id = default;
        if (!text.Contains(',', StringComparison.Ordinal))
        {
            if (!TryParseId(text, 'n', out int value))
            {
                return Fail($"'{text}' isn't a node or a point. Write nodes as n1, and points as x,y or x,y,z.");
            }

            id = new NodeId(value);
            return World.Roads.ContainsNode(id) ? null : Fail($"There is no node {id}. Type 'roads' to list them.");
        }

        if (!TryParsePoint(text, out Point3 point, out string? error))
        {
            return Fail(error);
        }

        if (!World.Roads.TryFindNode(point, out RoadNode? node))
        {
            if (addedNodes is null)
            {
                return Fail($"There is no road node at {FormatPoint(point)}. Type 'roads' to list them.");
            }

            try
            {
                node = World.AddNode(point);
            }
            catch (ArgumentException exception)
            {
                return Fail(exception.Message);
            }

            addedNodes.Add(node);
        }

        id = node.Id;
        return null;
    }

    private static string[] Words(string line)
    {
        // A # only starts a comment at the start of a word, so a path such as maps/a#1.txt stays whole.
        int comment = line.IndexOf('#', StringComparison.Ordinal);
        while (comment > 0 && !char.IsWhiteSpace(line[comment - 1]))
        {
            comment = line.IndexOf('#', comment + 1);
        }

        return (comment >= 0 ? line[..comment] : line).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    private Outcome PaintLand(string[] arguments)
    {
        const string usage = "Usage: land <ground|water> <x> <y> [<x2> <y2>], where x and y are cell numbers.";
        if (arguments.Length is not (3 or 5)
            || !TryParseName(arguments[0], out LandType type)
            || !TryParseRectangle(arguments[1..], out int x1, out int y1, out int x2, out int y2))
        {
            return Fail(usage);
        }

        LandGrid land = World.Land;
        if (!land.Contains(x1, y1) || !land.Contains(x2, y2))
        {
            return Fail($"The map's cells go from (0, 0) to ({land.Width - 1}, {land.Height - 1}).");
        }

        (int west, int east) = (Math.Min(x1, x2), Math.Max(x1, x2));
        (int south, int north) = (Math.Min(y1, y2), Math.Max(y1, y2));

        int count = (east - west + 1) * (north - south + 1);
        string name = type.ToString().ToLowerInvariant();
        return Change<InvalidOperationException>(() =>
        {
            World.SetLand(x1, y1, x2, y2, type);
            return count == 1
                ? $"Set cell ({west}, {south}) to {name}."
                : $"Set {count} cells from ({west}, {south}) to ({east}, {north}) to {name}.";
        });
    }

    private Outcome SetHeight(string[] arguments)
    {
        const string usage = "Usage: height <i> <j> [<i2> <j2>] <z>, where i and j are corner numbers and z is in metres.";
        if (arguments.Length is not (3 or 5)
            || !TryParseRectangle(arguments[..^1], out int i1, out int j1, out int i2, out int j2)
            || !TryParseNumber(arguments[^1], out double z))
        {
            return Fail(usage);
        }

        LandGrid land = World.Land;
        foreach ((int i, int j) in (ReadOnlySpan<(int, int)>)[(i1, j1), (i2, j2)])
        {
            if (i < 0 || i > land.Width || j < 0 || j > land.Height)
            {
                return Fail($"The map's corners go from (0, 0) to ({land.Width}, {land.Height}).");
            }
        }

        (int west, int east) = (Math.Min(i1, i2), Math.Max(i1, i2));
        (int south, int north) = (Math.Min(j1, j2), Math.Max(j1, j2));
        var corners = new List<(int, int, double)>();
        for (int j = south; j <= north; j++)
        {
            for (int i = west; i <= east; i++)
            {
                corners.Add((i, j, z));
            }
        }

        return Change<InvalidOperationException>(() =>
        {
            World.SetCornerElevations(corners);
            return corners.Count == 1
                ? $"Set the ground height at corner ({west}, {south}) to {Format(z)} m."
                : $"Set the ground height at {corners.Count} corners from ({west}, {south}) to ({east}, {north}) to {Format(z)} m.";
        });
    }

    private Outcome RaiseHill(string[] arguments)
    {
        if (arguments.Length != 4
            || !TryParseNumber(arguments[0], out double x)
            || !TryParseNumber(arguments[1], out double y)
            || !TryParseNumber(arguments[2], out double radius)
            || !TryParseNumber(arguments[3], out double height)
            || radius <= 0)
        {
            return Fail("Usage: hill <x> <y> <radius> <height>, in metres, with a radius above 0.");
        }

        // A smooth bump: the full height in the middle, easing to nothing at the radius.
        // It adds to the ground that's already there, so hills can overlap.
        LandGrid land = World.Land;
        var corners = new List<(int, int, double)>();
        for (int j = 0; j <= land.Height; j++)
        {
            for (int i = 0; i <= land.Width; i++)
            {
                double dx = (i * land.CellSize) - x, dy = (j * land.CellSize) - y;
                double distance = Math.Sqrt((dx * dx) + (dy * dy));
                if (distance < radius)
                {
                    double rise = height * (1 + Math.Cos(Math.PI * distance / radius)) / 2;
                    corners.Add((i, j, land.GetCornerElevation(i, j) + rise));
                }
            }
        }

        if (corners.Count == 0)
        {
            return Fail("The hill doesn't reach any corner of the map. Give a larger radius or move it onto the map.");
        }

        if (corners.Any(corner => !(Math.Abs(corner.Item3) <= MaxNumber)))
        {
            return Fail($"The ground would then be more than {Format(MaxNumber)} m above or below zero.");
        }

        string kind = height >= 0 ? "hill" : "valley";
        return Change<InvalidOperationException>(() =>
        {
            World.SetCornerElevations(corners);
            return $"Raised a {kind} of {Format(Math.Abs(height))} m at ({Format(x)}, {Format(y)}) with a radius of {Format(radius)} m.";
        });
    }

    /// <summary>Parses a point written x,y or x,y,z. Without a z, it's the ground height there.</summary>
    private bool TryParsePoint(string text, out Point3 point, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error)
    {
        point = default;
        error = null;
        string[] parts = text.Split(',');
        double z = 0;
        if (parts.Length is < 2 or > 3
            || !TryParseNumber(parts[0], out double x)
            || !TryParseNumber(parts[1], out double y)
            || (parts.Length == 3 && !TryParseNumber(parts[2], out z)))
        {
            error = $"'{text}' isn't a point. Write points as x,y or x,y,z with no spaces.";
            return false;
        }

        if (parts.Length == 2 && !World.Land.TryGetGroundElevation(new Point3(x, y, 0), out z))
        {
            error = $"'{text}' is off the map, so there is no ground height there. Write it as x,y,z.";
            return false;
        }

        point = new Point3(x, y, z);
        return true;
    }

    /// <summary>Parses "x y" as a single cell or corner, or "x1 y1 x2 y2" as a rectangle of them.</summary>
    private static bool TryParseRectangle(string[] arguments, out int x1, out int y1, out int x2, out int y2)
    {
        x2 = y2 = 0;
        bool parsed = TryParseInt(arguments[0], out x1) & TryParseInt(arguments[1], out y1);
        if (arguments.Length == 2)
        {
            (x2, y2) = (x1, y1);
            return parsed;
        }

        return parsed & TryParseInt(arguments[2], out x2) & TryParseInt(arguments[3], out y2);
    }

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && Math.Abs(value) <= MaxNumber;

    /// <summary>Parses the name of an enum value, in any case. Numbers aren't names.</summary>
    private static bool TryParseName<T>(string text, out T value)
        where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value) && !int.TryParse(text, out _);

    /// <summary>Parses an ID such as "n3" or "3", where the letter is optional.</summary>
    private static bool TryParseId(string text, char prefix, out int value)
    {
        ReadOnlySpan<char> digits = text.Length > 0 && char.ToLowerInvariant(text[0]) == prefix ? text.AsSpan(1) : text;
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static Outcome Ok(string output, bool changed = false) => new(output, changed, Failed: false);

    private static Outcome Fail(string output) => new(output, Changed: false, Failed: true);

    /// <summary>Makes a change that the world may refuse by throwing <typeparamref name="TRefusal"/>.</summary>
    /// <param name="change">Makes the change, and says what it did.</param>
    private static Outcome Change<TRefusal>(Func<string> change)
        where TRefusal : Exception
    {
        try
        {
            return Ok(change(), changed: true);
        }
        catch (TRefusal exception)
        {
            return Fail(exception.Message);
        }
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatPoint(Point3 point) => $"({Format(point.X)}, {Format(point.Y)}, {Format(point.Z)})";

    /// <summary>What a command did: its output, whether it changed the world, and whether it failed.</summary>
    private readonly record struct Outcome(string Output, bool Changed, bool Failed);
}
