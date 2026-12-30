using System.Globalization;
using Simulacity.Contracts;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.Console;

/// <summary>
/// Draws the map from close by (decision 0068): roads as wide as they are with their pavements and markings,
/// vehicles in their lanes and as long as they are, and buildings filling their cells. Further out,
/// <see cref="MapView"/> draws one character per thing. Like it, this only draws what a snapshot says.
/// </summary>
public static class DetailView
{
    /// <summary>The coarsest scale drawn close up, in metres per row.</summary>
    public const double StreetScale = 3;

    /// <summary>From this scale lanes, turn arrows and stop lines are drawn too.</summary>
    public const double LaneScale = 1.5;

    /// <summary>The character for a pavement.</summary>
    public const char Pavement = '░';

    /// <summary>What is printed under a close-up map instead of <see cref="MapView.Legend"/>.</summary>
    public const string Legend =
        "░ pavement  │ middle  ╎ lanes  ←↑→ turns  ┃ stop line  g/x light  ▌▀ zebra  w/d walk  ┿ rails  ═║ tram track";

    // How wide vehicles are, in metres, as the 3D renderer draws them.
    private const double CarWidth = AgentModels.VehicleWidth;
    private const double BusWidth = 2.4;
    private const double TramWidth = 2.65;
    private const double TrainWidth = 2.9;

    // The lengths of a line's vehicle from a sender that doesn't say.
    private const double UnsaidLength = 12;

    private const double BuildingInset = 0.5;

    private static readonly (int, int) Asphalt = (239, 252);
    private static readonly (int, int) Middle = (239, 220);
    private static readonly (int, int) Kerb = (246, 250);
    private static readonly (int, int) Parapet = (239, 255);
    private static readonly (int, int) Ballast = (95, 252);
    private static readonly (int, int) Path = (180, 94);
    private static readonly (int, int) Paint = (239, 255);
    private static readonly (int, int) Red = (160, 15);
    private static readonly (int, int) Green = (34, 16);
    private static readonly (int, int) Sign = (255, 160);
    private static readonly (int, int) Label = (16, 255);

    /// <summary>Whether a view is close enough to be drawn this way.</summary>
    public static bool Applies(MapViewport view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.MetresPerRow <= StreetScale;
    }

    /// <summary>Draws the part of the map a close viewport shows.</summary>
    public static MapPicture Render(
        SimulationSnapshot snapshot, DetailScene scene, MapViewport view, int columns, int rows,
        bool showSpeedLimits = false, bool showRoutes = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(view);

        var canvas = new DetailCanvas(snapshot.Land, view, columns, rows);
        bool lanes = view.MetresPerRow <= LaneScale;

        // A segment's width, or so, beyond its middle line.
        RoadSegmentSnapshot[] seen =
        [
            .. snapshot.Roads.Segments.Where(segment => scene.Bounds.TryGetValue(segment.Id, out PlanRect box)
                && canvas.Sees(box, 10 + (RoadDimensions.LaneWidth * Math.Max(segment.LanesForward, segment.LanesBackward)))),
        ];
        RoadJunction[] junctions =
        [
            .. scene.Layout.Junctions.Where((_, i) => canvas.Sees(scene.JunctionBounds[i], 10)),
        ];

        DrawTunnels(canvas, scene, seen);
        DrawFootpaths(canvas, scene, seen, RoadLevelKind.Ground);
        DrawRoads(canvas, snapshot, scene, seen, junctions, RoadLevelKind.Ground, lanes);
        DrawRoads(canvas, snapshot, scene, seen, junctions, RoadLevelKind.Bridge, lanes);
        DrawFootpaths(canvas, scene, seen, RoadLevelKind.Bridge);
        DrawBuildings(canvas, snapshot);
        DrawLevelCrossings(canvas, snapshot, scene);
        if (showRoutes)
        {
            DrawRoutes(canvas, snapshot, scene);
        }

        if (showSpeedLimits)
        {
            DrawLimits(canvas, scene, seen);
        }

        DrawStations(canvas, snapshot);
        DrawAgents(canvas, snapshot, scene);
        DrawStops(canvas, snapshot);
        return canvas.Picture();
    }

