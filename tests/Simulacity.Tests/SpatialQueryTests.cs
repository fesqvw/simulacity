using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Tests;

/// <summary>Decision 0016: the other searches that use the spatial index give the same results as checking everything.</summary>
public class SpatialQueryTests
{
    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 2000)]
    [InlineData(3, 20000)]
    public void FindNearestNode_matches_a_scan_of_every_node(int seed, int spread)
    {
        var random = new Random(seed);
        var roads = new RoadNetwork();

        // Whole tens, so there are plenty of ties and nodes in the same place, plus a few very far out.
        Point3 Place() => new(random.Next(-spread / 10, spread / 10) * 10, random.Next(-spread / 10, spread / 10) * 10, random.Next(3));
        for (int n = 0; n < 300; n++)
        {
            roads.AddNode(Place());
        }

        roads.AddNode(new Point3(2e9, 0, 0));
        roads.AddNode(new Point3(-3e12, 5, 0));
        foreach (RoadNode node in roads.Nodes.Where(node => node.Id.Value % 7 == 0).ToList())
        {
            roads.RemoveNode(node.Id);
        }

        for (int query = 0; query < 500; query++)
        {
            Point3 at = query % 50 == 0 ? new Point3(3e9, -1e6, 0) : Place();
            double limit = random.Next(4) switch { 0 => double.PositiveInfinity, 1 => 0, _ => random.Next(spread / 5) * 5 };
            NodeId? expected = roads.Nodes
                .Select(node => (node.Id, Squared: Square(node.Position.X - at.X) + Square(node.Position.Y - at.Y)))
                .Where(node => node.Squared <= limit * limit)
                .OrderBy(node => node.Squared).ThenBy(node => node.Id.Value)
                .Select(node => (NodeId?)node.Id)
                .FirstOrDefault();

            Assert.Equal(expected, Router.FindNearestNode(roads, at, limit));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Building_searches_match_a_scan_of_everything(int seed)
    {
        var random = new Random(seed);
        var world = new World(new LandGrid(40, 40, 10));
        LandGrid land = world.Land;
        for (int n = 0; n < 60; n++)
        {
            land.SetCornerElevation(random.Next(41), random.Next(41), random.Next(-4, 5));
        }

        // Roads of all sorts, added directly so that many run through buildings. Some are off the map.
        Point3 Place() => new(random.Next(-10, 90) * 5, random.Next(-10, 90) * 5, random.Next(4) == 0 ? 8 : 0);
        var lines = new List<IReadOnlyList<Point3>>();
        for (int n = 0; n < 40; n++)
        {
            RoadNode start = world.Roads.AddNode(Place());
            Point3 end = random.Next(3) == 0 ? start.Position with { X = start.Position.X + 25 } : Place();
            var shape = new PolylineShape(Enumerable.Range(0, random.Next(3)).Select(_ => Place()));
            RoadSegment segment = world.Roads.AddSegment(start.Id, world.Roads.AddNode(end).Id, shape);
            lines.Add(world.Roads.PolylineOf(segment.Id));
        }

        for (int n = 0; n < 200; n++)
        {
            world.Roads.AddNode(Place()); // No road, so never an access node.
        }

        for (int n = 0; n < 400; n++)
        {
            int x = random.Next(40), y = random.Next(40);
            if (!world.Buildings.TryGetAt(x, y, out _))
            {
                world.Buildings.Add(BuildingType.Residential, x, y);
            }
        }

        List<Building> buildings = [.. world.Buildings.All.OrderBy(building => building.Id.Value)];
        foreach (IReadOnlyList<Point3> line in lines)
        {
            Assert.Equal(
                buildings.Where(b => BuildingRules.RunsThroughCellAtGround(land, line, b.X, b.Y)),
                BuildingRules.BuildingsAlong(land, world.Buildings, line)
                    .Where(b => BuildingRules.RunsThroughCellAtGround(land, line, b.X, b.Y)));
        }

        for (int y = 0; y < 40; y++)
        {
            for (int x = 0; x < 40; x++)
            {
                SegmentId? expected = world.Roads.Segments
                    .OrderBy(segment => segment.Id.Value)
                    .Where(segment => BuildingRules.RunsThroughCellAtGround(land, world.Roads.PolylineOf(segment.Id), x, y))
                    .Select(segment => (SegmentId?)segment.Id)
                    .FirstOrDefault();

                Assert.Equal(
                    expected, BuildingRules.TryFindRoadThroughCell(land, world.Roads, x, y, out SegmentId found) ? found : null);
            }
        }

        foreach (Building building in buildings)
        {
            double limit = random.Next(3) == 0 ? double.MaxValue : random.Next(12) * 5;
            double centreX = (building.X + 0.5) * 10, centreY = (building.Y + 0.5) * 10;
            NodeId? expected = world.Roads.Nodes
                .Where(node => world.Roads.SegmentsAt(node.Id).Count > 0
                    && RoadProfile.LevelAt(land, node.Position) == RoadLevel.Ground)
                .Select(node => (node.Id, Distance: Math.Sqrt(Square(node.Position.X - centreX) + Square(node.Position.Y - centreY))))
                .Where(node => node.Distance <= limit)
                .OrderBy(node => node.Distance).ThenBy(node => node.Id.Value)
                .Select(node => (NodeId?)node.Id)
                .FirstOrDefault();

            Assert.Equal(expected, world.AccessNodeOf(building.Id, limit));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Land_and_height_changes_are_refused_as_by_a_scan_of_every_road(int seed)
    {
        var random = new Random(seed);
        var world = new World(new LandGrid(60, 60, 10));
        Point3 Place() => new(random.Next(120) * 5, random.Next(120) * 5, random.Next(4) == 0 ? 3 : 0);
        for (int n = 0; n < 25; n++)
        {
            try
            {
                world.AddRoad(world.Roads.AddNode(Place()).Id, world.Roads.AddNode(Place()).Id);
            }
            catch (ArgumentException)
            {
                // Overlapping or too close to another road. Those that fit are enough.
            }
        }

        int refused = 0;
        for (int n = 0; n < 400; n++)
        {
            // Try the change on a copy of the land first, and check every road against it.
            LandGrid copy = Copy(world.Land);
            Action change;
            if (n % 2 == 0)
            {
                int x1 = random.Next(60), y1 = random.Next(60);
                int x2 = Math.Min(59, x1 + random.Next(3)), y2 = Math.Min(59, y1 + random.Next(3));
                LandType type = random.Next(3) == 0 ? LandType.Ground : LandType.Water;
                for (int y = y1; y <= y2; y++)
                {
                    for (int x = x1; x <= x2; x++)
                    {
                        copy[x, y] = type;
                    }
                }

                change = () => world.SetLand(x1, y1, x2, y2, type);
            }
            else
            {
                (int, int, double)[] corners =
                    [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => (random.Next(61), random.Next(61), (double)random.Next(-4, 5)))];
                foreach ((int i, int j, double elevation) in corners)
                {
                    copy.SetCornerElevation(i, j, elevation);
                }

                change = () => world.SetCornerElevations(corners);
            }

            SegmentId? expected = world.Roads.Segments
                .OrderBy(segment => segment.Id.Value)
                .Where(segment => RoadProfile.TryFindGroundLevelWater(copy, world.Roads.PolylineOf(segment.Id), out _))
                .Select(segment => (SegmentId?)segment.Id)
                .FirstOrDefault();

            if (expected is null)
            {
                change();
            }
            else
            {
                refused++;
                Assert.StartsWith($"Road {expected} would", Assert.Throws<InvalidOperationException>(change).Message);
            }
        }

        Assert.InRange(refused, 20, 380);
    }

    private static LandGrid Copy(LandGrid land)
    {
        var copy = new LandGrid(land.Width, land.Height, land.CellSize);
        for (int y = 0; y <= land.Height; y++)
        {
            for (int x = 0; x <= land.Width; x++)
            {
                copy.SetCornerElevation(x, y, land.GetCornerElevation(x, y));
                if (land.Contains(x, y))
                {
                    copy[x, y] = land[x, y];
                }
            }
        }

        return copy;
    }

    private static double Square(double value) => value * value;
}
