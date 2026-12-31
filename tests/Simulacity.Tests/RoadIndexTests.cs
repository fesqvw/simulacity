using System.Diagnostics;
using System.Globalization;
using System.Text;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Decision 0016: the spatial index gives the same results as checking every segment.</summary>
[Collection(TimingCollection.Name)]
public class RoadIndexTests
{
    [Theory]
    [InlineData(1, false, 10)]
    [InlineData(2, false, 32)]
    [InlineData(3, true, 10)]
    [InlineData(4, true, 32)]
    [InlineData(5, true, 3)]
    public void Indexed_and_brute_force_networks_stay_identical_on_random_roads(int seed, bool onGrid, double cellSize)
    {
        var random = new Random(seed);
        var indexed = new RoadNetwork(useSpatialIndex: true, cellSize);
        var brute = new RoadNetwork(useSpatialIndex: false);
        var nodeIds = new List<NodeId>();
        int accepted = 0;

        for (int n = 0; n < (onGrid ? 250 : 70); n++)
        {
            // Mostly fresh nodes, sometimes an existing one, so roads share ends and meet at nodes.
            NodeId start = PickNode(random, onGrid, indexed, brute, nodeIds);
            NodeId end = PickNode(random, onGrid, indexed, brute, nodeIds);
            if (start == end)
            {
                continue;
            }

            var shape = new PolylineShape(Enumerable.Range(0, random.Next(0, 4)).Select(_ => RandomPoint(random, onGrid)));

            string fromIndex = Try(() => indexed.AddRoad(start, end, shape));
            string fromBrute = Try(() => brute.AddRoad(start, end, shape));

            Assert.Equal(fromBrute, fromIndex);
            if (!fromIndex.StartsWith("refused", StringComparison.Ordinal))
            {
                accepted++;
            }
        }

        Assert.Equal(Describe(brute), Describe(indexed));
        Assert.True(accepted > 40, $"Only {accepted} roads were accepted, so the test says little.");
        Assert.True(brute.Segments.Count > accepted, "Some roads should have met others and been split.");
    }

    [Fact]
    public void Removing_segments_keeps_the_index_in_step()
    {
        var indexed = new RoadNetwork(useSpatialIndex: true, cellSize: 10);
        var brute = new RoadNetwork(useSpatialIndex: false);
        var random = new Random(7);
        var nodeIds = new List<NodeId>();
        for (int n = 0; n < 150; n++)
        {
            NodeId start = PickNode(random, true, indexed, brute, nodeIds);
            NodeId end = PickNode(random, true, indexed, brute, nodeIds);
            if (start == end)
            {
                continue;
            }

            string fromIndex = Try(() => indexed.AddRoad(start, end));
            string fromBrute = Try(() => brute.AddRoad(start, end));
            Assert.Equal(fromBrute, fromIndex);

            if (n % 5 == 4)
            {
                SegmentId victim = brute.Segments.OrderBy(segment => segment.Id.Value).ElementAt(random.Next(brute.Segments.Count)).Id;
                Assert.True(brute.RemoveSegment(victim));
                Assert.True(indexed.RemoveSegment(victim));
            }
        }

        Assert.Equal(Describe(brute), Describe(indexed));
    }

    [Fact]
    public void Find_node_agrees_with_checking_every_node()
    {
        var roads = new RoadNetwork();
        var random = new Random(11);
        for (int n = 0; n < 500; n++)
        {
            roads.AddNode(new Point3(random.Next(0, 40), random.Next(0, 40), random.Next(0, 3)));
        }

        for (int n = 0; n < 2000; n++)
        {
            // Mostly near a grid point, to land within the snap distance of nodes, sometimes right on one.
            var position = new Point3(
                random.Next(0, 40) + ((random.NextDouble() - 0.5) * 0.03),
                random.Next(0, 40) + ((random.NextDouble() - 0.5) * 0.03),
                random.Next(0, 3) + ((random.NextDouble() - 0.5) * 3));

            RoadNode? expected = roads.Nodes
                .OrderBy(node => node.Id.Value)
                .FirstOrDefault(node =>
                    Math.Sqrt(Math.Pow(node.Position.X - position.X, 2) + Math.Pow(node.Position.Y - position.Y, 2)) <= RoadNetwork.SnapDistance
                    && Math.Abs(node.Position.Z - position.Z) <= RoadNetwork.MeetingHeightTolerance);

            bool found = roads.TryFindNode(position, out RoadNode? actual);
            Assert.Equal(expected is not null, found);
            Assert.Equal(expected?.Id, actual?.Id);
        }
    }

    [Fact]
    public void A_removed_node_is_no_longer_found()
    {
        var roads = new RoadNetwork();
        RoadNode node = roads.AddNode(new Point3(5, 5, 0));
        Assert.True(roads.TryFindNode(new Point3(5, 5, 0), out _));

        roads.RemoveNode(node.Id);

        Assert.False(roads.TryFindNode(new Point3(5, 5, 0), out _));
    }