    /// <summary>The arrow for a direction: a heading in radians anticlockwise from east, to the nearest eighth.</summary>
    public static char Arrow(double heading) => "→↗↑↖←↙↓↘"[Eighth(heading)];

    private static int Eighth(double heading) => (((int)Math.Round(heading / (Math.PI / 4))) % 8 + 8) % 8;

    // The characters for lines that run a way: east-west, rising, north-south or falling.
    private static char Running(double heading, string symbols) => symbols[Eighth(heading) % 4];

    private static char Solid(double heading) => Running(heading, "─╱│╲");

    private static char Dashed(double heading) => Running(heading, "╌╱╎╲");

    private static char Bar(double heading) => Running(heading, "━╱┃╲");

    private static char TramTrack(double heading) => Running(heading, "═╱║╲");

    private static char Track(double heading) => Running(heading, "┿╱╂╲");

    private static char Rails(double heading) => Running(heading, "═╱║╲");

    private static void DrawTunnels(DetailCanvas canvas, DetailScene scene, RoadSegmentSnapshot[] seen)
    {
        foreach (RoadSegmentSnapshot segment in seen)
        {
            foreach (RoadStretchSnapshot stretch in segment.Stretches)
            {
                if (stretch.Level != RoadLevelKind.Tunnel)
                {
                    continue;
                }

                bool path = segment.Kind == RoadKindSnapshot.Footpath;
                double right = path ? 1 : RoadDimensions.HalfWidthFor(segment.LanesForward);
                double left = path ? 1 : RoadDimensions.HalfWidthFor(segment.LanesBackward);
                canvas.Stroke(stretch.Points, right, _ => MapView.Tunnel, null);
                canvas.Stroke(stretch.Points, -left, _ => MapView.Tunnel, null);
                if (segment.Kind == RoadKindSnapshot.Rail)
                {
                    canvas.Stroke(stretch.Points, RoadDimensions.LaneCentre(0), _ => MapView.RailTunnel, null);
                    canvas.Stroke(stretch.Points, -RoadDimensions.LaneCentre(0), _ => MapView.RailTunnel, null);
                }
            }
        }
    }

    private static void DrawFootpaths(DetailCanvas canvas, DetailScene scene, RoadSegmentSnapshot[] seen, RoadLevelKind level)
    {
        // Never thinner than a row, or it would break up.
        double half = Math.Max(RoadDimensions.PavementWidth, canvas.MetresPerRow) / 2;
        foreach (RoadSegmentSnapshot segment in seen.Where(s => s.Kind == RoadKindSnapshot.Footpath))
        {
            foreach ((RoadLevelKind at, double from, double to) in scene.Layout.Spans(segment))
            {
                if (at == level)
                {
                    canvas.Band(scene.Layout.Paths[segment.Id].Slice(from, to), -half, half, MapView.Footpath, Path);
                }
            }
        }
    }

    private static void DrawBuildings(DetailCanvas canvas, SimulationSnapshot snapshot)
    {
        double size = snapshot.Land.CellSize;
        foreach (BuildingSnapshot building in snapshot.Buildings)
        {
            // A little inside its cell, so that neighbours stay apart.
            double inset = Math.Min(BuildingInset, size / 10);
            var cell = new PlanRect(
                (building.X * size) + inset, (building.Y * size) + inset,
                ((building.X + 1) * size) - inset, ((building.Y + 1) * size) - inset);
            if (!canvas.Sees(cell, 0))
            {
                continue;
            }

            char mark = building.Kind switch
            {
                BuildingKind.Residential => MapView.Residential,
                BuildingKind.Commercial => MapView.Commercial,
                _ => MapView.Industrial,
            };
            canvas.Fill(cell, mark, BuildingColours.Of(mark));
        }
    }

