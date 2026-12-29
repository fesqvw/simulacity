using Simulacity.Contracts;

namespace Simulacity.Renderer.Console;

/// <summary>
/// Which part of the map is on screen, and at what scale (decision 0014). This is the renderer's
/// only state, and it never affects the simulation.
/// </summary>
/// <remarks>
/// Console characters are about twice as tall as they are wide, so each character covers half as
/// many metres across as it does down, which keeps distances in proportion.
/// </remarks>
/// <param name="West">The world x of the view's left edge, in metres.</param>
/// <param name="North">The world y of the view's top edge, in metres.</param>
/// <param name="MetresPerRow">How many metres each row of characters covers from north to south.</param>
public sealed record MapViewport(double West, double North, double MetresPerRow)
{
    /// <summary>The least detail the closest zoom has: four rows per cell, where cells are small (decision 0068).</summary>
    private const double MostRowsPerCell = 4;

    /// <summary>The closest zoom, in metres per row: a lane is then about five rows or ten columns wide.</summary>
    private const double FinestMetresPerRow = 0.625;

    /// <summary>How many metres each column of characters covers from west to east.</summary>
    public double MetresPerColumn => MetresPerRow / 2;

    /// <summary>The scale that shows the whole map in the space, but never coarser rows than one cell.</summary>
    public static MapViewport Fit(LandSnapshot land, int columns, int rows)
    {
        ArgumentNullException.ThrowIfNull(land);

        double mapWidth = land.Width * land.CellSize;
        double mapHeight = land.Height * land.CellSize;
        double metresPerRow = Math.Max(land.CellSize, Math.Max(mapHeight / rows, 2 * mapWidth / columns));
        return new MapViewport(0, mapHeight, metresPerRow);
    }

    /// <summary>
    /// The view to start with: the whole map if it fits at one row per cell, or else one row per
    /// cell centred on the map, to move around in.
    /// </summary>
    public static MapViewport Initial(LandSnapshot land, int columns, int rows)
    {
        ArgumentNullException.ThrowIfNull(land);

        MapViewport fit = Fit(land, columns, rows);
        if (fit.MetresPerRow <= land.CellSize)
        {
            return fit;
        }

        return new MapViewport(0, 0, land.CellSize).CentredOn(land.Width * land.CellSize / 2, land.Height * land.CellSize / 2, columns, rows);
    }

    /// <summary>The same scale, moved so the space's middle is at a world position.</summary>
    public MapViewport CentredOn(double x, double y, int columns, int rows) =>
        this with { West = x - (columns * MetresPerColumn / 2), North = y + (rows * MetresPerRow / 2) };

    /// <summary>
    /// Moves the view by a quarter of the space for each step: east and north for positive steps.
    /// The middle of the view stays on the map.
    /// </summary>
    public MapViewport Pan(int stepsEast, int stepsNorth, LandSnapshot land, int columns, int rows)
    {
        ArgumentNullException.ThrowIfNull(land);

        (double x, double y) = Centre(columns, rows);
        x += stepsEast * Math.Max(1, columns / 4) * MetresPerColumn;
        y += stepsNorth * Math.Max(1, rows / 4) * MetresPerRow;
        return CentredOn(
            Math.Clamp(x, 0, land.Width * land.CellSize),
            Math.Clamp(y, 0, land.Height * land.CellSize),
            columns,
            rows);
    }

    /// <summary>
    /// Zooms in (positive steps) or out (negative steps) by a factor of two each, keeping the same
    /// place in the middle. It stops at 0.625 m per row (or four rows per cell, if that is closer), and when the whole map fits.
    /// </summary>
    public MapViewport Zoom(int stepsIn, LandSnapshot land, int columns, int rows)
    {
        ArgumentNullException.ThrowIfNull(land);

        double finest = Math.Min(land.CellSize / MostRowsPerCell, FinestMetresPerRow);
        double coarsest = Math.Max(Fit(land, columns, rows).MetresPerRow, finest);
        double metresPerRow = Math.Clamp(MetresPerRow / Math.Pow(2, stepsIn), finest, coarsest);
        (double x, double y) = Centre(columns, rows);
        return (this with { MetresPerRow = metresPerRow }).CentredOn(x, y, columns, rows);
    }

    /// <summary>The world position in the middle of the space.</summary>
    public (double X, double Y) Centre(int columns, int rows) =>
        (West + (columns * MetresPerColumn / 2), North - (rows * MetresPerRow / 2));
}

