using Simulacity.Core.Geometry;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;

namespace Simulacity.Import.Osm;

// The steps of an import, in the order they are taken.
public static partial class OsmImporter
{
    /// <summary>
    /// A point of a way: its OSM node, or a number below 0 for a point made here, such as where the edge of the area
    /// cuts it. Ways are joined where they share one.
    /// </summary>
    private sealed class Vertex(long id, double x, double y)
    {
        public long Id => id;

        public double X => x;

        public double Y => y;

        public double Z { get; set; }

        public CrossingKind? Crossing { get; set; }
    }

    /// <summary>An unbroken part of a way inside the area, and then a piece of it between two junctions.</summary>
    private sealed record Run(WayTags Tags, List<Vertex> Points)
    {
        public double PlanLength
        {
            get
            {
                double length = 0;
                for (int i = 1; i < Points.Count; i++)
                {
                    length += Plan(Points[i - 1], Points[i]);
                }

                return length;
            }
        }
    }

    private static double Plan(Vertex a, Vertex b) => Math.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));

    private sealed class Builder(OsmData data, ImportOptions options, Projection projection, ImportReport report)
    {
        // How long a bridge or tunnel takes to reach its height, and how finely its slope is drawn, in metres.
        private const double RampLength = 30;
        private const double RampStep = 5;
        private const double SteepestRamp = 0.3;

        private readonly Dictionary<long, Vertex> _vertices = [];
        private List<Run> _runs = [];
        private long _made = -1;

        // Clips each way that is imported to the area, breaking it where the file lacks a node.
        public void ReadWays()
        {
            double width = projection.Width, height = projection.Height;
            double network = 0;
            foreach (OsmWay way in data.Ways.OrderBy(way => way.Id))
            {
                // Water, buildings and land use are taken later.
                if (!way.Tags.ContainsKey("highway") && !way.Tags.ContainsKey("railway"))
                {
                    continue;
                }

                // Said once for all, so that the report is about the area and not the whole file.
                if (!Reaches(way))
                {
                    report.Drop(!way.Nodes.Any(data.Nodes.ContainsKey)
                        ? "ways whose nodes the file lacks" : "ways wholly outside the area");
                    continue;
                }

                var here = new ImportReport();
                if (WayTags.Read(way.Tags, here) is not { } tags)
                {
                    Count(here);
                    continue;
                }

                var runs = new List<List<Vertex>>();
                List<Vertex> run = [];
                Vertex? before = null;
                bool cut = false, missing = false;
                foreach (long id in way.Nodes)
                {
                    if (!data.Nodes.TryGetValue(id, out OsmNode? node))
                    {
                        missing = true;
                        End();
                        before = null;
                        continue;
                    }

                    Vertex next = VertexOf(id, node);
                    if (before is not null && before != next)
                    {
                        Add(before, next);
                    }

                    before = next;
                }

                End();
                if (runs.Count == 0)
                {
                    report.Drop(missing ? "ways too little of which is in the file to draw"
                        : way.Nodes.Distinct().Skip(1).Any() ? "ways wholly outside the area" : "ways of fewer than two nodes");
                    continue;
                }

                Count(here);
                if (cut)
                {
                    report.Change("ways cut off at the edge of the area");
                }

                if (missing)
                {
                    report.Change("ways broken where the file lacks one of their nodes");
                }

                _runs.AddRange(runs.Select(points => new Run(tags, points)));
                network += runs.Sum(points => new Run(tags, points).PlanLength);
                if (network > options.Limits.NetworkMetres)
                {
                    throw new ArgumentException(FormattableString.Invariant(
                        $"The area has more than {options.Limits.NetworkMetres / 1000:N0} km of roads and paths: take a smaller area."));
                }

                // Liang-Barsky: the part of a straight piece inside the area, as fractions along it.
                void Add(Vertex a, Vertex b)
                {
                    double from = 0, to = 1, dx = b.X - a.X, dy = b.Y - a.Y;
                    foreach ((double p, double q) in (ReadOnlySpan<(double, double)>)[(-dx, a.X), (dx, width - a.X), (-dy, a.Y), (dy, height - a.Y)])
                    {
                        if (p == 0)
                        {
                            if (q < 0)
                            {
                                to = -1;
                            }
                        }
                        else if (p < 0)
                        {
                            from = Math.Max(from, q / p);
                        }
                        else
                        {
                            to = Math.Min(to, q / p);
                        }
                    }

                    if (from > to)
                    {
                        cut = true;
                        End();
                        return;
                    }

                    Vertex first = from > 0 ? Between(a, b, from) : a;
                    Vertex last = to < 1 ? Between(a, b, to) : b;
                    cut |= from > 0 || to < 1;
                    if (run.Count == 0)
                    {
                        run.Add(first);
                    }

                    // A node of the file stays even on top of the one before, as other ways may be joined to it:
                    // the piece between them is then taken out as a very short one.
                    if (run[^1] != last && (last == b || Plan(run[^1], last) > 0))
                    {
                        run.Add(last);
                    }

                    if (to < 1)
                    {
                        End();
                    }
                }

                void End()
                {
                    if (run.Count > 1)
                    {
                        runs.Add(run);
                    }

                    run = [];
                }
            }

            void Count(ImportReport here)
            {
                foreach (ReportLine line in here.Lines)
                {
                    report.Add(line.Kind, line.What, line.Count);
                }
            }
        }

        private bool IsInside(OsmNode node) =>
            node.Latitude >= projection.Box.South && node.Latitude <= projection.Box.North
            && node.Longitude >= projection.Box.West && node.Longitude <= projection.Box.East;

        // Whether the box round a way's nodes overlaps the area: if not, nothing of it can be inside.
        private bool Reaches(OsmWay way)
        {
            double south = double.PositiveInfinity, west = double.PositiveInfinity;
            double north = double.NegativeInfinity, east = double.NegativeInfinity;
            foreach (long id in way.Nodes)
            {
                if (data.Nodes.TryGetValue(id, out OsmNode? node))
                {
                    south = Math.Min(south, node.Latitude);
                    north = Math.Max(north, node.Latitude);
                    west = Math.Min(west, node.Longitude);
                    east = Math.Max(east, node.Longitude);
                }
            }

            return south <= projection.Box.North && north >= projection.Box.South
                && west <= projection.Box.East && east >= projection.Box.West;
        }

        private Vertex VertexOf(long id, OsmNode node)
        {
            if (!_vertices.TryGetValue(id, out Vertex? vertex))
            {
                (double x, double y) = projection.ToMetres(node.Latitude, node.Longitude);
                _vertices[id] = vertex = new Vertex(id, x, y) { Crossing = CrossingOf(node) };
            }

            return vertex;
        }

        private static CrossingKind? CrossingOf(OsmNode node)
        {
            if (node.Tags is not { } tags || tags.GetValueOrDefault("highway") != "crossing")
            {
                return null;
            }

            string? kind = tags.GetValueOrDefault("crossing");
            return kind is "unmarked" or "no" or "informal" ? null
                : kind == "traffic_signals" || tags.GetValueOrDefault("crossing:signals") == "yes" ? CrossingKind.Signalled
                : CrossingKind.Zebra;
        }

        private Vertex Between(Vertex a, Vertex b, double t) =>
            new(_made--, a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

        // Cuts the runs where they share a point, and at marked crossings of roads.
        public void Split()
        {
            // By the point and not its ID: a file may number its nodes below 0, as the points made here are.
            var uses = new Dictionary<Vertex, int>();
            foreach (Vertex vertex in _runs.SelectMany(run => run.Points))
            {
                uses[vertex] = uses.GetValueOrDefault(vertex) + 1;
            }

            var pieces = new List<Run>();
            foreach (Run run in _runs)
            {
                int start = 0;
                for (int i = 1; i < run.Points.Count; i++)
                {
                    Vertex vertex = run.Points[i];
                    if (i == run.Points.Count - 1 || uses[vertex] > 1
                        || (run.Tags.Kind == RoadKind.Road && vertex.Crossing is not null))
                    {
                        pieces.Add(run with { Points = run.Points.GetRange(start, i - start + 1) });
                        start = i;
                    }
                }
            }

            _runs = pieces;
        }

        // Gives bridges and tunnels their heights. Ground is at 0. A structure climbs from where it lands: an end
        // of a chain of structure ways that ground of its own sort reaches, or for a road any ground road.
        public void Raise()
        {
            var structures = _runs.Where(run => run.Tags.Level != 0).ToList();
            if (structures.Count == 0)
            {
                return;
            }

            // Points along the slopes, so that they can be bent.
            foreach (Run run in structures)
            {
                // The points made are numbered from the run's end to its start, a piece at a time.
                var made = new List<Vertex>[run.Points.Count];
                for (int i = run.Points.Count - 1; i > 0; i--)
                {
                    Vertex a = run.Points[i - 1], b = run.Points[i];
                    int parts = 2 * (int)Math.Ceiling(Plan(a, b) / (2 * RampStep)); // Even, to have a point in the middle.
                    made[i] = [.. Enumerable.Range(1, Math.Max(0, parts - 1)).Select(k => Between(a, b, (double)k / parts))];
                }

                List<Vertex> points = [run.Points[0]];
                for (int i = 1; i < run.Points.Count; i++)
                {
                    points.AddRange(made[i]);
                    points.Add(run.Points[i]);
                }

                run.Points.Clear();
                run.Points.AddRange(points);
            }

            var links = new Dictionary<Vertex, List<(Vertex To, double Metres, int Level)>>();
            var reached = new Dictionary<Vertex, int>(); // How many structure pieces end at a node.
            foreach (Run run in structures)
            {
                reached[run.Points[0]] = reached.GetValueOrDefault(run.Points[0]) + 1;
                reached[run.Points[^1]] = reached.GetValueOrDefault(run.Points[^1]) + 1;
                for (int i = 1; i < run.Points.Count; i++)
                {
                    Vertex a = run.Points[i - 1], b = run.Points[i];
                    double metres = Plan(a, b);
                    Link(a).Add((b, metres, run.Tags.Level));
                    Link(b).Add((a, metres, run.Tags.Level));
                }
            }

            List<(Vertex, double, int)> Link(Vertex vertex) => links.TryGetValue(vertex, out var list) ? list : links[vertex] = [];

            var groundRoads = new HashSet<Vertex>();
            var groundPaths = new HashSet<Vertex>();
            foreach (Run run in _runs.Where(run => run.Tags.Level == 0))
            {
                HashSet<Vertex> set = run.Tags.Kind == RoadKind.Road ? groundRoads : groundPaths;
                set.Add(run.Points[0]);
                set.Add(run.Points[^1]);
            }

            var roadStructures = structures.Where(run => run.Tags.Kind == RoadKind.Road)
                .SelectMany(run => run.Points).ToHashSet();
            var landings = links.Keys.Where(vertex =>
                groundRoads.Contains(vertex)
                || (groundPaths.Contains(vertex) && (!roadStructures.Contains(vertex) || reached.GetValueOrDefault(vertex) == 1)))
                .ToHashSet();

            var unseen = links.Keys.ToHashSet();
            foreach (Vertex seed in links.Keys.OrderBy(vertex => vertex.Id))
            {
                if (!unseen.Contains(seed))
                {
                    continue;
                }

                // One chain of joined structure ways.
                var chain = new List<Vertex> { seed };
                unseen.Remove(seed);
                double length = 0;
                for (int i = 0; i < chain.Count; i++)
                {
                    foreach ((Vertex to, double metres, _) in links[chain[i]])
                    {
                        length += metres / 2;
                        if (unseen.Remove(to))
                        {
                            chain.Add(to);
                        }
                    }
                }

                // How far each point is from where the chain lands.
                var distance = new Dictionary<Vertex, double>();
                var queue = new PriorityQueue<Vertex, double>();
                foreach (Vertex landing in chain.Where(landings.Contains))
                {
                    distance[landing] = 0;
                    queue.Enqueue(landing, 0);
                }

                if (queue.Count == 0)
                {
                    report.Note("bridges or tunnels that reach no ground road, such as at the edge, at full height throughout");
                }

                while (queue.TryDequeue(out Vertex? at, out double so))
                {
                    if (so > distance[at])
                    {
                        continue;
                    }

                    foreach ((Vertex to, double metres, _) in links[at])
                    {
                        if (so + metres < distance.GetValueOrDefault(to, double.PositiveInfinity))
                        {
                            distance[to] = so + metres;
                            queue.Enqueue(to, so + metres);
                        }
                    }
                }

                // A short one reaches its height at its middle, and rises less, as a small bridge over a canal does:
                // 3 m, enough to pass over, or what about 1 in 3 reaches.
                double most = Math.Max(3, length / 2 * SteepestRamp);
                double ramp = Math.Max(1, Math.Min(RampLength, length / 2));
                foreach (Vertex vertex in chain)
                {
                    int level = links[vertex].Select(link => link.Level).OrderByDescending(Math.Abs).ThenByDescending(l => l).First();
                    double share = distance.TryGetValue(vertex, out double d) ? Math.Min(1, d / ramp) : 1;
                    vertex.Z = Math.Sign(level) * Math.Min(Math.Abs(level) * options.LayerHeight, most) * share;
                }
            }

            report.Note("bridge and tunnel pieces, given heights on the flat ground", structures.Count);
        }

        // Takes out pieces too short to drive on, putting their two ends at one node, and halves loops.
        public void MergeShort()
        {
            var parent = new Dictionary<Vertex, Vertex>();
            Vertex Root(Vertex vertex)
            {
                while (parent.TryGetValue(vertex, out Vertex? up))
                {
                    if (parent.TryGetValue(up, out Vertex? further))
                    {
                        parent[vertex] = further;
                    }

                    vertex = up;
                }

                return vertex;
            }

            var merged = new HashSet<Run>(ReferenceEqualityComparer.Instance);
            foreach (Run run in _runs.Where(run => run.PlanLength < options.ShortestSegment))
            {
                Vertex a = Root(run.Points[0]), b = Root(run.Points[^1]);
                if (a == b)
                {
                    continue;
                }

                // A chain of short pieces isn't drawn together into one place from far off.
                if (Plan(a, b) >= options.ShortestSegment * 2 || Math.Abs(a.Z - b.Z) > 1)
                {
                    continue;
                }

                (Vertex keep, Vertex gone) = a.Id > 0 && (b.Id < 0 || a.Id < b.Id) ? (a, b) : (b, a);
                parent[gone] = keep;
                merged.Add(run);
                keep.Crossing ??= gone.Crossing;
                report.Change("very short pieces taken out, their two ends made one node");
            }

            var kept = new List<Run>();
            foreach (Run run in _runs)
            {
                Vertex first = Root(run.Points[0]), last = Root(run.Points[^1]);
                run.Points[0] = first;
                run.Points[^1] = last;

                // Points the moved ends have left on top of themselves, taken out from the end.
                List<Vertex> apart = [run.Points[^1]];
                for (int i = run.Points.Count - 2; i > 0; i--)
                {
                    if (Plan(run.Points[i], apart[^1]) >= 0.05 && Plan(run.Points[i], run.Points[i - 1]) >= 0.05)
                    {
                        apart.Add(run.Points[i]);
                    }
                }

                apart.Add(run.Points[0]);
                apart.Reverse();
                run.Points.Clear();
                run.Points.AddRange(apart);

                if (first != last)
                {
                    if (run.PlanLength > 0.05)
                    {
                        kept.Add(run);
                    }
                    else
                    {
                        report.Drop("pieces with no length on the map");
                    }

                    continue;
                }

                if (run.PlanLength < options.ShortestSegment * 2)
                {
                    // Those whose ends were made one node for being short have been counted already.
                    if (!merged.Contains(run))
                    {
                        report.Drop("tiny loops");
                    }

                    continue;
                }

                // A segment can't start and end at one node, so a loop gets another halfway round.
                if (run.Points.Count == 3)
                {
                    run.Points.Insert(2, Between(run.Points[1], run.Points[2], 0.5));
                }

                if (run.Points.Count < 3)
                {
                    report.Drop("tiny loops");
                    continue;
                }

                int middle = run.Points.Count / 2;
                kept.Add(run with { Points = run.Points.GetRange(0, middle + 1) });
                kept.Add(run with { Points = run.Points.GetRange(middle, run.Points.Count - middle) });
                report.Change("loops split in two");
            }

            _runs = kept;
        }

        // Keeps one of pieces drawn twice between the same nodes: a road before a path.
        public void DropDuplicates()
        {
            var seen = new Dictionary<string, (int Index, bool Backward)>();
            var kept = new List<Run>();
            foreach (Run run in _runs.OrderBy(run => run.Tags.Kind == RoadKind.Footpath ? 1 : 0))
            {
                string[] points = [.. run.Points.Select(p => FormattableString.Invariant($"{p.X:0.0},{p.Y:0.0},{p.Z:0}"))];
                string forward = string.Join(';', points), backward = string.Join(';', points.Reverse());
                bool turned = string.CompareOrdinal(forward, backward) >= 0;
                if (seen.TryAdd(turned ? backward : forward, (kept.Count, turned)))
                {
                    kept.Add(run);
                    continue;
                }

                report.Drop("pieces drawn a second time over another");

                // Two one-way roads drawn over each other, going opposite ways, make a two-way one.
                (int index, bool was) = seen[turned ? backward : forward];
                Run first = kept[index];
                if (first.Tags.Kind == RoadKind.Road && run.Tags.Kind == RoadKind.Road)
                {
                    (int ahead, int back) = turned == was
                        ? (run.Tags.LanesForward, run.Tags.LanesBackward)
                        : (run.Tags.LanesBackward, run.Tags.LanesForward);
                    kept[index] = first with
                    {
                        Tags = first.Tags.WithLanes(
                            Math.Max(first.Tags.LanesForward, ahead), Math.Max(first.Tags.LanesBackward, back)),
                    };
                }
            }

            _runs = kept;
        }

        // Drops little islands of road and path that lead nowhere.
        public void DropSmallParts()
        {
            (List<double> lengths, Func<Run, double> lengthOf) = PartsOf(_runs);

            // The largest part stays, however small.
            double largest = lengths.Count > 0 ? lengths.Max() : 0;
            int before = _runs.Count;
            _runs = [.. _runs.Where(run => lengthOf(run) is var length && (length >= options.SmallestPart || length >= largest))];
            report.Drop($"pieces in parts joined to nothing else and under {options.SmallestPart:0} m in all", before - _runs.Count);
            report.Note("separate parts of the network", lengths.Count(l => l >= options.SmallestPart || l >= largest));
            NotePartsForVehicles();
        }

        // The length of each joined-up part of some pieces, and of the part a piece is in.
        private static (List<double> Lengths, Func<Run, double> LengthOf) PartsOf(List<Run> runs)
        {
            var parent = new Dictionary<Vertex, Vertex>();
            Vertex Root(Vertex vertex)
            {
                while (parent.TryGetValue(vertex, out Vertex? up))
                {
                    if (parent.TryGetValue(up, out Vertex? further))
                    {
                        parent[vertex] = further;
                    }

                    vertex = up;
                }

                return vertex;
            }

            foreach (Run run in runs)
            {
                Vertex a = Root(run.Points[0]), b = Root(run.Points[^1]);
                if (a != b)
                {
                    parent[a] = b;
                }
            }

            var lengths = new Dictionary<Vertex, double>();
            foreach (Run run in runs)
            {
                Vertex root = Root(run.Points[0]);
                lengths[root] = lengths.GetValueOrDefault(root) + run.PlanLength;
            }

            return ([.. lengths.Values], run => lengths[Root(run.Points[0])]);
        }

        // A one-way road that can't be got back from, or got to, is made two-way: where the area's edge cuts a street,
        // or what it led on to was left out, vehicles would be trapped (decision 0067). Each road that lies on no way
        // round is opened, so that every joined-up part of the roads can then be driven between.
        public void OpenOneWayTraps()
        {
            var index = new Dictionary<Vertex, int>();
            var onward = new List<List<int>>();
            int NodeOf(Vertex vertex)
            {
                if (!index.TryGetValue(vertex, out int at))
                {
                    index[vertex] = at = onward.Count;
                    onward.Add([]);
                }

                return at;
            }

            foreach (Run run in _runs.Where(run => run.Tags.Kind == RoadKind.Road))
            {
                int a = NodeOf(run.Points[0]), b = NodeOf(run.Points[^1]);
                if (run.Tags.LanesForward > 0)
                {
                    onward[a].Add(b);
                }

                if (run.Tags.LanesBackward > 0)
                {
                    onward[b].Add(a);
                }
            }

            int[] part = StrongParts.Of(onward);
            int opened = 0;
            for (int i = 0; i < _runs.Count; i++)
            {
                Run run = _runs[i];
                if (run.Tags.Kind == RoadKind.Road && (run.Tags.LanesForward == 0 || run.Tags.LanesBackward == 0)
                    && part[index[run.Points[0]]] != part[index[run.Points[^1]]])
                {
                    _runs[i] = run with
                    {
                        Tags = run.Tags.WithLanes(Math.Max(1, run.Tags.LanesForward), Math.Max(1, run.Tags.LanesBackward)),
                    };
                    opened++;
                }
            }

            report.Change("one-way road pieces made two-way, as vehicles could not otherwise get both to and from them", opened);
        }

        // Ways closed to cars, or lost at the edge, can leave roads that can't be driven between.
        private void NotePartsForVehicles()
        {
            var roads = _runs.Where(run => run.Tags.Kind == RoadKind.Road).ToList();
            List<double> lengths = PartsOf(roads).Lengths;
            if (lengths.Count > 1)
            {
                report.Note(FormattableString.Invariant(
                    $"separate parts for vehicles, the largest having {100 * lengths.Max() / lengths.Sum():0}% of the road length"), lengths.Count);
            }
        }

        public MapData ToMap(LandData land)
        {
            var nodes = new List<NodeData>();
            var index = new Dictionary<Vertex, int>();
            var roadEnds = new Dictionary<Vertex, int>();
            var marked = new List<Vertex>();
            int NodeOf(Vertex vertex)
            {
                if (!index.TryGetValue(vertex, out int at))
                {
                    index[vertex] = at = nodes.Count;
                    nodes.Add(new NodeData(new Point3(vertex.X, vertex.Y, vertex.Z)));
                    if (vertex.Crossing is not null)
                    {
                        marked.Add(vertex);
                    }
                }

                return at;
            }

            var segments = new List<SegmentData>();
            foreach (Run run in _runs)
            {
                if (run.Tags.Kind == RoadKind.Road)
                {
                    foreach (Vertex end in (Vertex[])[run.Points[0], run.Points[^1]])
                    {
                        roadEnds[end] = roadEnds.GetValueOrDefault(end) + 1;
                    }
                }

                segments.Add(new SegmentData(
                    NodeOf(run.Points[0]), NodeOf(run.Points[^1]),
                    [.. Thinned(run.Points).Skip(1).SkipLast(1).Select(p => new Point3(p.X, p.Y, p.Z))])
                {
                    Kind = run.Tags.Kind,
                    Pavements = run.Tags.Pavements,
                    SpeedLimit = run.Tags.SpeedLimit,
                    LanesForward = run.Tags.LanesForward,
                    LanesBackward = run.Tags.LanesBackward,
                });
            }

            // A junction has crossings of its own; a mark only means something between two roads.
            var crossings = marked.Where(vertex => roadEnds.GetValueOrDefault(vertex) == 2)
                .Select(vertex => new CrossingData(index[vertex], vertex.Crossing!.Value)).ToList();
            report.Note("marked crossings between junctions", crossings.Count);
            report.Drop(
                "marked crossings at junctions, road ends or on paths, where only a crossing between two roads means anything",
                marked.Count - crossings.Count);
            int At(params string[] values) => _vertices.Keys.Count(id =>
                data.Nodes.TryGetValue(id, out OsmNode? node) && IsInside(node)
                && node.Tags?.GetValueOrDefault("highway") is { } value && values.Contains(value));
            report.Drop("traffic signals at junctions and on roads (not imported yet)", At("traffic_signals"));
            report.Drop(
                "stop and give-way signs, bus stops and other points on roads (not imported yet)",
                At("stop", "give_way", "bus_stop", "mini_roundabout"));

            return new MapData(land, nodes, segments) { Crossings = crossings };
        }

        // Leaves out points within a little of the line between those kept either side.
        private static List<Vertex> Thinned(List<Vertex> points)
        {
            const double Tolerance = 0.1;

            // A point is kept at least this often, so that a long straight line costs no more than its length. No
            // way drawn by hand, and no ramp, has so many points in a straight line.
            const int Longest = 500;
            var kept = new List<Vertex> { points[0] };
            int from = 0;
            for (int i = 2; i < points.Count; i++)
            {
                for (int k = from + 1; k < i; k++)
                {
                    if (i - from > Longest || Off(points[k], points[from], points[i]) > Tolerance)
                    {
                        from = i - 1;
                        kept.Add(points[from]);
                        break;
                    }
                }
            }

            kept.Add(points[^1]);
            return kept;

            static double Off(Vertex p, Vertex a, Vertex b)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
                double square = (dx * dx) + (dy * dy) + (dz * dz);
                double t = square > 0 ? Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy) + ((p.Z - a.Z) * dz)) / square, 0, 1) : 0;
                double x = a.X + (dx * t) - p.X, y = a.Y + (dy * t) - p.Y, z = a.Z + (dz * t) - p.Z;
                return Math.Sqrt((x * x) + (y * y) + (z * z));
            }
        }
    }
}