    // All that lies at one level: pavements first, then the asphalt over them, then what is painted on it.
    private static void DrawRoads(
        DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene, RoadSegmentSnapshot[] seen,
        RoadJunction[] junctions, RoadLevelKind level, bool lanes)
    {
        RoadLayout layout = scene.Layout;
        double pavement = Math.Max(RoadDimensions.KerbWidth + RoadDimensions.PavementWidth, canvas.MetresPerRow);
        RoadSegmentSnapshot[] roads = [.. seen.Where(s => s.Kind != RoadKindSnapshot.Footpath)];

        foreach (RoadSegmentSnapshot segment in roads)
        {
            foreach (RoadStretchSnapshot stretch in segment.Stretches.Where(s => s.Level == level))
            {
                double right = RoadDimensions.HalfWidthFor(segment.LanesForward);
                double left = RoadDimensions.HalfWidthFor(segment.LanesBackward);
                if (segment.Pavements.HasFlag(PavementsSnapshot.Right))
                {
                    canvas.Band(stretch.Points, right, right + pavement, Pavement, Kerb);
                    right += pavement;
                }

                if (segment.Pavements.HasFlag(PavementsSnapshot.Left))
                {
                    canvas.Band(stretch.Points, -left - pavement, -left, Pavement, Kerb);
                    left += pavement;
                }

                if (level == RoadLevelKind.Bridge)
                {
                    canvas.Stroke(stretch.Points, right + (canvas.MetresPerColumn / 2), Rails, Parapet);
                    canvas.Stroke(stretch.Points, -left - (canvas.MetresPerColumn / 2), Rails, Parapet);
                }
            }
        }

        // Pavements round the corners of junctions. The asphalt then covers their inner half.
        RoadJunction[] here = [.. junctions.Where(j => j.Level == level)];
        foreach (RoadJunction junction in here)
        {
            for (int i = 0; i < junction.Edges.Count; i++)
            {
                if (junction.Arms[i].PavementLeft || junction.Arms[(i + 1) % junction.Arms.Count].PavementRight)
                {
                    canvas.Band(junction.Edges[i], -pavement, pavement, Pavement, Kerb);
                }
            }
        }

        foreach (RoadJunction junction in here)
        {
            canvas.Polygon(junction.Boundary, ' ', Asphalt);
        }

        foreach (RoadSegmentSnapshot segment in roads)
        {
            foreach ((RoadLevelKind at, double from, double to) in layout.Spans(segment))
            {
                if (at == level)
                {
                    canvas.Band(
                        layout.Paths[segment.Id].Slice(from, to),
                        -RoadDimensions.HalfWidthFor(segment.LanesBackward), RoadDimensions.HalfWidthFor(segment.LanesForward),
                        ' ', segment.Kind is RoadKindSnapshot.Rail or RoadKindSnapshot.Tramway ? Ballast : Asphalt);
                }
            }
        }

        foreach (RoadSegmentSnapshot segment in roads)
        {
            foreach ((RoadLevelKind at, double from, double to) in layout.Spans(segment))
            {
                if (at == level)
                {
                    Markings(canvas, segment, layout.Paths[segment.Id].Slice(from, to), lanes);
                }
            }
        }

        // Stop lines and lights go over the crossings.
        DrawCrossings(canvas, snapshot, scene, level);
        DrawApproaches(canvas, snapshot, scene, here, lanes);
    }

    private static void Markings(DetailCanvas canvas, RoadSegmentSnapshot segment, IReadOnlyList<Position> way, bool lanes)
    {
        double track = RoadDimensions.LaneCentre(0);
        if (segment.Kind is RoadKindSnapshot.Rail or RoadKindSnapshot.Tramway)
        {
            canvas.Stroke(way, track, Track, Ballast);
            canvas.Stroke(way, -track, Track, Ballast);
            return;
        }

        if (segment.LanesForward > 0 && segment.LanesBackward > 0)
        {
            canvas.Stroke(way, 0, Solid, Middle);
        }
        else if (segment.Kind == RoadKindSnapshot.Road)
        {
            OneWayArrows(canvas, segment, way);
        }

        if (lanes)
        {
            for (int lane = 1; lane < segment.LanesForward; lane++)
            {
                canvas.Stroke(way, lane * RoadDimensions.LaneWidth, Dashed, Paint, 2.5, 2.5);
            }

            for (int lane = 1; lane < segment.LanesBackward; lane++)
            {
                canvas.Stroke(way, -lane * RoadDimensions.LaneWidth, Dashed, Paint, 2.5, 2.5);
            }
        }

        if (segment.HasTram)
        {
            canvas.Stroke(way, track, TramTrack, Asphalt);
            canvas.Stroke(way, -track, TramTrack, Asphalt);
        }
    }

