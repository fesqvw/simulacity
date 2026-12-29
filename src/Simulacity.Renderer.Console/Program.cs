using Simulacity.Contracts;
using Simulacity.Renderer.Console;
using Simulacity.Transport.NamedPipes;

// The console renderer: only draws the state the simulator sends it. It never runs the simulation
// or changes it. Its only state is which part of the map is on screen, which the keys below move
// (decision 0014). Start it by hand, before or after the simulator (decision 0005).

using var exit = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    exit.Cancel();
};

// Close-up views are drawn with line and block characters.
Console.OutputEncoding = System.Text.Encoding.UTF8;

var screen = new Screen();
await using var receiver = new NamedPipeStateReceiver();
receiver.ConnectionChanged += connected =>
{
    if (!connected)
    {
        screen.ShowMessage("Simulator disconnected. Waiting for it to start again...");
    }
};

// Drawing hides the cursor, so show it again however the renderer exits.
try
{
    screen.ShowMessage("Waiting for the simulator to start...");
    Task keys = Task.Run(() => screen.ReadKeysAsync(exit), exit.Token);

    try
    {
        await foreach (SimulationSnapshot snapshot in receiver.ReceiveAsync(exit.Token))
        {
            screen.Show(snapshot);
        }
    }
    catch (OperationCanceledException) when (exit.IsCancellationRequested)
    {
    }

    exit.Cancel();
    try
    {
        await keys;
    }
    catch (OperationCanceledException)
    {
    }
}
finally
{
    Screen.RestoreCursor();
}

/// <summary>
/// What's on screen: the latest snapshot and the viewport onto it. Snapshots and key presses
/// arrive on different threads, so every change to the screen takes the lock.
/// </summary>
internal sealed class Screen
{
    private const string Title = "Simulacity renderer";
    private const string Controls = "WASD or arrows: move   + -: zoom   F: fit the map   H: heights on/off   L: speed limits   T: bus routes   Q or Ctrl+C: exit";

    // The title, the info line, the three legends (buildings, agents, height) and the key to the characters,
    // the controls and the blank lines between them, and the one line a console keeps free at the bottom.
    private const int LinesAroundMap = 12;

    // The first line, with the credit an imported map's data must be shown with (decision 0056).
    private string Heading => _snapshot?.Attribution is { } credit ? $"{credit}   {Title}" : Title;

    private readonly Lock _lock = new();
    private SimulationSnapshot? _snapshot;
    private MapViewport? _view;
    private (int Columns, int Rows) _space;
    private (int Width, int Height) _window;
    private bool _showHeights = true;
    private bool _showSpeedLimits;
    private bool _showRoutes;
    private DetailScene? _scene;
    private readonly ScreenDiff _diff = new();

    public static void RestoreCursor()
    {
        if (!Console.IsOutputRedirected)
        {
            Console.CursorVisible = true;
        }
    }

    public void ShowMessage(string message)
    {
        lock (_lock)
        {
            _snapshot = null;
            Write([new Line(message)]);
        }
    }

    public void Show(SimulationSnapshot snapshot)
    {
        lock (_lock)
        {
            // A different map, such as after the simulator's 'new' command, starts with a fresh view.
            if (_view is null || _snapshot is null || !SameMap(_snapshot.Land, snapshot.Land))
            {
                _space = MapSpace();
                _view = MapViewport.Initial(snapshot.Land, _space.Columns, _space.Rows);
            }

            _snapshot = snapshot;
            Redraw();
        }
    }

    /// <summary>Moves the view on key presses, and redraws when the window is resized, until cancelled.</summary>
    public async Task ReadKeysAsync(CancellationTokenSource exit)
    {
        bool interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        while (!exit.IsCancellationRequested)
        {
            if (interactive && Console.KeyAvailable)
            {
                ConsoleKeyInfo key = Console.ReadKey(intercept: true);
                if (key.Key is ConsoleKey.Q or ConsoleKey.Escape)
                {
                    exit.Cancel();
                    return;
                }

                lock (_lock)
                {
                    Handle(key);
                }

                continue;
            }

            if (interactive)
            {
                lock (_lock)
                {
                    if (_snapshot is not null && WindowSize() != _window)
                    {
                        Redraw();
                    }
                }
            }

            await Task.Delay(30, exit.Token).ConfigureAwait(false);
        }
    }

