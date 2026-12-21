using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>Buildings in the world, and the rules that tie them to land and roads (decision 0018). The map is 10 × 10 cells of 10 m.</summary>
public class BuildingTests
{
    private readonly World _world = new(new LandGrid(10, 10, 10));

    private NodeId Node(double x, double y, double z = 0) => _world.Roads.AddNode(new Point3(x, y, z)).Id;

    private RoadAddition Road(Point3 from, Point3 to) => _world.AddRoad(Node(from.X, from.Y, from.Z), Node(to.X, to.Y, to.Z));

    [Fact]
    public void Buildings_get_sequential_ids_and_keep_their_type_and_cell()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 1, 2);
        Building shop = _world.AddBuilding(BuildingType.Commercial, 3, 4);

        Assert.Equal((new BuildingId(1), BuildingType.Residential, 1, 2), (home.Id, home.Type, home.X, home.Y));
        Assert.Equal((new BuildingId(2), BuildingType.Commercial, 3, 4), (shop.Id, shop.Type, shop.X, shop.Y));
        Assert.Equal("b2", shop.Id.ToString());
        Assert.Equal([home, shop], _world.Buildings.All.OrderBy(building => building.Id.Value));
        Assert.Same(shop, _world.Buildings.Get(shop.Id));
        Assert.True(_world.Buildings.TryGetAt(1, 2, out Building? found));
        Assert.Same(home, found);
        Assert.False(_world.Buildings.TryGetAt(2, 2, out _));
    }

    [Fact]
    public void Homes_hold_residents_and_the_other_buildings_hold_jobs()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 0, 0);
        Building shop = _world.AddBuilding(BuildingType.Commercial, 1, 0);
        Building factory = _world.AddBuilding(BuildingType.Industrial, 2, 0);

        Assert.Equal((Building.ResidentialResidents, 0), (home.Residents, home.Jobs));
        Assert.Equal((0, Building.CommercialJobs), (shop.Residents, shop.Jobs));
        Assert.Equal((0, Building.IndustrialJobs), (factory.Residents, factory.Jobs));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(10, 0)]
    [InlineData(0, 10)]
    public void A_cell_outside_the_grid_is_refused(int x, int y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _world.AddBuilding(BuildingType.Residential, x, y));
        Assert.Empty(_world.Buildings.All);
    }

    [Fact]
    public void A_type_that_does_not_exist_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _world.AddBuilding((BuildingType)99, 0, 0));
        Assert.Empty(_world.Buildings.All);
    }

    [Fact]
    public void A_water_cell_is_refused()
    {
        _world.Land[4, 4] = LandType.Water;

        ArgumentException error = Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Industrial, 4, 4));

        Assert.Contains("water", error.Message);
        Assert.Empty(_world.Buildings.All);
    }

    [Fact]
    public void A_cell_with_a_building_is_refused_until_the_building_is_removed()
    {
        Building first = _world.AddBuilding(BuildingType.Residential, 5, 5);

        ArgumentException error = Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Commercial, 5, 5));
        Assert.Contains(first.Id.ToString(), error.Message);
        Assert.Single(_world.Buildings.All);

        Assert.True(_world.RemoveBuilding(first.Id));
        Building second = _world.AddBuilding(BuildingType.Commercial, 5, 5);
        Assert.Equal(new BuildingId(2), second.Id); // IDs aren't reused.
    }

    [Fact]
    public void Removing_a_building_that_does_not_exist_says_so()
    {
        Assert.False(_world.RemoveBuilding(new BuildingId(7)));
    }

    [Fact]
    public void A_cell_with_a_ground_road_through_it_is_refused()
    {
        Road(new Point3(0, 15, 0), new Point3(100, 15, 0)); // Along the middle of the second row.

        ArgumentException error = Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Residential, 3, 1));

        Assert.Contains("s1", error.Message);
        Assert.Empty(_world.Buildings.All);
        _world.AddBuilding(BuildingType.Residential, 3, 0); // The row beside it is free.
        _world.AddBuilding(BuildingType.Residential, 3, 2);
    }

    [Fact]
    public void A_road_along_a_cells_edge_or_through_its_corner_does_not_block_it()
    {
        Road(new Point3(0, 10, 0), new Point3(100, 10, 0)); // On the edge between rows 0 and 1.
        Road(new Point3(60, 60, 0), new Point3(80, 80, 0)); // A diagonal that only touches the corner of cell (7, 6).

        _world.AddBuilding(BuildingType.Residential, 3, 0);
        _world.AddBuilding(BuildingType.Residential, 3, 1);
        _world.AddBuilding(BuildingType.Commercial, 7, 6);
        Assert.Throws<ArgumentException>(() => _world.AddBuilding(BuildingType.Commercial, 6, 6)); // The diagonal runs through this one.
    }

    [Fact]
    public void A_bridge_over_a_cell_and_a_tunnel_under_it_do_not_block_it()
    {
        Road(new Point3(0, 15, 8), new Point3(100, 15, 8)); // 8 m over flat ground: a bridge.
        Road(new Point3(0, 35, -8), new Point3(100, 35, -8)); // A tunnel.

        _world.AddBuilding(BuildingType.Residential, 4, 1);
        _world.AddBuilding(BuildingType.Industrial, 4, 3);
    }

    [Fact]
    public void A_road_through_a_building_is_refused_and_changes_nothing()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 3, 1);
        NodeId from = Node(0, 15), to = Node(100, 15);

        ArgumentException error = Assert.Throws<ArgumentException>(() => _world.AddRoad(from, to));

        Assert.Contains(home.Id.ToString(), error.Message);
        Assert.Empty(_world.Roads.Segments);
        Assert.Equal(2, _world.Roads.Nodes.Count);
    }

    [Fact]
    public void A_road_can_pass_beside_a_building_or_over_it_on_a_bridge()
    {
        _world.AddBuilding(BuildingType.Residential, 3, 1);

        Road(new Point3(0, 10, 0), new Point3(100, 10, 0));
        Road(new Point3(0, 15, 8), new Point3(100, 15, 8));
        Road(new Point3(0, 20, 0), new Point3(100, 20, 0));

        Assert.Equal(3, _world.Roads.Segments.Count);
    }

    [Fact]
    public void A_curved_road_through_a_building_is_refused()
    {
        _world.AddBuilding(BuildingType.Commercial, 5, 5);
        NodeId from = Node(0, 0), to = Node(100, 0);

        // Dips up from the south edge through cell (5, 5).
        Assert.Throws<ArgumentException>(() =>
            _world.AddRoad(from, to, new PolylineShape([new Point3(55, 55, 0)])));
        Assert.Empty(_world.Roads.Segments);
    }

    [Fact]
    public void Painting_water_under_a_building_is_refused_and_reverts()
    {
        _world.AddBuilding(BuildingType.Residential, 5, 5);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _world.SetLand(3, 3, 6, 6, LandType.Water));

        Assert.Contains("b1", error.Message);
        for (int y = 3; y <= 6; y++)
        {
            for (int x = 3; x <= 6; x++)
            {
                Assert.Equal(LandType.Ground, _world.Land[x, y]);
            }
        }
    }

    [Fact]
    public void Painting_water_next_to_a_building_is_fine()
    {
        _world.AddBuilding(BuildingType.Residential, 5, 5);

        _world.SetLand(6, 5, 8, 5, LandType.Water);
        _world.SetLand(5, 5, 5, 5, LandType.Ground);

        Assert.Equal(LandType.Water, _world.Land[6, 5]);
    }

    [Fact]
    public void Lowering_the_ground_so_a_bridge_meets_a_building_is_refused_and_reverts()
    {
        _world.AddBuilding(BuildingType.Residential, 4, 1);
        Road(new Point3(0, 15, 8), new Point3(100, 15, 8)); // A bridge over the building.
        (int, int, double)[] corners = [(4, 1, 8), (5, 1, 8), (4, 2, 8), (5, 2, 8)]; // A plateau as high as the deck.

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _world.SetCornerElevations(corners));

        Assert.Contains("b1", error.Message);
        Assert.Equal(0, _world.Land.GetCornerElevation(4, 1));
        Assert.Equal(0, _world.Land.GetCornerElevation(5, 2));
    }

    [Fact]
    public void Changing_the_ground_away_from_a_building_is_fine()
    {
        _world.AddBuilding(BuildingType.Residential, 4, 1);
        Road(new Point3(0, 15, 8), new Point3(100, 15, 8));

        _world.SetCornerElevation(8, 8, 5);
        _world.SetCornerElevation(4, 1, 3); // Under the deck, but still more than 1 m below it.

        Assert.Equal(3, _world.Land.GetCornerElevation(4, 1));
    }

    [Fact]
    public void A_building_opens_onto_the_nearest_ground_node_in_range()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 2, 2); // Its middle is (25, 25).
        NodeId near = Node(25, 40), far = Node(25, 90);
        _world.AddRoad(near, far);

        Assert.Equal(near, _world.AccessNodeOf(home.Id, 100));
        Assert.Equal(near, _world.AccessNodeOf(home.Id, 15)); // Exactly 15 m away.
        Assert.Null(_world.AccessNodeOf(home.Id, 14.9));
    }

    [Fact]
    public void Nodes_on_bridges_and_nodes_without_roads_are_not_access_points()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 2, 2);
        Node(25, 30); // Right beside it, but nothing is joined to it.
        Road(new Point3(25, 35, 8), new Point3(95, 35, 8)); // Nodes on a bridge deck.
        Assert.Null(_world.AccessNodeOf(home.Id, 100));

        NodeId street = Node(25, 60);
        _world.AddRoad(street, Node(95, 60));

        Assert.Equal(street, _world.AccessNodeOf(home.Id, 100));
    }

    [Fact]
    public void Equally_near_nodes_go_to_the_lowest_id()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 2, 2);
        NodeId west = Node(15, 25), east = Node(35, 25);
        _world.AddRoad(west, Node(15, 90));
        _world.AddRoad(east, Node(35, 90));

        Assert.Equal(west, _world.AccessNodeOf(home.Id, 50));
    }

    [Fact]
    public void Access_follows_the_roads_and_is_not_stored()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 2, 2);
        Assert.Null(_world.AccessNodeOf(home.Id, 100));

        RoadAddition road = Road(new Point3(25, 40, 0), new Point3(25, 90, 0));
        Assert.NotNull(_world.AccessNodeOf(home.Id, 100));

        _world.Roads.RemoveSegment(road.Segments[0].Id);
        Assert.Null(_world.AccessNodeOf(home.Id, 100));
    }

    [Fact]
    public void Access_for_an_unknown_building_or_a_bad_distance_is_refused()
    {
        Building home = _world.AddBuilding(BuildingType.Residential, 2, 2);

        Assert.Throws<KeyNotFoundException>(() => _world.AccessNodeOf(new BuildingId(9), 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => _world.AccessNodeOf(home.Id, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _world.AccessNodeOf(home.Id, double.NaN));
    }
}