    // An arrow every 15 m or so down the middle of each lane of a one-way road, pointing the way vehicles go.
    private static void OneWayArrows(DetailCanvas canvas, RoadSegmentSnapshot segment, IReadOnlyList<Position> way)
    {
        const double spacing = 15;
        bool forward = segment.LanesForward > 0;
        int count = forward ? segment.LanesForward : segment.LanesBackward;
        for (int i = 1; i < way.Count; i++)
        {
            Position a = way[i - 1], b = way[i];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            int arrows = (int)Math.Round(length / spacing);
            if (arrows == 0)
            {
                continue;
            }

            double go = forward ? 1 : -1;
            char arrow = MapView.OneWayArrows[Math.Abs(dx) >= Math.Abs(dy) ? (dx * go >= 0 ? 0 : 2) : (dy * go >= 0 ? 1 : 3)];
            for (int n = 0; n < arrows; n++)
            {
                double share = (n + 0.5) / arrows;
                for (int lane = 0; lane < count; lane++)
                {
                    // To the right of the way the points run for forward lanes, to the left for backward ones.
                    double off = go * RoadDimensions.LaneCentre(lane);
                    canvas.Plot(
                        a.X + (dx * share) + (dy / length * off), a.Y + (dy * share) - (dx / length * off), arrow, Paint);
                }
            }
        }
    }

    // The stop line of each lane into a junction, with its light, and the turn arrows before it.
    private static void DrawApproaches(
        DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene, RoadJunction[] junctions, bool lanes)
    {
        var lights = new Dictionary<(int, bool), SignalArmSnapshot>();
        foreach (SignalArmSnapshot light in snapshot.Roads.Nodes.SelectMany(node => node.Signals ?? []))
        {
            lights[(light.Segment, light.AtStart)] = light;
        }

        foreach (RoadJunction junction in junctions)
        {
            foreach (RoadArm arm in junction.Arms)
            {
                lights.TryGetValue((arm.Segment, arm.AtStart), out SignalArmSnapshot? light);
                if (!scene.Segments.TryGetValue(arm.Segment, out RoadSegmentSnapshot? segment)
                    || segment.Kind != RoadKindSnapshot.Road || (light is null && junction.Arms.Count < 3))
                {
                    continue;
                }

                double stop = Math.Min(arm.StopLineAt, arm.Outward.Length);
                PathSample at = arm.Outward.At(stop);
                IReadOnlyList<TurnArrowsSnapshot> arrows = arm.AtStart ? segment.ArrowsBackward : segment.ArrowsForward;
                int count = arm.AtStart ? segment.LanesBackward : segment.LanesForward;
                double travel = at.Heading + Math.PI;
                for (int lane = 0; lane < count; lane++)
                {
                    // Left of the way out is right of the traffic coming in.
                    Position Across(PathSample sample, double aside) => new(
                        sample.Position.X - (Math.Sin(sample.Heading) * aside),
                        sample.Position.Y + (Math.Cos(sample.Heading) * aside),
                        sample.Position.Z);

                    (int, int)? colours = light is null ? Paint : RoadFurniture.IsGreen(light, lane) ? Green : Red;
                    if (lanes || light is not null)
                    {
                        canvas.Stroke(
                            [Across(at, (lane * RoadDimensions.LaneWidth) + 0.3), Across(at, ((lane + 1) * RoadDimensions.LaneWidth) - 0.1)],
                            0, Bar, colours);
                    }

                    Position middle = Across(at, RoadDimensions.LaneCentre(lane));
                    if (light is not null)
                    {
                        canvas.Plot(
                            middle.X, middle.Y,
                            RoadFurniture.IsGreen(light, lane) ? MapView.GreenLight : MapView.RedLight, colours);
                    }

                    if (lanes && junction.Arms.Count >= 3 && lane < arrows.Count)
                    {
                        DrawTurnArrows(canvas, arm, stop, lane, arrows[lane], travel);
                    }
                }
            }
        }
    }

