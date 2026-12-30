using System.Diagnostics.CodeAnalysis;

namespace Simulacity.Core.Buildings;

/// <summary>
/// The buildings of the city, at most one on each cell of the land grid (decision 0018).
/// </summary>
/// <remarks>
/// <see cref="Add"/> and <see cref="Remove"/> only keep the registry itself consistent. The rules
/// that involve land and roads are kept by <see cref="World.AddBuilding"/>, so go through that.
/// </remarks>
public sealed class BuildingRegistry
{
    private readonly Dictionary<BuildingId, Building> _buildings = [];
    private readonly Dictionary<(int X, int Y), Building> _byCell = [];
    private int _nextId = 1;

    /// <summary>All buildings.</summary>
    public IReadOnlyCollection<Building> All => _buildings.Values;

    /// <summary>The number of buildings.</summary>
    public int Count => _buildings.Count;

    /// <summary>Goes up every time a building is added or removed (see <see cref="World.Version"/>).</summary>
    internal long Version { get; private set; }

    /// <summary>Adds a building on a cell, skipping the rules about land and roads.</summary>
    /// <exception cref="ArgumentException">
    /// The type isn't a building type, the cell already has a building, or the capacity is out of range.
    /// </exception>
    public Building Add(BuildingType type, int x, int y, int? capacity = null)
    {
        if (capacity is < 1 or > Building.MaxCapacity)
        {
            throw new ArgumentException($"A building has room for 1 to {Building.MaxCapacity} people, not {capacity}.", nameof(capacity));
        }

        if (!Enum.IsDefined(type))
        {
            throw new ArgumentException($"{type} isn't a building type.", nameof(type));
        }

        if (_byCell.TryGetValue((x, y), out Building? existing))
        {
            throw new ArgumentException($"Cell ({x}, {y}) already has building {existing.Id}.");
        }

        var building = new Building(new BuildingId(_nextId++), type, x, y) { Capacity = capacity };
        _buildings.Add(building.Id, building);
        _byCell.Add((x, y), building);
        Version++;
        return building;
    }

    /// <summary>Removes a building. Its ID is never used again.</summary>
    /// <returns><see langword="false"/> if there was no such building.</returns>
    public bool Remove(BuildingId id)
    {
        if (!_buildings.Remove(id, out Building? building))
        {
            return false;
        }

        _byCell.Remove((building.X, building.Y));
        Version++;
        return true;
    }

    /// <summary>Whether there is a building with the given ID.</summary>
    public bool Contains(BuildingId id) => _buildings.ContainsKey(id);

    /// <summary>The building with the given ID.</summary>
    /// <exception cref="KeyNotFoundException">There is no such building.</exception>
    public Building Get(BuildingId id) =>
        _buildings.TryGetValue(id, out Building? building) ? building : throw new KeyNotFoundException($"There is no building {id}.");

    /// <summary>Finds the building on a cell.</summary>
    /// <returns><see langword="true"/> if there is one.</returns>
    public bool TryGetAt(int x, int y, [NotNullWhen(true)] out Building? building) => _byCell.TryGetValue((x, y), out building);
}