    [Fact]
    public void A_query_only_returns_segments_near_it_however_many_there_are()
    {
        var grid = new SegmentGrid();
        for (int i = 0; i < 5000; i++)
        {
            double x = (i % 100) * 50, y = (i / 100) * 50;
            grid.Add(new SegmentId(i + 1), [new Point3(x, y, 0), new Point3(x + 30, y + 10, 0)]);
        }

        HashSet<SegmentId>? near = grid.Candidates([new Point3(1000, 1000, 0), new Point3(1040, 1020, 0)]);

        Assert.NotNull(near);
        Assert.InRange(near.Count, 1, 20);
    }

    [Fact]
    public void Very_long_and_far_away_segments_are_still_found()
    {
        var roads = new RoadNetwork(useSpatialIndex: true, cellSize: 50);
        NodeId a = roads.AddNode(new Point3(-2e5, 0, 0)).Id, b = roads.AddNode(new Point3(2e5, 7e4, 0)).Id;
        SegmentId longRoad = Assert.Single(roads.AddRoad(a, b).Segments).Id;
        NodeId c = roads.AddNode(new Point3(0, 34000, 0)).Id, d = roads.AddNode(new Point3(0, 36000, 0)).Id;

        RoadAddition addition = roads.AddRoad(c, d);

        Assert.Equal(longRoad, Assert.Single(addition.Splits).Removed);
        Assert.Single(addition.NewNodes);
    }

    [Fact]
    public void Thousands_of_roads_can_be_added_quickly()
    {
        var roads = new RoadNetwork();
        var random = new Random(99);
        var stopwatch = Stopwatch.StartNew();
        int added = 0;
        while (added < 6000)
        {
            double x = random.NextDouble() * 6000, y = random.NextDouble() * 6000;
            double angle = random.NextDouble() * Math.PI * 2, length = 20 + (random.NextDouble() * 60);
            NodeId start = roads.AddNode(new Point3(x, y, 0)).Id;
            NodeId end = roads.AddNode(new Point3(x + (Math.Cos(angle) * length), y + (Math.Sin(angle) * length), 0)).Id;
            try
            {
                roads.AddRoad(start, end);
                added++;
            }
            catch (ArgumentException)
            {
                // Two random roads can lie along each other.
            }
        }

        stopwatch.Stop();
        Assert.True(roads.Segments.Count >= 6000);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Adding {added} roads took {stopwatch.Elapsed}.");
    }

    private static NodeId PickNode(Random random, bool onGrid, RoadNetwork indexed, RoadNetwork brute, List<NodeId> nodeIds)
    {
        if (nodeIds.Count > 0 && random.Next(4) == 0)
        {
            return nodeIds[random.Next(nodeIds.Count)];
        }

        Point3 point = RandomPoint(random, onGrid);
        NodeId id = indexed.AddNode(point).Id;
        Assert.Equal(id, brute.AddNode(point).Id);
        nodeIds.Add(id);
        return id;
    }

    // Grid points make roads touch, line up and share ends. Other points make plain crossings.
    private static Point3 RandomPoint(Random random, bool onGrid) =>
        onGrid
            ? new Point3(random.Next(0, 11) * 10, random.Next(0, 11) * 10, random.Next(0, 3) * 0.6)
            : new Point3(random.NextDouble() * 400, random.NextDouble() * 400, random.Next(0, 3) * 0.6);

    /// <summary>The result of an addition, or why it was refused, as text, so two networks can be compared.</summary>
    private static string Try(Func<RoadAddition> add)
    {
        try
        {
            RoadAddition addition = add();
            var text = new StringBuilder("added");
            text.Append(CultureInfo.InvariantCulture, $" segments=[{string.Join(",", addition.Segments.Select(s => s.Id))}]");
            text.Append(CultureInfo.InvariantCulture, $" splits=[{string.Join(",", addition.Splits.Select(s => $"{s.Removed}->{string.Join("+", s.Pieces.Select(p => p.Id))}"))}]");
            text.Append(CultureInfo.InvariantCulture, $" nodes=[{string.Join(",", addition.NewNodes.Select(n => $"{n.Id}@{n.Position}"))}]");
            return text.ToString();
        }
        catch (ArgumentException exception)
        {
            return "refused: " + exception.Message;
        }
    }

    private static string Describe(RoadNetwork roads)
    {
        var text = new StringBuilder();
        foreach (RoadNode node in roads.Nodes.OrderBy(node => node.Id.Value))
        {
            text.Append(CultureInfo.InvariantCulture, $"{node.Id}@{node.Position}:{string.Join(",", roads.SegmentsAt(node.Id))}").AppendLine();
        }

        foreach (RoadSegment segment in roads.Segments.OrderBy(segment => segment.Id.Value))
        {
            text.Append(CultureInfo.InvariantCulture, $"{segment.Id} {segment.Start}-{segment.End} {string.Join(" ", roads.PolylineOf(segment.Id))}").AppendLine();
        }

        return text.ToString();
    }
}
