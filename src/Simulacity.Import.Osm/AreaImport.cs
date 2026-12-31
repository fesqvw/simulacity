using System.Globalization;
using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;

namespace Simulacity.Import.Osm;

/// <summary>Adds water and buildings to a map of roads (decision 0072).</summary>
internal sealed class AreaImport(OsmData data, Projection projection, ImportReport report, OsmLimits limits)
{
    // A footprint smaller than this is a shed or a porch, in square metres.
    private const double SmallestBuilding = 30;

    // Floor area, walls and stairs and all, for one resident and for one job, in square metres.
    private const double FloorPerResident = 50;
    private const double FloorPerCommercialJob = 40;
    private const double FloorPerIndustrialJob = 80;

    // A building that says neither how many floors it has nor how high it is.
    private const double UsualLevels = 2;

    private readonly Dictionary<long, OsmWay> _ways = data.Ways.GroupBy(way => way.Id).ToDictionary(g => g.Key, g => g.First());

    private long _work;

    // Counts the steps taken, and gives up on areas that would take for ever to work out.
    private void Spend(long steps)
    {
        if ((_work += steps) > limits.AreaWork)
        {
            throw new ArgumentException(
                "The areas of water, buildings and land use, and the waterways, are too many or too large to work out: take a smaller area, or larger cells.");
        }
    }

    public MapData AddTo(MapData map)
    {
        LandData land = map.Land;
        var grid = new LandGrid(land.Width, land.Height, land.CellSize);
        Flood(grid, Trodden(grid, map));
        Drain(grid, map);
        var cells = new LandType[land.Width * land.Height];
        for (int y = 0; y < land.Height; y++)
        {
            for (int x = 0; x < land.Width; x++)
            {
                cells[(y * land.Width) + x] = grid[x, y];
            }
        }

        report.Note("cells of water", cells.Count(cell => cell == LandType.Water));
        map = map with { Land = land with { Cells = cells } };
        return map with { Buildings = Build(map) };
    }

    // The multipolygons and closed ways whose tags pass, as areas. A way round a multipolygon is taken only with it.
    private IEnumerable<(long Id, IReadOnlyDictionary<string, string> Tags, Polygon Area)> Areas(
        string what, Func<IReadOnlyDictionary<string, string>, bool> wanted)
    {
        var used = new HashSet<long>();
        foreach (OsmRelation relation in data.Areas.Where(relation => wanted(relation.Tags)).OrderBy(relation => relation.Id))
        {
            var pieces = new List<(List<(long, double, double)>, bool)>();
            // A way listed twice, a fault in the data, would cancel itself out by the even-odd rule.
            foreach (OsmMember member in relation.Members.DistinctBy(member => member.Way))
            {
                bool hole = member.Role == "inner";
                if (!_ways.TryGetValue(member.Way, out OsmWay? way))
                {
                    report.Note("ways of multipolygons that the file lacks");
                    continue;
                }

                if (!hole)
                {
                    used.Add(way.Id);
                }

                pieces.AddRange(PointsOf(way).Select(points => (points, hole)));
            }

            if (AreaOf(what, pieces) is { } area)
            {
                yield return (relation.Id, relation.Tags, area);
            }
        }

        foreach (OsmWay way in data.Ways.OrderBy(way => way.Id))
        {
            if (!wanted(way.Tags) || used.Contains(way.Id))
            {
                continue;
            }

            if (way.Nodes.Count < 4 || way.Nodes[0] != way.Nodes[^1])
            {
                report.Drop($"ways of {what} that are not closed outlines");
            }
            else if (AreaOf(what, PointsOf(way).Select(points => (points, false))) is { } area)
            {
                yield return (way.Id, way.Tags, area);
            }
        }
    }

    private Polygon? AreaOf(string what, IEnumerable<(List<(long Id, double X, double Y)> Points, bool Hole)> pieces)
    {
        Polygon? area = Polygon.From(pieces, Spend, out bool tooBroken);
        if (tooBroken)
        {
            report.Drop(string.Create(
                CultureInfo.InvariantCulture, $"outlines of {what} with more than {Polygon.MostLooseEnds:N0} loose ends"));
        }
        else if (area is null)
        {
            report.Drop($"outlines of {what} that enclose nothing, or that the file has too little of");
        }

        return area;
    }