/// <summary>
/// Draws a snapshot's map as text, seen from above with north at the top (decisions 0009 and 0010).
/// </summary>
/// <remarks>
/// Heights can't be shown top-down. The simulator says which stretches of road are bridges and
/// tunnels (decision 0012), and where roads overlap the one on top wins. A building fills the
/// characters whose middle is on its cell (decision 0018), under bridges and nodes but over roads on the ground.
/// An agent is one character at its position, over everything else (decision 0019), including when it's in a tunnel.
/// </remarks>
public static class MapView
{
    /// <summary>The character for ground.</summary>
    public const char Ground = '.';

    /// <summary>The character for water.</summary>
    public const char Water = '~';

    /// <summary>The character for a road on the ground.</summary>
    public const char Road = '#';

    /// <summary>The character for a road above the ground.</summary>
    public const char Bridge = '=';

    /// <summary>The character for a road below the ground.</summary>
    public const char Tunnel = ':';

    /// <summary>The character for a footpath on the ground (decision 0049).</summary>
    public const char Footpath = ',';

    /// <summary>The characters for a one-way road, pointing the way vehicles go: east, north, west and south.</summary>
    public const string OneWayArrows = "→↑←↓";

    /// <summary>What is added to the key while the map has one-way roads (decision 0067).</summary>
    public const string OneWayLegend = "   →↑←↓ one-way";

    // How far apart the arrows of a one-way road are, in characters.
    private const double ArrowSpacing = 8;

    /// <summary>The character for a road node.</summary>
    public const char Node = 'o';

    /// <summary>The character for a road node with traffic signals (decision 0031).</summary>
    public const char SignalNode = 'S';

    /// <summary>The character on a road coming into a signalled junction whose light is green.</summary>
    public const char GreenLight = 'g';

    /// <summary>The character on a road coming into a signalled junction whose light is red.</summary>
    public const char RedLight = 'x';

    /// <summary>How far from the node a light is drawn, in characters.</summary>
    private const double LightOffset = 1.5;

    /// <summary>The character for a crossing without lights, where vehicles stop for people (decision 0049).</summary>
    public const char ZebraCrossing = 'z';

    /// <summary>The character for a crossing whose walk light shows.</summary>
    public const char WalkCrossing = 'w';

    /// <summary>The character for a crossing whose walk light doesn't show.</summary>
    public const char WaitCrossing = 'd';

    /// <summary>The character for a level crossing whose barriers are up (decision 0065).</summary>
    public const char LevelCrossingOpen = 'X';

    /// <summary>The character for a level crossing that is shut.</summary>
    public const char LevelCrossingShut = '!';

    /// <summary>The character for a residential building.</summary>
    public const char Residential = 'R';

    /// <summary>The character for a commercial building.</summary>
    public const char Commercial = 'C';

    /// <summary>The character for an industrial building.</summary>
    public const char Industrial = 'I';

    /// <summary>The character for a person (decision 0019).</summary>
    public const char Person = 'p';

    /// <summary>The character for a vehicle (decision 0019).</summary>
    public const char Vehicle = 'v';

    /// <summary>The character for a vehicle that a vehicle ahead is holding back (decision 0029).</summary>
    public const char HeldUpVehicle = 'q';

    /// <summary>The character for a bus (decision 0050).</summary>
    public const char Bus = 'b';

    /// <summary>The character for a bus stop (decision 0050).</summary>
    public const char Stop = 'H';

    /// <summary>The character for a road with tram track in it.</summary>
    public const char TramStreet = '"';

    /// <summary>The character for a tramway, where only trams go.</summary>
    public const char Tramway = ';';

    /// <summary>The character for a tram.</summary>
    public const char Tram = 't';

    /// <summary>The character for a tram stop.</summary>
    public const char TramStop = 'h';

    /// <summary>The character for railway on the ground (decision 0051). On a bridge it is as any bridge.</summary>
    public const char Rail = '%';

    /// <summary>The character for a train, along the whole of its length.</summary>
    public const char Train = 'r';

    /// <summary>The character for the platform of a train station.</summary>
    public const char TrainStation = 'T';

    /// <summary>The character for railway below the ground.</summary>
    public const char RailTunnel = '-';

    /// <summary>The character for the platform of a metro station.</summary>
    public const char MetroStation = 'U';

    /// <summary>The character for anything off the map.</summary>
    public const char OffMap = ' ';