    // One arrow for each way the lane may be left, pointing the way it goes on the map, one behind another.
    private static void DrawTurnArrows(
        DetailCanvas canvas, RoadArm arm, double stop, int lane, TurnArrowsSnapshot arrows, double travel)
    {
        // Far enough apart to fall on different characters, with one between them along a row.
        double apart = Math.Abs(Math.Cos(travel)) > Math.Abs(Math.Sin(travel))
            ? 2 * canvas.MetresPerColumn
            : canvas.MetresPerRow;
        double from = stop + Math.Max(2, apart);
        foreach ((TurnArrowsSnapshot way, double turn) in (ReadOnlySpan<(TurnArrowsSnapshot, double)>)
            [(TurnArrowsSnapshot.Right, -Math.PI / 2), (TurnArrowsSnapshot.Through, 0), (TurnArrowsSnapshot.Left, Math.PI / 2)])
        {
            if ((arrows & way) == 0 || from > arm.Outward.Length)
            {
                continue;
            }

            PathSample at = arm.Outward.At(from);
            double aside = RoadDimensions.LaneCentre(lane);
            canvas.Plot(
                at.Position.X - (Math.Sin(at.Heading) * aside), at.Position.Y + (Math.Cos(at.Heading) * aside),
                Arrow(travel + turn), Paint);
            from += apart;
        }
    }

    private static void DrawCrossings(
        DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene, RoadLevelKind level)
    {
        var states = new Dictionary<(int, bool), CrossingSnapshot>();
        foreach (CrossingSnapshot crossing in snapshot.Roads.Nodes.SelectMany(node => node.Crossings ?? []))
        {
            states[(crossing.Segment, crossing.AtStart)] = crossing;
        }

        var bridges = scene.Layout.Junctions.Where(j => j.Level == RoadLevelKind.Bridge)
            .SelectMany(j => j.Arms).Select(a => (a.Segment, a.AtStart)).ToHashSet();
        foreach (CrossingPlacement crossing in CrossingMarks.Place(scene.Layout, snapshot.Roads))
        {
            Position centre = crossing.Centre;
            bool bridge = bridges.Contains((crossing.Segment, crossing.AtStart));
            if (bridge != (level == RoadLevelKind.Bridge) || !canvas.Sees(new PlanRect(centre.X, centre.Y, centre.X, centre.Y), 30))
            {
                continue;
            }

            double x = Math.Cos(crossing.Heading), y = Math.Sin(crossing.Heading);
            Position At(double along, double left) =>
                new(centre.X + (x * along) - (y * left), centre.Y + (y * along) + (x * left), centre.Z);

            if (crossing.Kind == CrossingKindSnapshot.Zebra)
            {
                // Stripes along the road: each character is half painted, the way the road runs.
                char stripes = Eighth(crossing.Heading) % 4 == 2 ? '▌' : '▀';
                double half = Math.Max(CrossingMarks.HalfDepth, canvas.MetresPerColumn);
                canvas.Band([At(-half, 0), At(half, 0)], -crossing.LeftWidth, crossing.RightWidth, stripes, Paint);
                continue;
            }

            foreach (double edge in (ReadOnlySpan<double>)[-CrossingMarks.HalfDepth, CrossingMarks.HalfDepth])
            {
                canvas.Stroke(
                    [At(edge, -crossing.RightWidth), At(edge, crossing.LeftWidth)], 0,
                    heading => Running(heading, "┄╱┆╲"), Paint);
            }

            bool walk = states.GetValueOrDefault((crossing.Segment, crossing.AtStart))?.Walk ?? false;
            foreach (double side in (ReadOnlySpan<double>)[crossing.LeftWidth + 0.8, -crossing.RightWidth - 0.8])
            {
                Position post = At(0, side);
                canvas.Plot(post.X, post.Y, walk ? MapView.WalkCrossing : MapView.WaitCrossing, walk ? Green : Red);
            }
        }
    }