    // A way's points in metres, broken where the file lacks a node.
    private IEnumerable<List<(long Id, double X, double Y)>> PointsOf(OsmWay way)
    {
        Spend(way.Nodes.Count);
        var points = new List<(long, double, double)>();
        foreach (long id in way.Nodes)
        {
            if (data.Nodes.TryGetValue(id, out OsmNode? node))
            {
                (double x, double y) = projection.ToMetres(node.Latitude, node.Longitude);
                points.Add((id, x, y));
            }
            else if (points.Count > 0)
            {
                yield return points;
                points = [];
            }
        }

        if (points.Count > 0)
        {
            yield return points;
        }
    }

    // The cells a road or path on the ground runs through.
    private static HashSet<(int X, int Y)> Trodden(LandGrid grid, MapData map)
    {
        var cells = new HashSet<(int X, int Y)>();
        double step = grid.CellSize / 8;
        foreach (SegmentData segment in map.Segments)
        {
            Point3[] line = [map.Nodes[segment.Start].Position, .. segment.Inner, map.Nodes[segment.End].Position];
            foreach (Point3 point in Along(line, step))
            {
                if (RoadProfile.LevelAt(grid, point) == RoadLevel.Ground && grid.TryGetCell(point, out int x, out int y))
                {
                    cells.Add((x, y));
                }
            }
        }

        return cells;
    }

    // Points along a line, no further apart than a step. With the size of an area, only those in or just by it are
    // given, however far outside the line reaches.
    private static IEnumerable<Point3> Along(IReadOnlyList<Point3> line, double step, (double Width, double Height)? area = null)
    {
        for (int i = 1; i < line.Count; i++)
        {
            Point3 a = line[i - 1], b = line[i];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            int parts = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((dx * dx) + (dy * dy)) / step));
            int first = 0, last = parts;
            if (area is { } size)
            {
                double from = 0, to = 1;
                Clip(a.X, dx, size.Width, ref from, ref to);
                Clip(a.Y, dy, size.Height, ref from, ref to);
                if (from > to)
                {
                    continue;
                }

                (first, last) = ((int)Math.Floor(from * parts), (int)Math.Ceiling(to * parts));
            }

