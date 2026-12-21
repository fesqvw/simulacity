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
/// Its capacity comes from its type, and later phases use it to route people between homes and jobs.
/// The numbers are placeholders until the simulation has an economy to tune them against.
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

    /// <summary>How many people live here: 20 in a residential building, and none in the others.</summary>
    public int Residents => Type == BuildingType.Residential ? ResidentialResidents : 0;

    /// <summary>How many people work here: 10 in a commercial building, 15 in an industrial one, and none in a home.</summary>
    public int Jobs => Type switch
    {
        BuildingType.Commercial => CommercialJobs,
        BuildingType.Industrial => IndustrialJobs,
        _ => 0,
    };
}