    // The road or path carries on over the track, with barriers either side.
    private static void DrawLevelCrossings(DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene)
    {
        foreach (LevelCrossingSnapshot crossing in snapshot.Roads.LevelCrossings)
        {
            double x = Math.Cos(crossing.RoadHeading), y = Math.Sin(crossing.RoadHeading);
            bool open = crossing.State == LevelCrossingStateSnapshot.Open;
            bool path = scene.Segments.TryGetValue(crossing.Road, out RoadSegmentSnapshot? road)
                && road.Kind == RoadKindSnapshot.Footpath;
            bool tramway = road?.Kind == RoadKindSnapshot.Tramway;
            double deck = RoadDimensions.HalfWidthFor(1) + 1;
            Position Along(double along) =>
                new(crossing.Position.X + (x * along), crossing.Position.Y + (y * along), crossing.Position.Z);
            canvas.Band(
                [Along(-deck), Along(deck)], -crossing.RoadHalfWidth, crossing.RoadHalfWidth,
                path ? MapView.Footpath : ' ', path ? Path : tramway ? Ballast : Asphalt);
            double railX = Math.Cos(crossing.RailHeading), railY = Math.Sin(crossing.RailHeading);
            double reach = crossing.RoadHalfWidth;
            foreach (double track in (ReadOnlySpan<double>)[-RoadDimensions.LaneCentre(0), RoadDimensions.LaneCentre(0)])
            {
                canvas.Stroke(
                    [new Position(crossing.Position.X - (railX * reach), crossing.Position.Y - (railY * reach), 0),
                     new Position(crossing.Position.X + (railX * reach), crossing.Position.Y + (railY * reach), 0)],
                    track, Track, Asphalt);
            }

            // Trams' rails go on across the railway's.
            if (tramway || road is { HasTram: true })
            {
                double lane = RoadDimensions.LaneCentre(0);
                foreach (double track in (ReadOnlySpan<double>)[-lane, lane])
                {
                    canvas.Stroke([Along(-deck), Along(deck)], track, tramway ? Track : TramTrack, tramway ? Ballast : Asphalt);
                }
            }

            foreach (double along in (ReadOnlySpan<double>)[-crossing.RoadReach, crossing.RoadReach])
            {
                Position At(double left) => new(
                    crossing.Position.X + (x * along) - (y * left),
                    crossing.Position.Y + (y * along) + (x * left),
                    crossing.Position.Z);

                if (!open)
                {
                    canvas.Stroke(
                        [At(-crossing.RoadHalfWidth), At(crossing.RoadHalfWidth)], 0,
                        _ => MapView.LevelCrossingShut, Red);
                }
                else
                {
                    foreach (double side in (ReadOnlySpan<double>)[-crossing.RoadHalfWidth, crossing.RoadHalfWidth])
                    {
                        Position post = At(side);
                        canvas.Plot(post.X, post.Y, MapView.LevelCrossingOpen, Sign);
                    }
                }
            }
        }
    }

    // A sign with the limit in km/h at the middle of each road that has one.
    private static void DrawLimits(DetailCanvas canvas, DetailScene scene, RoadSegmentSnapshot[] seen)
    {
        foreach (RoadSegmentSnapshot segment in seen)
        {
            if (segment.SpeedLimit is { } limit)
            {
                PolylinePath path = scene.Layout.Paths[segment.Id];
                Position at = path.At(path.Length / 2).Position;
                string text = string.Create(CultureInfo.InvariantCulture, $"({Math.Round(limit * 3.6):0})");
                canvas.Label(at.X - (text.Length * canvas.MetresPerColumn / 2), at.Y, text, Sign);
            }
        }
    }

    private static void DrawRoutes(DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene)
    {
        for (int i = 0; i < snapshot.Transit.Lines.Count; i++)
        {
            LineSnapshot line = snapshot.Transit.Lines[i];
            char symbol = TransitKey.RouteSymbol(i);
            foreach (int id in line.Routes.SelectMany(route => route).Distinct())
            {
                if (scene.Segments.TryGetValue(id, out RoadSegmentSnapshot? segment))
                {
                    canvas.Stroke(segment.Points, 0, _ => symbol, TransitKey.Of(line.Colour), 2, 6);
                }
            }
        }
    }