    private void Handle(ConsoleKeyInfo key)
    {
        if (_snapshot is null || _view is null)
        {
            return;
        }

        if (key.Key == ConsoleKey.H)
        {
            _showHeights = !_showHeights;
            Redraw();
            return;
        }

        if (key.Key == ConsoleKey.T)
        {
            _showRoutes = !_showRoutes;
            Redraw();
            return;
        }

        if (key.Key == ConsoleKey.L)
        {
            _showSpeedLimits = !_showSpeedLimits;
            Redraw();
            return;
        }

        LandSnapshot land = _snapshot.Land;
        (int columns, int rows) = _space;
        MapViewport? moved = (key.Key, key.KeyChar) switch
        {
            (ConsoleKey.W or ConsoleKey.UpArrow, _) => _view.Pan(0, 1, land, columns, rows),
            (ConsoleKey.S or ConsoleKey.DownArrow, _) => _view.Pan(0, -1, land, columns, rows),
            (ConsoleKey.A or ConsoleKey.LeftArrow, _) => _view.Pan(-1, 0, land, columns, rows),
            (ConsoleKey.D or ConsoleKey.RightArrow, _) => _view.Pan(1, 0, land, columns, rows),
            (ConsoleKey.OemPlus or ConsoleKey.Add, _) or (_, '+' or '=') => _view.Zoom(1, land, columns, rows),
            (ConsoleKey.OemMinus or ConsoleKey.Subtract, _) or (_, '-' or '_') => _view.Zoom(-1, land, columns, rows),
            (ConsoleKey.F, _) => MapViewport.Fit(land, columns, rows),
            _ => null,
        };

        if (moved is not null)
        {
            _view = moved;
            Redraw();
        }
    }

    private void Redraw()
    {
        if (_snapshot is null || _view is null)
        {
            return;
        }

        // After a resize, keep the same place in the middle of the view.
        (int Columns, int Rows) space = MapSpace();
        if (space != _space)
        {
            (double x, double y) = _view.Centre(_space.Columns, _space.Rows);
            _view = _view.CentredOn(x, y, space.Columns, space.Rows);
            _space = space;
        }

        LandSnapshot land = _snapshot.Land;
        (double centreX, double centreY) = _view.Centre(_space.Columns, _space.Rows);
        string info = InfoLine.Describe(_snapshot, centreX, centreY, _view.MetresPerRow);
        // Close by, roads and vehicles are drawn to size (decision 0068).
        bool close = DetailView.Applies(_view);
        MapPicture picture = close
            ? DetailView.Render(
                _snapshot, _scene = DetailScene.For(_snapshot, _scene), _view, _space.Columns, _space.Rows,
                _showSpeedLimits, _showRoutes)
            : MapView.Render(_snapshot, _view, _space.Columns, _space.Rows, _showSpeedLimits, _showRoutes);

        // Colours only make sense in a terminal. Height is shown as the background of the land (decision 0015).
        bool colour = _showHeights && !Console.IsOutputRedirected;
        HeightShading shading = HeightShading.For(land);
        (string legendText, string legendColoured) = shading.Legend();
        (string buildingsText, string buildingsColoured) = BuildingColours.Legend();
        (string agentsText, string agentsColoured) = AgentColours.Legend();
        var lines = new List<Line> { new(info), new(string.Empty) };
        for (int row = 0; row < picture.Rows.Count; row++)
        {
            lines.Add(new Line(picture.Rows[row], colour ? shading.Colour(picture, row) : null));
        }

        lines.Add(new Line(string.Empty));
        string signals = _snapshot.Roads.Nodes.Any(node => node.Signals is not null) ? MapView.SignalLegend : string.Empty;
        string footpaths = _snapshot.Roads.Segments.Any(segment => segment.Kind == RoadKindSnapshot.Footpath)
            ? MapView.FootpathLegend
            : string.Empty;
        CrossingSnapshot[] marked = [.. _snapshot.Roads.Nodes.SelectMany(node => node.Crossings ?? [])];
        string crossings = (marked.Any(crossing => crossing.Kind == CrossingKindSnapshot.Zebra) ? MapView.CrossingLegend : string.Empty)
            + (marked.Any(crossing => crossing.Kind == CrossingKindSnapshot.Signalled) ? MapView.WalkLightLegend : string.Empty);
        string tramTrack = !_showSpeedLimits
            && _snapshot.Roads.Segments.Any(segment => segment.HasTram || segment.Kind == RoadKindSnapshot.Tramway)
                ? MapView.TramLegend
                : string.Empty;
        string railway = _snapshot.Roads.Segments.Any(segment => segment.Kind == RoadKindSnapshot.Rail)
            ? MapView.RailLegend
            : string.Empty;
        if (_snapshot.Roads.LevelCrossings.Count > 0)
        {
            railway += MapView.LevelCrossingLegend;
        }

        if (_snapshot.Roads.Segments.Any(segment => segment.Kind == RoadKindSnapshot.Rail
            && segment.Stretches.Any(stretch => stretch.Level == RoadLevelKind.Tunnel)))
        {
            railway += MapView.RailTunnelLegend;
        }
        string oneWays = _snapshot.Roads.Segments.Any(segment => segment.LanesForward == 0 || segment.LanesBackward == 0)
            ? MapView.OneWayLegend
            : string.Empty;
        lines.Add(new Line(close
            ? DetailView.Legend + oneWays
            : (_showSpeedLimits ? MapView.SpeedLimitLegend : MapView.Legend) + footpaths + railway + tramTrack + oneWays + signals + crossings));
        lines.Add(new Line(buildingsText, colour ? buildingsColoured : null));
        lines.Add(new Line(agentsText, colour ? agentsColoured : null));
        TransitSnapshot transit = _snapshot.Transit;
        if (transit.Stops.Count > 0 || transit.Lines.Count > 0)
        {
            (string linesText, string linesColoured) = TransitKey.Legend(transit, _showRoutes);
            lines.Add(new Line(linesText, colour ? linesColoured : null));
        }

        lines.Add(_showHeights ? new Line(legendText, colour ? legendColoured : null) : new Line("Height: hidden (press H)"));
        lines.Add(new Line(Controls));
        Write(lines);
    }

