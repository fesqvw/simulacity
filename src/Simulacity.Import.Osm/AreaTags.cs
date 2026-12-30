using System.Globalization;
using Simulacity.Core.Buildings;

namespace Simulacity.Import.Osm;

/// <summary>What the tags of an area or a waterway make of it (decision 0072).</summary>
internal static class AreaTags
{
    // Buildings that are nobody's home or workplace.
    private static readonly HashSet<string> Outbuildings = new(StringComparer.Ordinal)
    {
        "no", "bicycle_parking", "bunker", "carport", "collapsed", "construction", "container", "garage", "garages",
        "greenhouse", "hut", "kiosk", "proposed", "roof", "ruins", "service", "shed", "static_caravan", "tank",
        "toilets", "transformer_tower",
    };

    private static readonly HashSet<string> Homes = new(StringComparer.Ordinal)
    {
        "apartments", "bungalow", "cabin", "detached", "dormitory", "farm", "house", "houseboat", "residential",
        "semidetached_house", "terrace",
    };

    private static readonly HashSet<string> Workplaces = new(StringComparer.Ordinal)
    {
        "cathedral", "chapel", "church", "civic", "college", "commercial", "government", "hospital", "hotel",
        "kindergarten", "mosque", "museum", "office", "public", "retail", "school", "sports_centre", "sports_hall",
        "stadium", "supermarket", "synagogue", "temple", "theatre", "train_station", "transportation", "university",
    };

    private static readonly HashSet<string> Industry = new(StringComparer.Ordinal)
    {
        "barn", "cowshed", "factory", "farm_auxiliary", "hangar", "industrial", "manufacture", "stable", "sty", "warehouse",
    };

    /// <summary>Whether an area is open water.</summary>
    public static bool IsWater(IReadOnlyDictionary<string, string> tags) =>
        (tags.GetValueOrDefault("natural") == "water" || tags.GetValueOrDefault("waterway") is "riverbank" or "dock"
            || tags.GetValueOrDefault("landuse") == "reservoir")
        && !IsHidden(tags);

    /// <summary>Whether a way is a line along a waterway, rather than an area.</summary>
    public static bool IsWaterway(IReadOnlyDictionary<string, string> tags) =>
        tags.GetValueOrDefault("waterway") is "river" or "canal" or "stream" or "ditch" or "drain";

    /// <summary>
    /// How wide the water along a waterway is taken to be, in metres, or <see langword="null"/> if it isn't imported:
    /// underground, or a kind that is usually narrower than a cell and says no width.
    /// </summary>
    public static double? WidthOf(IReadOnlyDictionary<string, string> tags)
    {
        if (!IsWaterway(tags) || IsHidden(tags) || tags.GetValueOrDefault("intermittent") == "yes")
        {
            return null;
        }

        string? text = tags.GetValueOrDefault("width");
        if (text is not null && text.EndsWith(" m", StringComparison.Ordinal))
        {
            text = text[..^2];
        }

        if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double width)
            && width is > 0 and <= 1000)
        {
            return width;
        }

        return tags["waterway"] switch { "river" => 20, "canal" => 12, _ => null };
    }

    private static bool IsHidden(IReadOnlyDictionary<string, string> tags) =>
        tags.GetValueOrDefault("tunnel") is not (null or "no")
        || tags.GetValueOrDefault("covered") == "yes"
        || tags.GetValueOrDefault("location") == "underground";

    /// <summary>Whether an area is a building, of any kind.</summary>
    public static bool IsBuilding(IReadOnlyDictionary<string, string> tags) =>
        tags.TryGetValue("building", out string? value) && value != "no";

    /// <summary>Whether a building is one nobody lives or works in.</summary>
    public static bool IsOutbuilding(IReadOnlyDictionary<string, string> tags) =>
        Outbuildings.Contains(tags["building"]) || tags.GetValueOrDefault("location") == "underground";

    /// <summary>What a building's own tags say it is for, or <see langword="null"/> if they don't.</summary>
    public static BuildingType? TypeOf(IReadOnlyDictionary<string, string> tags)
    {
        string kind = tags["building"];
        if (Industry.Contains(kind))
        {
            return BuildingType.Industrial;
        }

        if (Workplaces.Contains(kind))
        {
            return BuildingType.Commercial;
        }

        if (Homes.Contains(kind))
        {
            return BuildingType.Residential;
        }

        return tags.ContainsKey("shop") || tags.ContainsKey("office")
            || tags.GetValueOrDefault("amenity") is not (null or "parking" or "bicycle_parking" or "shelter")
            ? BuildingType.Commercial : null;
    }

    /// <summary>The building type a land use area suggests, or <see langword="null"/>.</summary>
    public static BuildingType? LandUse(IReadOnlyDictionary<string, string> tags) => tags.GetValueOrDefault("landuse") switch
    {
        "residential" => BuildingType.Residential,
        "commercial" or "retail" => BuildingType.Commercial,
        "industrial" => BuildingType.Industrial,
        _ => null,
    };
}