    // Platforms, as long as they are.
    private static void DrawStations(DetailCanvas canvas, SimulationSnapshot snapshot)
    {
        foreach (StopSnapshot stop in snapshot.Transit.Stops.Where(stop => stop.Length > 0))
        {
            double x = Math.Cos(stop.Heading) * stop.Length / 2, y = Math.Sin(stop.Heading) * stop.Length / 2;
            double half = Math.Max(3.4, canvas.MetresPerRow) / 2;
            canvas.Band(
                [new Position(stop.Position.X - x, stop.Position.Y - y, stop.Position.Z),
                 new Position(stop.Position.X + x, stop.Position.Y + y, stop.Position.Z)],
                -half, half, Symbol(stop.Mode), StopColours(snapshot, stop));
        }
    }

    private static void DrawStops(DetailCanvas canvas, SimulationSnapshot snapshot)
    {
        var named = new List<(string Name, Position At)>();
        foreach (StopSnapshot stop in snapshot.Transit.Stops)
        {
            canvas.Plot(stop.Position.X, stop.Position.Y, Symbol(stop.Mode), StopColours(snapshot, stop), keep: true);

            if (!canvas.Sees(new PlanRect(stop.Position.X, stop.Position.Y, stop.Position.X, stop.Position.Y), 0))
            {
                continue;
            }

            // A pair facing each other share a name, which is then said once where nobody waits at the other.
            if (stop.Waiting == 0 && named.Any(n => n.Name == stop.Name
                && Math.Abs(n.At.X - stop.Position.X) + Math.Abs(n.At.Y - stop.Position.Y) < 40))
            {
                continue;
            }

            named.Add((stop.Name, stop.Position));
            string text = stop.Waiting > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{stop.Name}: {stop.Waiting} waiting")
                : stop.Name;
            canvas.Label(stop.Position.X + (2 * canvas.MetresPerColumn), stop.Position.Y, text, Label);
        }
    }

    private static char Symbol(TransitModeSnapshot mode) => mode switch
    {
        TransitModeSnapshot.Tram => MapView.TramStop,
        TransitModeSnapshot.Train => MapView.TrainStation,
        TransitModeSnapshot.Metro => MapView.MetroStation,
        _ => MapView.Stop,
    };

    private static (int, int) StopColours(SimulationSnapshot snapshot, StopSnapshot stop)
    {
        int[] colours =
        [
            .. snapshot.Transit.Lines.Where(line => line.Stops.Any(pattern => pattern.Contains(stop.Id)))
                .Select(line => line.Colour),
        ];
        return colours is [var only] ? TransitKey.Of(only) : (250, 16);
    }

    private static void DrawAgents(DetailCanvas canvas, SimulationSnapshot snapshot, DetailScene scene)
    {
        Dictionary<int, LineSnapshot> lines = snapshot.Transit.Lines.ToDictionary(line => line.Id);

        // People first, then vehicles, and held-up and line vehicles over other cars.
        foreach (AgentSnapshot agent in snapshot.Agents.OrderBy(a => a.Kind switch
        {
            AgentSnapshotKind.Person => 0,
            AgentSnapshotKind.Vehicle => a.IsBlocked ? 2 : 1,
            _ => 3,
        }))
        {
            Position at = agent.Position;
            if (agent.Kind == AgentSnapshotKind.Person)
            {
                canvas.Plot(at.X, at.Y, MapView.Person, AgentColours.Of(MapView.Person), keep: true);
                continue;
            }

            double length = agent.Length > 0 ? agent.Length
                : agent.Kind == AgentSnapshotKind.Vehicle ? snapshot.VehicleLength : UnsaidLength;
            if (agent.Kind == AgentSnapshotKind.Vehicle)
            {
                length = AgentModels.CarLength(length);
            }
            if (!canvas.Sees(new PlanRect(at.X, at.Y, at.X, at.Y), length + 30))
            {
                continue;
            }

            (char letter, double width) = agent.Kind switch
            {
                AgentSnapshotKind.Bus => (MapView.Bus, BusWidth),
                AgentSnapshotKind.Tram => (MapView.Tram, TramWidth),
                AgentSnapshotKind.Train => (MapView.Train, TrainWidth),
                _ => (agent.IsBlocked ? MapView.HeldUpVehicle : MapView.Vehicle, CarWidth),
            };
            LineSnapshot? line = agent.Line is { } on ? lines.GetValueOrDefault(on) : null;
            (int, int)? colours = line is null ? AgentColours.Of(letter) : TransitKey.Of(line.Colour);
            DrawVehicle(canvas, Body(scene, agent, length), length, width, letter, line?.Name, colours);
        }
    }