    /// <summary>Writes over the lines that changed, without clearing the window, so a redraw doesn't flicker.</summary>
    private void Write(IReadOnlyList<Line> lines)
    {
        if (Console.IsOutputRedirected)
        {
            Console.WriteLine(Heading);
            Console.WriteLine();
            foreach (Line line in lines)
            {
                Console.WriteLine(line.Text);
            }

            return;
        }

        (int width, int height) = WindowSize();
        if ((width, height) != _window)
        {
            Console.Clear();
            _diff.Reset();
            _window = (width, height);
        }

        Console.CursorVisible = false;
        List<Line> all = [new(Heading), new(string.Empty), .. lines];
        var rows = new string[height - 1];
        for (int row = 0; row < rows.Length; row++)
        {
            Line line = row < all.Count ? all[row] : new(string.Empty);
            rows[row] = line.Text.Length >= width
                ? line.Text[..(width - 1)] // Too long to colour safely, so plain and cut.
                : (line.Coloured ?? line.Text) + new string(' ', width - 1 - line.Text.Length);
        }

        foreach ((int row, string text) in _diff.Changes(rows))
        {
            Console.SetCursorPosition(0, row);
            Console.Write(text);
        }
    }

    private static bool SameMap(LandSnapshot a, LandSnapshot b) =>
        a.Width == b.Width && a.Height == b.Height && a.CellSize == b.CellSize;

    private static (int Width, int Height) WindowSize() =>
        Console.IsOutputRedirected ? (121, 48) : (Math.Max(Console.WindowWidth, 3), Math.Max(Console.WindowHeight, LinesAroundMap + 2));

    /// <summary>The space left for the map once everything around it is drawn.</summary>
    private static (int Columns, int Rows) MapSpace()
    {
        (int width, int height) = WindowSize();
        return (Math.Max(width - 1, 2), Math.Max(height - LinesAroundMap, 1));
    }
}

/// <summary>A line of the screen: its plain text, and optionally the same with colour codes.</summary>
internal readonly record struct Line(string Text, string? Coloured = null);