    /// <summary>The key to the characters, to print under the map. The buildings and the agents have keys of their own, <see cref="BuildingColours.Legend"/> and <see cref="AgentColours.Legend"/>.</summary>
    public const string Legend = ". ground   ~ water   # road   = bridge   : tunnel   o node";

    /// <summary>What is added to the key while the map has footpaths.</summary>
    public const string FootpathLegend = "   , footpath";

    /// <summary>What is added to the key while the map has tram track.</summary>
    public const string TramLegend = "   \" road with tram track   ; tramway";

    /// <summary>What is added to the key while the map has railway.</summary>
    public const string RailLegend = "   % railway";

    /// <summary>What is added to the key while railway runs underground.</summary>
    public const string RailTunnelLegend = "   - railway tunnel";

    /// <summary>What is added to the key while the map has level crossings.</summary>
    public const string LevelCrossingLegend = "   X level crossing   ! barriers down";

    /// <summary>What is added to the key while the map has traffic signals.</summary>
    public const string SignalLegend = "   S signals   g green   x red";

    /// <summary>What is added to the key while the map has crossings.</summary>
    public const string CrossingLegend = "   z zebra";

    /// <summary>What is added to the key while the map has crossings with walk lights.</summary>
    public const string WalkLightLegend = "   w walk   d don't walk";

    /// <summary>The key that replaces <see cref="Legend"/> while speed limits are shown.</summary>
    public const string SpeedLimitLegend =
        "Speed limits: a road's digit is its limit in tens of km/h (3 = 30), + over 90; # = : have none   o node";

    // Lowest to highest priority: what's drawn later only replaces what's drawn earlier if it ranks higher.
    private const int LandLayer = 0;
    private const int TunnelLayer = 1;
    private const int FootpathLayer = 2;
    private const int RoadLayer = 3;
    private const int BuildingLayer = 4;
    private const int BridgeLayer = 5;
    private const int RouteLayer = 6;
    private const int CrossingLayer = 7;
    private const int NodeLayer = 8;
    private const int LightLayer = 9;
    private const int NodeCrossingLayer = 10;
    private const int PersonLayer = 11;
    private const int StopLayer = 12; // Above people, so that those waiting don't hide it.
    private const int VehicleLayer = 13;
    private const int HeldUpLayer = 14;
    private const int WaitingLayer = 15;
    private const int BusLayer = 16;