            for (int k = first; k <= last; k++)
            {
                double t = (double)k / parts;
                yield return new Point3(a.X + (dx * t), a.Y + (dy * t), a.Z + ((b.Z - a.Z) * t));
            }
        }
    }

    // Narrows the fractions of a straight piece to where one coordinate is within a metre of 0 to a length.
    private static void Clip(double start, double change, double length, ref double from, ref double to)
    {
        if (change == 0)
        {
            if (start < -1 || start > length + 1)
            {
                to = -1;
            }

            return;
        }

        double one = (-1 - start) / change, other = (length + 1 - start) / change;
        from = Math.Max(from, Math.Min(one, other));
        to = Math.Min(to, Math.Max(one, other));
    }

    // Water is the cells whose middle is in an area of water, or within half the width of a waterway's line. Along the
    // line itself there is water too, moved a cell aside where a road or path takes the cell, so that a narrow canal
    // between quays stays one.
    private void Flood(LandGrid grid, HashSet<(int X, int Y)> trodden)
    {
        double size = grid.CellSize;
        double width = grid.Width * size, height = grid.Height * size;
        foreach ((_, _, Polygon area) in Areas("water", AreaTags.IsWater))
        {
            if (area.East < 0 || area.West > width || area.North < 0 || area.South > height)
            {
                report.Drop("areas of water wholly outside the area");
                continue;
            }

            bool any = false;
            foreach ((int x, int y) in area.Cells(grid.Width, grid.Height, size, Spend))
            {
                grid[x, y] = LandType.Water;
                any = true;
            }

            if (!any)
            {
                report.Drop("areas of water too small or thin to cover the middle of a cell");
            }
            else
            {
                report.Note("areas of water");
                report.Note("outlines of water closed where the file lacks part of them", area.Closed);
            }
        }

        foreach (OsmWay way in data.Ways.Where(way => AreaTags.IsWaterway(way.Tags)).OrderBy(way => way.Id))
        {
            if (AreaTags.WidthOf(way.Tags) is not { } across)
            {
                report.Drop("waterways underground, dry at times, or narrow and of no stated width");
                continue;
            }

            List<List<(long Id, double X, double Y)>> parts = [.. PointsOf(way).Where(points => points.Count > 1)];
            if (parts.Count == 0)
            {
                report.Drop("waterways too little of which is in the file to draw");
                continue;
            }

            double reach = across / 2;
            if (parts.SelectMany(points => points).All(p => p.X < -reach) || parts.SelectMany(points => points).All(p => p.X > width + reach)
                || parts.SelectMany(points => points).All(p => p.Y < -reach) || parts.SelectMany(points => points).All(p => p.Y > height + reach))
            {
                report.Drop("waterways wholly outside the area");
                continue;
            }

            if (way.Nodes.Any(id => !data.Nodes.ContainsKey(id)))
            {
                report.Change("waterways broken where the file lacks one of their nodes");
            }

            foreach (List<(long Id, double X, double Y)> points in parts)
            {
                for (int i = 1; i < points.Count; i++)
                {
                    Line(grid, points[i - 1].X, points[i - 1].Y, points[i].X, points[i].Y, reach);
                }

                Point3[] middle = [.. points.Select(point => new Point3(point.X, point.Y, 0))];
                foreach (Point3 point in Along(middle, size / 4, (width, height)))
                {
                    Spend(1);
                    if (CellBy(grid, trodden, point) is (int x, int y))
                    {
                        grid[x, y] = LandType.Water;
                    }
                }
            }
        }
    }

    // The cell a point is in, or, if that is trodden, the nearest one beside it that isn't, its middle no further from
    // the point than a cell is wide.
    private static (int X, int Y)? CellBy(LandGrid grid, HashSet<(int X, int Y)> trodden, Point3 point)
    {
        if (!grid.TryGetCell(point, out int x, out int y))
        {
            return null;
        }

        if (!trodden.Contains((x, y)))
        {
            return (x, y);
        }

        (int X, int Y)? best = null;
        double nearest = grid.CellSize * grid.CellSize;
        for (int i = x - 1; i <= x + 1; i++)
        {
            for (int j = y - 1; j <= y + 1; j++)
            {
                double dx = ((i + 0.5) * grid.CellSize) - point.X, dy = ((j + 0.5) * grid.CellSize) - point.Y;
                double square = (dx * dx) + (dy * dy);
                if (square <= nearest && grid.Contains(i, j) && !trodden.Contains((i, j)))
                {
                    (best, nearest) = ((i, j), square);
                }
            }
        }

        return best;
    }

    private void Line(LandGrid grid, double ax, double ay, double bx, double by, double reach)
    {
        double size = grid.CellSize, dx = bx - ax, dy = by - ay, square = (dx * dx) + (dy * dy);
        int west = (int)Math.Clamp(Math.Floor((Math.Min(ax, bx) - reach) / size), 0, grid.Width);
        int east = (int)Math.Clamp(Math.Floor((Math.Max(ax, bx) + reach) / size), -1, grid.Width - 1);
        for (int x = west; x <= east; x++)
        {
            // Only the rows by the part of the line within reach of this column.
            double from = 0, to = 1;
            if (dx != 0)
            {
                double one = ((x * size) - reach - ax) / dx, other = (((x + 1) * size) + reach - ax) / dx;
                (from, to) = (Math.Max(0, Math.Min(one, other)), Math.Min(1, Math.Max(one, other)));
            }

            double low = Math.Min(ay + (dy * from), ay + (dy * to)) - reach;
            double high = Math.Max(ay + (dy * from), ay + (dy * to)) + reach;
            int south = (int)Math.Clamp(Math.Floor(low / size), 0, grid.Height);
            int north = (int)Math.Clamp(Math.Floor(high / size), -1, grid.Height - 1);
            Spend(1 + Math.Max(0, north - south + 1));
            for (int y = south; y <= north; y++)
            {
                double px = (x + 0.5) * size, py = (y + 0.5) * size;
                double t = square > 0 ? Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / square, 0, 1) : 0;
                double ex = ax + (dx * t) - px, ey = ay + (dy * t) - py;
                if ((ex * ex) + (ey * ey) <= reach * reach)
                {
                    grid[x, y] = LandType.Water;
                }
            }
        }
    }

    // A road or path on the ground can't be in water (decision 0012), so the cells under one are left dry: quays,
    // the ends of bridges, and crossings the data says nothing about.
    private void Drain(LandGrid grid, MapData map)
    {
        int drained = 0;
        foreach (SegmentData segment in map.Segments)
        {
            Point3[] line = [map.Nodes[segment.Start].Position, .. segment.Inner, map.Nodes[segment.End].Position];
            // A piece at a time, so that each cell found costs a look along one piece and not the whole road.
            for (int i = 1; i < line.Length; i++)
            {
                Point3[] piece = [line[i - 1], line[i]];
                while (RoadProfile.TryFindGroundLevelWater(grid, piece, out Point3 where) && grid.TryGetCell(where, out int x, out int y))
                {
                    grid[x, y] = LandType.Ground;
                    drained++;
                }
            }
        }

        report.Change("cells of water left dry, as a road or path runs on the ground there", drained);
    }

    private sealed record Footprint(long Id, BuildingType Type, Polygon Area, double Levels)
    {
        public double Floor => Area.Area * Levels;
    }

    private static double LevelsOf(IReadOnlyDictionary<string, string> tags)
    {
        if (Number("building:levels") is { } levels)
        {
            return Math.Clamp(levels, 1, 100);
        }

        return Number("height") is { } height ? Math.Clamp(Math.Round(height / 3), 1, 100) : UsualLevels;

        double? Number(string key) =>
            double.TryParse(tags.GetValueOrDefault(key), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            && value > 0 ? value : null;
    }

    // One building on each cell whose middle a footprint covers. A footprint that covers none, or none that can be
    // built on, takes the cell of its middle, or one next to that; several small ones share a cell and make one.
    private List<BuildingData> Build(MapData map)
    {
        var uses = Areas("land use", tags => AreaTags.LandUse(tags) is not null)
            .Select(area => (Type: AreaTags.LandUse(area.Tags)!.Value, area.Area))
            .OrderBy(use => use.Area.Area)
            .ToList();
        var footprints = new List<Footprint>();
        foreach ((long id, IReadOnlyDictionary<string, string> tags, Polygon area) in Areas("buildings", AreaTags.IsBuilding))
        {
            (double x, double y) = area.Centre;
            if (x < 0 || y < 0 || x >= projection.Width || y >= projection.Height)
            {
                report.Drop("buildings centred outside the area");
                continue;
            }

            report.Change("outlines of buildings closed where the file lacks part of them", area.Closed > 0 ? 1 : 0);

            if (AreaTags.IsOutbuilding(tags) || area.Area < SmallestBuilding)
            {
                report.Drop("sheds, garages, roofs and other small or empty buildings");
                continue;
            }

            if (AreaTags.TypeOf(tags) is not { } type)
            {
                type = uses.FirstOrDefault(use => Inside(use.Area)) is { Area: not null } use ? use.Type : BuildingType.Residential;
                bool Inside(Polygon land)
                {
                    Spend(y < land.South || y > land.North ? 1 : land.Edges);
                    return land.Contains(x, y);
                }

                report.Note("buildings that don't say what they are for, typed by the land use round them, else homes");
            }

            footprints.Add(new Footprint(id, type, area, LevelsOf(tags)));
        }

        if (footprints.Count == 0)
        {
            return [];
        }

        // Which cells the roads leave free is for the world to say.
        var world = World.Load(map with { Buildings = [] }, out _);
        int width = world.Land.Width, height = world.Land.Height;
        double size = world.Land.CellSize;
        var taken = new Dictionary<(int X, int Y), BuildingType>();
        var floor = new Dictionary<(int X, int Y), double>();
        var buildable = new Dictionary<(int, int), bool>();
        bool Free(int x, int y)
        {
            if (!buildable.TryGetValue((x, y), out bool free))
            {
                buildable[(x, y)] = free = world.CanBuildAt(x, y);
            }

            return free;
        }

        void Take((int X, int Y) cell, BuildingType type, double area)
        {
            taken.TryAdd(cell, type);
            floor[cell] = floor.GetValueOrDefault(cell) + area;
        }

        var small = new List<Footprint>();
        footprints = [.. footprints.OrderByDescending(f => f.Area.Area).ThenBy(f => f.Id)];
        foreach (Footprint footprint in footprints)
        {
            List<(int X, int Y)> cells = [.. footprint.Area.Cells(width, height, size, Spend).Where(cell => Free(cell.X, cell.Y))];
            foreach ((int X, int Y) cell in cells)
            {
                Take(cell, footprint.Type, footprint.Floor / cells.Count);
            }

            if (cells.Count == 0)
            {
                small.Add(footprint);
            }
        }

        foreach (Footprint footprint in small)
        {
            (double px, double py) = footprint.Area.Centre;
            int cx = Math.Min(width - 1, (int)(px / size)), cy = Math.Min(height - 1, (int)(py / size));
            if (Free(cx, cy))
            {
                if (taken.ContainsKey((cx, cy)))
                {
                    report.Change("buildings sharing a cell with another, made one");
                }

                Take((cx, cy), footprint.Type, footprint.Floor);
                continue;
            }

            (int X, int Y)? near = (from dx in Enumerable.Range(-1, 3)
                                    from dy in Enumerable.Range(-1, 3)
                                    let cell = (X: cx + dx, Y: cy + dy)
                                    where (dx != 0 || dy != 0) && world.Land.Contains(cell.X, cell.Y) && Free(cell.X, cell.Y)
                                    orderby taken.ContainsKey(cell), Square(((cell.X + 0.5) * size) - px) + Square(((cell.Y + 0.5) * size) - py)
                                    select ((int X, int Y)?)cell).FirstOrDefault();
            if (near is { } moved)
            {
                report.Change(taken.ContainsKey(moved)
                    ? "buildings sharing a cell with another, made one"
                    : "buildings moved off a road or water to a cell next to theirs");
                Take(moved, footprint.Type, footprint.Floor);
            }
            else
            {
                report.Drop("buildings with no free cell by them");
            }
        }

        report.Note("building footprints", footprints.Count);
        foreach (BuildingType type in taken.Values)
        {
            string article = type == BuildingType.Industrial ? "an" : "a";
            report.Note($"cells with {article} {type.ToString().ToLowerInvariant()} building");
        }

        var buildings = taken.OrderBy(pair => pair.Key.Y).ThenBy(pair => pair.Key.X)
            .Select(pair => new BuildingData(pair.Value, pair.Key.X, pair.Key.Y) { Capacity = CapacityOf(pair.Value, floor[pair.Key]) })
            .ToList();
        report.Note("residents", buildings.Where(b => b.Type == BuildingType.Residential).Sum(b => b.Capacity!.Value));
        report.Note("jobs", buildings.Where(b => b.Type != BuildingType.Residential).Sum(b => b.Capacity!.Value));
        return buildings;

        static double Square(double value) => value * value;

        static int CapacityOf(BuildingType type, double area) => (int)Math.Clamp(
            Math.Round(area / (type switch
            {
                BuildingType.Residential => FloorPerResident,
                BuildingType.Commercial => FloorPerCommercialJob,
                _ => FloorPerIndustrialJob,
            })),
            1, Building.MaxCapacity);
    }
}
