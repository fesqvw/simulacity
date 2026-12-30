namespace Simulacity.Core.Buildings;

/// <summary>The stable ID of a <see cref="Building"/>.</summary>
public readonly record struct BuildingId(int Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"b{Value}";
}

/// <summary>What a building is for (decision 0018).</summary>
public enum BuildingType
{
    /// <summary>Homes: where people live.</summary>
    Residential,

    /// <summary>Shops and offices: where people work and shop.</summary>
    Commercial,

    /// <summary>Factories and warehouses: where people work.</summary>
    Industrial,
}

/// <summary>
/// A building on one cell of the land grid (decision 0018). Its footprint is exactly that cell.
/// </summary>
/// <remarks>
/// Its capacity is how many people live or work there. It comes from its type unless it has its own, as buildings of
/// an imported map do (decision 0072). The numbers are placeholders until the simulation has an economy to tune them
/// against.
/// </remarks>
/// <param name="Id">The building's stable ID.</param>
/// <param name="Type">What the building is for.</param>
/// <param name="X">The column of the cell the building stands on.</param>
/// <param name="Y">The row of the cell the building stands on.</param>
public sealed record Building(BuildingId Id, BuildingType Type, int X, int Y)
{
    /// <summary>How many people live in a residential building.</summary>
    public const int ResidentialResidents = 20;

    /// <summary>How many people work in a commercial building.</summary>
    public const int CommercialJobs = 10;

    /// <summary>How many people work in an industrial building.</summary>
    public const int IndustrialJobs = 15;

    /// <summary>The most people a building can have of its own.</summary>
    public const int MaxCapacity = 10_000;

    /// <summary>
    /// How many residents or jobs this building has, if it isn't the usual number for its type: 1 to
    /// <see cref="MaxCapacity"/>.
    /// </summary>
    public int? Capacity { get; init; }

    /// <summary>How many people live here: 20 in a residential building unless it says, and none in the others.</summary>
    public int Residents => Type == BuildingType.Residential ? Capacity ?? ResidentialResidents : 0;

    /// <summary>
    /// How many people work here: 10 in a commercial building and 15 in an industrial one unless it says, and none in
    /// a home.
    /// </summary>
    public int Jobs => Type switch
    {
        BuildingType.Commercial => Capacity ?? CommercialJobs,
        BuildingType.Industrial => Capacity ?? IndustrialJobs,
        _ => 0,
    };
}