    // Where a point of a vehicle is, so many metres behind its front, and which way it faces there.
    private static Func<double, PathSample> Body(DetailScene scene, AgentSnapshot agent, double length)
    {
        if (agent.OnTrack is { Path.Count: > 1 } track)
        {
            var way = new PolylinePath(track.Path);
            return behind => Beside(way, track.Front - behind, false, RoadDimensions.LaneCentre(0));
        }

        if (agent.OnRoad is { } road && scene.Segments.TryGetValue(road.Segment, out RoadSegmentSnapshot? segment)
            && scene.Layout.Paths.TryGetValue(road.Segment, out PolylinePath? path))
        {
            int lanes = road.Forward ? segment.LanesForward : segment.LanesBackward;

            // One on the road lies along its lanes and round the turns between them (decision 0070).
            if (!road.IsPullingOut && VehiclePath.Of(scene.Lanes, road) is { } way)
            {
                return way.Behind;
            }

            // One waiting to pull out stands at the kerb.
            double aside = road.IsPullingOut && agent.Line is null
                ? RoadDimensions.HalfWidthFor(lanes) + RoadDimensions.KerbWidth
                : RoadDimensions.LaneCentre(road.Lane);
            return behind => Beside(path, road.Distance - behind, !road.Forward, aside);
        }

        return behind => new PathSample(
            new Position(
                agent.Position.X - (Math.Cos(agent.Heading) * behind),
                agent.Position.Y - (Math.Sin(agent.Heading) * behind),
                agent.Position.Z),
            agent.Heading);
    }

    // A point to the right of a path. Off either end it carries straight on.
    private static PathSample Beside(PolylinePath path, double distance, bool reverse, double aside)
    {
        double on = Math.Clamp(distance, 0, path.Length);
        PathSample sample = path.At(on, reverse);
        double x = Math.Cos(sample.Heading), y = Math.Sin(sample.Heading), over = distance - on;
        return sample with
        {
            Position = new Position(
                sample.Position.X + (x * over) + (y * aside), sample.Position.Y + (y * over) - (x * aside), sample.Position.Z),
        };
    }

    // Its kind's letter over all the ground it covers, an arrow at its front and its line's name in the middle.
    private static void DrawVehicle(
        DetailCanvas canvas, Func<double, PathSample> body, double length, double width, char letter, string? line,
        (int, int)? colours)
    {
        double step = canvas.MetresPerColumn / 2;
        for (double behind = length - (step / 2); behind > 0; behind -= step)
        {
            PathSample sample = body(behind);
            double x = Math.Cos(sample.Heading), y = Math.Sin(sample.Heading);

            // How big a character is across the vehicle, and as many of them as its width fills.
            double cell = Math.Abs(x) >= Math.Abs(y) ? canvas.MetresPerRow : canvas.MetresPerColumn;
            int across = Math.Max(1, (int)Math.Round(width / cell));
            for (int i = 0; i < across; i++)
            {
                double aside = (i - ((across - 1) / 2.0)) * cell;
                canvas.Plot(sample.Position.X + (y * aside), sample.Position.Y - (x * aside), letter, colours, keep: true);
            }
        }

        if (line is { Length: > 0 })
        {
            Position middle = body(length / 2).Position;
            canvas.Plot(middle.X, middle.Y, line[0], colours, keep: true);
        }

        // Half a column back from the front, so that it lies on the body.
        PathSample front = body(Math.Min(canvas.MetresPerColumn / 2, length / 2));
        double fx = Math.Cos(front.Heading), fy = Math.Sin(front.Heading);
        char nose = Math.Abs(fx) >= Math.Abs(fy) ? (fx >= 0 ? '►' : '◄') : (fy >= 0 ? '▲' : '▼');
        canvas.Plot(front.Position.X, front.Position.Y, nose, colours, keep: true);
    }
}