    /// <summary>
    /// Draws the whole map, scaled to fit in at most <paramref name="maxColumns"/> by
    /// <paramref name="maxRows"/> characters, and trimmed to the map's size.
    /// </summary>
    /// <returns>The map's rows, from north to south, all the same length.</returns>
    public static IReadOnlyList<string> Draw(SimulationSnapshot snapshot, int maxColumns, int maxRows)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColumns, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);

        LandSnapshot land = snapshot.Land;
        MapViewport view = MapViewport.Fit(land, maxColumns, maxRows);
        int columns = Math.Clamp((int)Math.Ceiling(land.Width * land.CellSize / view.MetresPerColumn), 1, maxColumns);
        int rows = Math.Clamp((int)Math.Ceiling(land.Height * land.CellSize / view.MetresPerRow), 1, maxRows);
        return Draw(snapshot, view, columns, rows);
    }

    /// <summary>Draws the part of the map a viewport shows, in exactly <paramref name="columns"/> by <paramref name="rows"/> characters.</summary>
    /// <returns>The rows, from north to south. Anything off the map is blank.</returns>
    public static IReadOnlyList<string> Draw(
        SimulationSnapshot snapshot, MapViewport view, int columns, int rows, bool showSpeedLimits = false,
        bool showRoutes = false) =>
        Render(snapshot, view, columns, rows, showSpeedLimits, showRoutes).Rows;

    /// <summary>
    /// The character for a road with a speed limit while limits are shown (decision 0029): the limit in
    /// tens of km/h, rounded, from 1 to 9, or + for more.
    /// </summary>
    /// <param name="metresPerSecond">The limit, as the snapshot gives it.</param>
    public static char SpeedLimitSymbol(double metresPerSecond)
    {
        int tens = (int)Math.Round(metresPerSecond * 3.6 / 10, MidpointRounding.AwayFromZero);
        return tens > 9 ? '+' : (char)('0' + Math.Max(tens, 1));
    }

    /// <summary>
    /// Draws the part of the map a viewport shows, and also says what land is under each character
    /// and how high it is, so the map can be coloured by height.
    /// </summary>
    public static MapPicture Render(
        SimulationSnapshot snapshot, MapViewport view, int columns, int rows, bool showSpeedLimits = false,
        bool showRoutes = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);

        var canvas = new Canvas(snapshot.Land, view, columns, rows);
        canvas.DrawLand();
        foreach (RoadSegmentSnapshot segment in snapshot.Roads.Segments)
        {
            foreach (RoadStretchSnapshot stretch in segment.Stretches)
            {
                canvas.DrawStretch(
                    stretch, showSpeedLimits && segment.SpeedLimit is { } limit ? SpeedLimitSymbol(limit) : null,
                    segment.Kind, segment.HasTram);
            }
        }

        DrawOneWays(canvas, snapshot, view);
        foreach (BuildingSnapshot building in snapshot.Buildings)
        {
            canvas.DrawBuilding(building);
        }

        foreach (RoadNodeSnapshot node in snapshot.Roads.Nodes)
        {
            canvas.Plot(node.Position.X, node.Position.Y, node.Signals is null ? Node : SignalNode, NodeLayer);
        }

        DrawLights(canvas, snapshot, view);
        DrawCrossings(canvas, snapshot);
        foreach (LevelCrossingSnapshot crossing in snapshot.Roads.LevelCrossings)
        {
            canvas.Plot(
                crossing.Position.X, crossing.Position.Y,
                crossing.State == LevelCrossingStateSnapshot.Open ? LevelCrossingOpen : LevelCrossingShut, NodeLayer);
        }

        if (showRoutes)
        {
            DrawRoutes(canvas, snapshot);
        }

        DrawStops(canvas, snapshot, view);
        Dictionary<int, int> lineColours = snapshot.Transit.Lines.ToDictionary(line => line.Id, line => line.Colour);

        // Agents are on top of everything. Where a person and a vehicle share a character, the vehicle
        // shows, and a held-up vehicle shows over both; of two alike, the one with the higher ID.
        foreach (AgentSnapshot agent in snapshot.Agents)
        {
            int? tint = agent.Line is { } on && lineColours.TryGetValue(on, out int colour) ? colour : null;
            if (agent is { Kind: AgentSnapshotKind.Train, OnTrack: { } track })
            {
                DrawTrain(canvas, track, agent.Length, tint);
                continue;
            }

            (char symbol, int layer) = agent switch
            {
                { Kind: AgentSnapshotKind.Vehicle, IsBlocked: true } => (HeldUpVehicle, HeldUpLayer),
                { Kind: AgentSnapshotKind.Vehicle } => (Vehicle, VehicleLayer),
                { Kind: AgentSnapshotKind.Bus } => (Bus, BusLayer),
                { Kind: AgentSnapshotKind.Tram } => (Tram, BusLayer),
                _ => (Person, PersonLayer),
            };
            canvas.Plot(agent.Position.X, agent.Position.Y, symbol, layer, tint);
        }

        return canvas.Picture();
    }

    // Arrows along each one-way road: one halfway, and more where it is long enough. Those in tunnel are left out,
    // and they are drawn over the road, under whatever else is there.
    private static void DrawOneWays(Canvas canvas, SimulationSnapshot snapshot, MapViewport view)
    {
        foreach (RoadSegmentSnapshot segment in snapshot.Roads.Segments)
        {
            if (segment.Kind != RoadKindSnapshot.Road || (segment.LanesForward > 0 && segment.LanesBackward > 0))
            {
                continue;
            }

            foreach (RoadStretchSnapshot stretch in segment.Stretches.Where(s => s.Level != RoadLevelKind.Tunnel))
            {
                IReadOnlyList<Position> points = stretch.Points;

                // Lengths in characters, so that the arrows keep their distance at every scale.
                double Characters(int i) => Math.Sqrt(
                    Math.Pow((points[i].X - points[i - 1].X) / view.MetresPerColumn, 2)
                    + Math.Pow((points[i].Y - points[i - 1].Y) / view.MetresPerRow, 2));

                double length = 0;
                for (int i = 1; i < points.Count; i++)
                {
                    length += Characters(i);
                }

                int count = Math.Max(1, (int)(length / ArrowSpacing));
                double before = 0;
                for (int i = 1, next = 0; i < points.Count && next < count; i++)
                {
                    double piece = Characters(i);
                    for (; next < count && piece > 0 && length * (next + 0.5) / count <= before + piece; next++)
                    {
                        double share = ((length * (next + 0.5) / count) - before) / piece;
                        Position a = points[i - 1], b = points[i];
                        double way = segment.LanesForward > 0 ? 1 : -1;
                        double dx = (b.X - a.X) * way, dy = (b.Y - a.Y) * way;
                        char arrow = OneWayArrows[Math.Abs(dx) >= Math.Abs(dy) ? (dx >= 0 ? 0 : 2) : (dy >= 0 ? 1 : 3)];
                        canvas.Plot(
                            a.X + ((b.X - a.X) * share), a.Y + ((b.Y - a.Y) * share), arrow,
                            stretch.Level == RoadLevelKind.Bridge ? BridgeLayer : RoadLayer);
                    }

                    before += piece;
                }
            }
        }
    }

    // The part of its line that a train covers, from its back to its front.
    private static void DrawTrain(Canvas canvas, TrackLocationSnapshot track, double length, int? colour)
    {
        double from = track.Front - length, along = 0;
        for (int i = 1; i < track.Path.Count; i++)
        {
            Position a = track.Path[i - 1], b = track.Path[i];
            double x = b.X - a.X, y = b.Y - a.Y, z = b.Z - a.Z;
            double piece = Math.Sqrt((x * x) + (y * y) + (z * z));
            double start = Math.Max(from, along), end = Math.Min(track.Front, along + piece);
            if (piece > 0 && end > start)
            {
                Position At(double distance)
                {
                    double share = (distance - along) / piece;
                    return new Position(Lerp(a.X, b.X, share), Lerp(a.Y, b.Y, share), Lerp(a.Z, b.Z, share));
                }

                canvas.DrawLine(At(start), At(end), Train, BusLayer, colour);
            }

            along += piece;
        }
    }

    // Each line's way along the roads, in its digit. Where lines share a road the last one shows.
    private static void DrawRoutes(Canvas canvas, SimulationSnapshot snapshot)
    {
        Dictionary<int, RoadSegmentSnapshot> segments = snapshot.Roads.Segments.ToDictionary(segment => segment.Id);
        for (int i = 0; i < snapshot.Transit.Lines.Count; i++)
        {
            LineSnapshot line = snapshot.Transit.Lines[i];
            foreach (int id in line.Routes.SelectMany(route => route).Distinct())
            {
                if (segments.TryGetValue(id, out RoadSegmentSnapshot? segment))
                {
                    for (int k = 1; k < segment.Points.Count; k++)
                    {
                        canvas.DrawLine(
                            segment.Points[k - 1], segment.Points[k], TransitKey.RouteSymbol(i), RouteLayer, line.Colour);
                    }
                }
            }
        }
    }

    // Stops, each in the colour of the line that calls there, or plain where none or several do.
    private static void DrawStops(Canvas canvas, SimulationSnapshot snapshot, MapViewport view)
    {
        foreach (StopSnapshot stop in snapshot.Transit.Stops)
        {
            int[] colours =
            [
                .. snapshot.Transit.Lines.Where(line => line.Stops.Any(pattern => pattern.Contains(stop.Id)))
                    .Select(line => line.Colour),
            ];
            char symbol = stop.Mode switch
            {
                TransitModeSnapshot.Tram => TramStop,
                TransitModeSnapshot.Train => TrainStation,
                TransitModeSnapshot.Metro => MetroStation,
                _ => Stop,
            };
            canvas.Plot(stop.Position.X, stop.Position.Y, symbol, StopLayer, colours is [var only] ? only : null);

            // How many wait there, after the stop: + for more than nine.
            if (stop.Waiting > 0)
            {
                canvas.Plot(
                    stop.Position.X + view.MetresPerColumn, stop.Position.Y,
                    stop.Waiting > 9 ? '+' : (char)('0' + stop.Waiting), WaitingLayer);
            }
        }
    }

    /// <summary>Puts each light on its road, a little way out from its node.</summary>
    private static void DrawLights(Canvas canvas, SimulationSnapshot snapshot, MapViewport view)
    {
        if (snapshot.Roads.Nodes.All(node => node.Signals is null))
        {
            return;
        }

        Dictionary<int, RoadSegmentSnapshot> segments = snapshot.Roads.Segments.ToDictionary(segment => segment.Id);
        foreach (SignalArmSnapshot light in snapshot.Roads.Nodes.SelectMany(node => node.Signals ?? []))
        {
            if (!segments.TryGetValue(light.Segment, out RoadSegmentSnapshot? segment) || segment.Points.Count < 2)
            {
                continue;
            }

            IReadOnlyList<Position> points = segment.Points;
            int from = light.AtStart ? 0 : points.Count - 1;
            int step = light.AtStart ? 1 : -1;

            // Walk out along the road until it is far enough from the node on the screen.
            for (int i = from + step; i >= 0 && i < points.Count; i += step)
            {
                Position a = points[i - step], b = points[i];
                double columns = (b.X - points[from].X) / view.MetresPerColumn;
                double rows = (b.Y - points[from].Y) / view.MetresPerRow;
                double far = Math.Sqrt((columns * columns) + (rows * rows));
                if (far < LightOffset && i + step >= 0 && i + step < points.Count)
                {
                    continue;
                }

                double pieceColumns = (b.X - a.X) / view.MetresPerColumn, pieceRows = (b.Y - a.Y) / view.MetresPerRow;
                double piece = Math.Sqrt((pieceColumns * pieceColumns) + (pieceRows * pieceRows));
                double back = piece > 0 ? Math.Clamp((far - LightOffset) / piece, 0, 1) : 0;
                canvas.Plot(Lerp(b.X, a.X, back), Lerp(b.Y, a.Y, back), light.IsGreen ? GreenLight : RedLight, LightLayer);
                break;
            }
        }
    }

    /// <summary>Puts each crossing where it lies along its road.</summary>
    private static void DrawCrossings(Canvas canvas, SimulationSnapshot snapshot)
    {
        if (snapshot.Roads.Nodes.All(node => node.Crossings is null))
        {
            return;
        }

        Dictionary<int, RoadSegmentSnapshot> segments = snapshot.Roads.Segments.ToDictionary(segment => segment.Id);
        foreach (CrossingSnapshot crossing in snapshot.Roads.Nodes.SelectMany(node => node.Crossings ?? []))
        {
            if (!segments.TryGetValue(crossing.Segment, out RoadSegmentSnapshot? segment) || segment.Points.Count < 2)
            {
                continue;
            }

            Position at = Along(segment.Points, crossing.AtStart, crossing.Distance);
            char symbol = crossing.Kind == CrossingKindSnapshot.Zebra ? ZebraCrossing
                : crossing.Walk ? WalkCrossing : WaitCrossing;

            // One at the node itself takes its place; another gives way to the node where the two share a character.
            canvas.Plot(at.X, at.Y, symbol, crossing.Distance > 0 ? CrossingLayer : NodeCrossingLayer);
        }
    }

    // The point some way in plan along a road from one of its ends.
    private static Position Along(IReadOnlyList<Position> points, bool fromStart, double distance)
    {
        Position At(int i) => points[fromStart ? i : points.Count - 1 - i];
        for (int i = 1; i < points.Count; i++)
        {
            Position a = At(i - 1), b = At(i);
            double length = Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
            if (distance <= length && length > 0)
            {
                return new Position(Lerp(a.X, b.X, distance / length), Lerp(a.Y, b.Y, distance / length), a.Z);
            }

            distance -= length;
        }

        return At(points.Count - 1);
    }

    /// <summary>The ground elevation under a position, interpolated bilinearly between the corners of its cell (decision 0009).</summary>
    /// <returns>The elevation, or null if the position is off the map.</returns>
    public static double? GroundElevation(LandSnapshot land, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(land);

        double u = x / land.CellSize;
        double v = y / land.CellSize;
        if (!(u >= 0 && u <= land.Width && v >= 0 && v <= land.Height))
        {
            return null;
        }

        int i = Math.Min((int)u, land.Width - 1);
        int j = Math.Min((int)v, land.Height - 1);
        double fx = u - i;
        double fy = v - j;
        double Corner(int ci, int cj) => land.CornerElevations[(cj * (land.Width + 1)) + ci];

        double south = Lerp(Corner(i, j), Corner(i + 1, j), fx);
        double north = Lerp(Corner(i, j + 1), Corner(i + 1, j + 1), fx);
        return Lerp(south, north, fy);
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    private sealed class Canvas
    {
        private readonly LandSnapshot _land;
        private readonly MapViewport _view;
        private readonly double _mapWidth;
        private readonly double _mapHeight;
        private readonly int _columns;
        private readonly int _rows;
        private readonly char[,] _chars;
        private readonly int[,] _layers;
        private readonly LandKind?[,] _landUnder;
        private readonly double[,] _elevations;
        private readonly int?[,] _lines;

        public Canvas(LandSnapshot land, MapViewport view, int columns, int rows)
        {
            _land = land;
            _view = view;
            _mapWidth = land.Width * land.CellSize;
            _mapHeight = land.Height * land.CellSize;
            _columns = columns;
            _rows = rows;
            _chars = new char[rows, columns];
            _layers = new int[rows, columns];
            _landUnder = new LandKind?[rows, columns];
            _elevations = new double[rows, columns];
            _lines = new int?[rows, columns];
        }

        public void DrawLand()
        {
            for (int row = 0; row < _rows; row++)
            {
                for (int column = 0; column < _columns; column++)
                {
                    // Sample the middle of the character. Row 0 is the north edge.
                    double x = _view.West + ((column + 0.5) * _view.MetresPerColumn);
                    double y = _view.North - ((row + 0.5) * _view.MetresPerRow);
                    _layers[row, column] = LandLayer;
                    if (!(x >= 0 && x <= _mapWidth && y >= 0 && y <= _mapHeight))
                    {
                        _chars[row, column] = OffMap;
                        continue;
                    }

                    int cellX = Math.Clamp((int)(x / _land.CellSize), 0, _land.Width - 1);
                    int cellY = Math.Clamp((int)(y / _land.CellSize), 0, _land.Height - 1);
                    LandKind kind = _land.Cells[(cellY * _land.Width) + cellX];
                    _chars[row, column] = kind == LandKind.Water ? Water : Ground;
                    _landUnder[row, column] = kind;
                    _elevations[row, column] = GroundElevation(_land, x, y) ?? 0;
                }
            }
        }

        public void DrawStretch(RoadStretchSnapshot stretch, char? speedLimit, RoadKindSnapshot kind, bool track)
        {
            (char symbol, int layer) = stretch.Level switch
            {
                RoadLevelKind.Bridge => (Bridge, BridgeLayer),
                RoadLevelKind.Tunnel => (kind == RoadKindSnapshot.Rail ? RailTunnel : Tunnel, TunnelLayer),
                _ => kind switch
                {
                    RoadKindSnapshot.Footpath => (Footpath, FootpathLayer),
                    RoadKindSnapshot.Tramway => (Tramway, RoadLayer),
                    RoadKindSnapshot.Rail => (Rail, RoadLayer),
                    _ => (track ? TramStreet : Road, RoadLayer),
                },
            };

            for (int i = 1; i < stretch.Points.Count; i++)
            {
                DrawLine(stretch.Points[i - 1], stretch.Points[i], speedLimit ?? symbol, layer);
            }
        }

        /// <summary>
        /// Draws a building on every character whose middle is on its cell. Where the cell is smaller
        /// than a character, it gets the character that holds the cell's middle.
        /// </summary>
        public void DrawBuilding(BuildingSnapshot building)
        {
            char symbol = building.Kind switch
            {
                BuildingKind.Residential => Residential,
                BuildingKind.Commercial => Commercial,
                _ => Industrial,
            };

            double west = building.X * _land.CellSize, south = building.Y * _land.CellSize;
            (int firstColumn, int lastColumn) = Span(west - _view.West, _land.CellSize, _view.MetresPerColumn, _columns);
            (int firstRow, int lastRow) = Span(_view.North - (south + _land.CellSize), _land.CellSize, _view.MetresPerRow, _rows);
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int column = firstColumn; column <= lastColumn; column++)
                {
                    SetCharacter(row, column, symbol, BuildingLayer);
                }
            }
        }

        /// <summary>
        /// The characters along one axis whose middles are within a length that starts at an offset
        /// from the view's edge: from first to last, with last below first if there are none in view.
        /// </summary>
        private static (int First, int Last) Span(double offset, double length, double step, int count)
        {
            // Character c has its middle at (c + 0.5) × step, and the length is half open, so
            // neighbouring buildings never share a character.
            double first = Math.Ceiling((offset / step) - 0.5);
            double last = Math.Ceiling(((offset + length) / step) - 0.5) - 1;
            if (first > last)
            {
                first = last = Math.Floor((offset + (length / 2)) / step); // Smaller than a character.
            }

            first = Math.Max(first, 0);
            last = Math.Min(last, count - 1);
            return first > last ? (1, 0) : ((int)first, (int)last);
        }

        /// <summary>
        /// Draws a straight piece of road, one step per character it crosses. Only the part that is in
        /// view and on the map is walked, so a long road costs no more than a screen's width.
        /// </summary>
        public void DrawLine(Position from, Position to, char symbol, int layer, int? line = null)
        {
            double first = 0, last = 1;
            double west = Math.Max(0, _view.West);
            double east = Math.Min(_mapWidth, _view.West + (_columns * _view.MetresPerColumn));
            double south = Math.Max(0, _view.North - (_rows * _view.MetresPerRow));
            double north = Math.Min(_mapHeight, _view.North);
            if (!Clip(from.X, to.X - from.X, west, east, ref first, ref last)
                || !Clip(from.Y, to.Y - from.Y, south, north, ref first, ref last))
            {
                return;
            }

            double columnsAcross = Math.Abs(to.X - from.X) * (last - first) / _view.MetresPerColumn;
            double rowsAcross = Math.Abs(to.Y - from.Y) * (last - first) / _view.MetresPerRow;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(columnsAcross, rowsAcross) * 2));
            for (int step = 0; step <= steps; step++)
            {
                double t = first + ((last - first) * step / steps);

                // Rounding must not put a point clipped to the map's edge just off it.
                Plot(
                    Math.Clamp(Lerp(from.X, to.X, t), west, east),
                    Math.Clamp(Lerp(from.Y, to.Y, t), south, north),
                    symbol,
                    layer,
                    line);
            }
        }

        /// <summary>Narrows a range of t to where <c>from + t × change</c> is between two bounds.</summary>
        private static bool Clip(double from, double change, double min, double max, ref double first, ref double last)
        {
            if (min > max)
            {
                return false;
            }

            if (change == 0)
            {
                return from >= min && from <= max;
            }

            double one = (min - from) / change, other = (max - from) / change;
            first = Math.Max(first, Math.Min(one, other));
            last = Math.Min(last, Math.Max(one, other));
            return first <= last;
        }

        public void Plot(double x, double y, char symbol, int layer, int? line = null)
        {
            if (!(x >= 0 && x <= _mapWidth && y >= 0 && y <= _mapHeight))
            {
                return; // Off the map.
            }

            // Points exactly on the map's east or south edge belong to the column or row inside the map.
            int column = (int)Math.Floor((x - _view.West) / _view.MetresPerColumn);
            if (x == _mapWidth && column > 0 && _view.West + (column * _view.MetresPerColumn) >= _mapWidth)
            {
                column--;
            }

            int row = (int)Math.Floor((_view.North - y) / _view.MetresPerRow);
            if (y == 0 && row > 0 && _view.North - (row * _view.MetresPerRow) <= 0)
            {
                row--;
            }

            SetCharacter(row, column, symbol, layer, line);
        }

        private void SetCharacter(int row, int column, char symbol, int layer, int? line = null)
        {
            if (column < 0 || column >= _columns || row < 0 || row >= _rows || layer < _layers[row, column])
            {
                return; // Out of view, or under something already drawn.
            }

            _chars[row, column] = symbol;
            _layers[row, column] = layer;
            _lines[row, column] = line;
        }

        public MapPicture Picture() => new(Rows(), _landUnder, _elevations) { Lines = _lines };

        private string[] Rows()
        {
            var rows = new string[_rows];
            for (int row = 0; row < _rows; row++)
            {
                var line = new char[_columns];
                for (int column = 0; column < _columns; column++)
                {
                    line[column] = _chars[row, column];
                }

                rows[row] = new string(line);
            }

            return rows;
        }
    }
}

/// <summary>A drawn map, with what's under each character so it can be coloured.</summary>
/// <param name="Rows">The characters, row by row from north to south.</param>
/// <param name="LandUnder">The land under each character, by [row, column], or null where it's off the map.</param>
/// <param name="Elevations">The ground elevation in the middle of each character, by [row, column], in metres.</param>
public sealed record MapPicture(IReadOnlyList<string> Rows, LandKind?[,] LandUnder, double[,] Elevations)
{
    /// <summary>By [row, column], the colour of the bus line a character belongs to, or null (decision 0050).</summary>
    public int?[,]? Lines { get; init; }

    /// <summary>By [row, column], colours of their own for characters of a close-up view (decision 0068), or null.</summary>
    public (int Background, int Foreground)?[,]? Colours { get; init; }
}
