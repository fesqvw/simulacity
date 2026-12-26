using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary><see cref="World.Version"/> goes up on every way of changing the world (decision 0026).</summary>
public class WorldVersionTests
{
    private readonly World _world = new(new LandGrid(20, 20, 10));

    private void Bumps(Action change)
    {
        long before = _world.Version;
        change();
        Assert.True(_world.Version > before);
    }

    private void DoesNotBump(Action change)
    {
        long before = _world.Version;
        change();
        Assert.Equal(before, _world.Version);
    }

    [Fact]
    public void Every_road_change_bumps_it()
    {
        NodeId a = default, b = default;
        Bumps(() => a = _world.Roads.AddNode(new Point3(0, 0, 0)).Id);
        b = _world.Roads.AddNode(new Point3(100, 0, 0)).Id;
        SegmentId road = default;
        Bumps(() => road = _world.AddRoad(a, b).Segments[0].Id);
        Bumps(() => _world.Roads.SetSpeedLimit(road, 10));
        DoesNotBump(() => _world.Roads.SetSpeedLimit(road, 10));
        Bumps(() => _world.Roads.SetSpeedLimit(road, null));
        Bumps(() => _world.Roads.RemoveSegment(road));
        DoesNotBump(() => _world.Roads.RemoveSegment(road));
        Bumps(() => road = _world.Roads.AddSegment(a, b).Id);
        _world.Roads.RemoveSegment(road);
        Bumps(() => _world.Roads.RemoveNode(a));
        DoesNotBump(() => _world.Roads.RemoveNode(a));
    }

    [Fact]
    public void Every_land_and_elevation_change_bumps_it()
    {
        Bumps(() => _world.SetLand(0, 0, 1, 1, LandType.Water));
        DoesNotBump(() => _world.SetLand(0, 0, 1, 1, LandType.Water));
        Bumps(() => _world.Land[5, 5] = LandType.Water);
        Bumps(() => _world.SetCornerElevation(3, 3, 5));
        DoesNotBump(() => _world.SetCornerElevation(3, 3, 5));
        Bumps(() => _world.SetCornerElevations([(4, 4, 2.0), (5, 4, 2.0)]));
        Bumps(() => _world.Land.SetCornerElevation(4, 4, 1));
    }

    [Fact]
    public void Every_building_change_bumps_it()
    {
        BuildingId id = default;
        Bumps(() => id = _world.AddBuilding(BuildingType.Residential, 1, 1).Id);
        Bumps(() => _world.RemoveBuilding(id));
        DoesNotBump(() => _world.RemoveBuilding(id));
        Bumps(() => id = _world.Buildings.Add(BuildingType.Commercial, 2, 2).Id);
        Bumps(() => _world.Buildings.Remove(id));
    }
}
