using System.Globalization;
using Simulacity.Core.Roads;

namespace Simulacity.Import.Osm;

/// <summary>What a way becomes, decided from its tags alone (decision 0055).</summary>
/// <param name="Kind">A road or a footpath.</param>
internal sealed record WayTags(RoadKind Kind)
{
    private const double KmhToMetresPerSecond = 1 / 3.6;

    private static readonly HashSet<string> VehicleRoads = new(StringComparer.Ordinal)
    {
        "motorway", "motorway_link", "trunk", "trunk_link", "primary", "primary_link", "secondary", "secondary_link",
        "tertiary", "tertiary_link", "unclassified", "residential", "living_street", "service", "road",
    };

    private static readonly HashSet<string> Paths = new(StringComparer.Ordinal) { "footway", "path", "pedestrian", "steps", "track" };

    // Kinds people may only walk if the tags say so.
    private static readonly HashSet<string> PathsIfTagged = new(StringComparer.Ordinal) { "cycleway", "bridleway" };

    public Pavements Pavements { get; private init; } = Pavements.None;

    public double? SpeedLimit { get; private init; }

    public int LanesForward { get; private init; } = 1;

    public int LanesBackward { get; private init; } = 1;

    public WayTags WithLanes(int forward, int backward) => this with { LanesForward = forward, LanesBackward = backward };

    /// <summary>0 on the ground, above 0 on a bridge and below in a tunnel, counted in layers.</summary>
    public int Level { get; private init; }

    /// <summary>A way's kind and features, or <see langword="null"/> if it isn't imported; the report says why.</summary>
    public static WayTags? Read(IReadOnlyDictionary<string, string> tags, ImportReport report)
    {
        if (!tags.TryGetValue("highway", out string? highway))
        {
            report.Drop($"railway={tags["railway"]} (rail and trams are not imported yet)");
            return null;
        }

        if (Is(tags, "area", "yes"))
        {
            report.Drop($"highway={highway} mapped as an area (there are no squares, only paths)");
            return null;
        }

        if (Is(tags, "indoor", "yes"))
        {
            report.Drop("indoor ways, as inside stations");
            return null;
        }

        bool isRoad = VehicleRoads.Contains(highway);
        bool isPath = Paths.Contains(highway)
            || (PathsIfTagged.Contains(highway) && tags.GetValueOrDefault("foot") is "yes" or "designated" or "permissive");
        if (!isRoad && !isPath)
        {
            report.Drop(PathsIfTagged.Contains(highway)
                ? $"highway={highway} not tagged as open on foot"
                : $"highway={highway} (not a road or a path to walk on)");
            return null;
        }

        string? service = tags.GetValueOrDefault("service");
        if (highway == "service" && service is "driveway" or "parking_aisle")
        {
            report.Drop($"service={service}");
            return null;
        }

        bool motorway = highway is "motorway" or "motorway_link";
        bool walkable = !Is(tags, "foot", "no") && !motorway && !Is(tags, "motorroad", "yes");
        bool @private = tags.GetValueOrDefault("access") is "private" or "no";

        if (isPath)
        {
            string? foot = tags.GetValueOrDefault("foot");
            if (Is(tags, "foot", "no") || (@private && foot is not ("yes" or "designated" or "permissive")) || foot == "private")
            {
                report.Drop($"highway={highway} closed to people on foot");
                return null;
            }

            // Below the street in the open, as a wharf is: on flat ground it would fill the water it runs along.
            if (tags.GetValueOrDefault("layer")?.StartsWith('-') == true
                && !tags.ContainsKey("tunnel") && !tags.ContainsKey("bridge"))
            {
                report.Drop("paths below the street that are not in a tunnel, such as wharves along canals");
                return null;
            }

            return new WayTags(RoadKind.Footpath) { Level = LevelOf(tags, report) };
        }

        if (highway == "service" && tags.GetValueOrDefault("access") == "private")
        {
            report.Drop("private service roads");
            return null;
        }

        if (!CarsMayUse(tags))
        {
            if (walkable && !(@private && !(tags.GetValueOrDefault("foot") is "yes" or "designated" or "permissive")))
            {
                report.Change("roads closed to cars imported as footpaths (bus lanes among them)");
                return new WayTags(RoadKind.Footpath) { Level = LevelOf(tags, report) };
            }

            report.Drop("roads closed to cars and to people");
            return null;
        }

        if (Is(tags, "oneway", "reversible"))
        {
            report.Drop("roads whose one-way direction changes with the time of day");
            return null;
        }

        (int forward, int backward) = LanesOf(tags, highway, report);
        return new WayTags(RoadKind.Road)
        {
            Pavements = PavementsOf(tags, walkable && highway is not ("trunk" or "trunk_link"), report),
            SpeedLimit = SpeedOf(tags, highway, report),
            LanesForward = forward,
            LanesBackward = backward,
            Level = LevelOf(tags, report),
        };
    }

    private static bool Is(IReadOnlyDictionary<string, string> tags, string key, string value) =>
        tags.GetValueOrDefault(key) == value;

    // The most specific of the access tags that is there decides.
    private static bool CarsMayUse(IReadOnlyDictionary<string, string> tags)
    {
        foreach (string key in (string[])["motorcar", "motor_vehicle", "vehicle", "access"])
        {
            if (tags.TryGetValue(key, out string? value))
            {
                return value is not ("no" or "agricultural" or "forestry" or "emergency" or "psv" or "bus" or "taxi"
                    or "military" or "official" or "use_sidepath");
            }
        }

        return true;
    }

    private static Pavements PavementsOf(IReadOnlyDictionary<string, string> tags, bool byDefault, ImportReport report)
    {
        string? both = tags.GetValueOrDefault("sidewalk");
        string? left = tags.GetValueOrDefault("sidewalk:left") ?? tags.GetValueOrDefault("sidewalk:both");
        string? right = tags.GetValueOrDefault("sidewalk:right") ?? tags.GetValueOrDefault("sidewalk:both");
        if (both == "separate" || left == "separate" || right == "separate")
        {
            report.Change("roads with sidewalks mapped separately: no pavement there, the footways are imported instead");
        }

        Pavements sides = both switch
        {
            "both" or "yes" => Pavements.Both,
            "left" => Pavements.Left,
            "right" => Pavements.Right,
            "no" or "none" or "separate" => Pavements.None,
            _ => byDefault ? Pavements.Both : Pavements.None,
        };
        sides = Side(sides, Pavements.Left, left);
        return Side(sides, Pavements.Right, right);

        static Pavements Side(Pavements sides, Pavements side, string? value) => value switch
        {
            "yes" => sides | side,
            "no" or "none" or "separate" => sides & ~side,
            _ => sides,
        };
    }

    private static double? SpeedOf(IReadOnlyDictionary<string, string> tags, string highway, ImportReport report)
    {
        if (tags.TryGetValue("maxspeed", out string? text))
        {
            string[] parts = text.Split(' ');
            double factor = parts is [_, "mph"] ? 1.609344 : 1;
            if (parts.Length <= 2 && (parts.Length == 1 || parts[1] is "mph" or "km/h")
                && double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)
                && number * factor is >= 5 and <= 200)
            {
                return number * factor * KmhToMetresPerSecond;
            }

            if (text == "walk")
            {
                return 7 * KmhToMetresPerSecond;
            }

            report.Note("speed limits that could not be read (the default is used)");
        }

        // With no limit a vehicle goes at 50 km/h (decision 0022). These kinds are far from that.
        double? byClass = highway switch { "motorway" => 100, "trunk" => 80, "living_street" => 15, _ => null };
        report.Note(byClass is null
            ? "roads with no speed limit (vehicles drive at 50 km/h)"
            : "roads with no speed limit given one by their kind (motorway 100, trunk 80, living street 15)");
        return byClass * KmhToMetresPerSecond;
    }

    // Which way vehicles may go along a way: 1 in its node order only, -1 against it only, 0 both. The key most
    // particular to cars decides, and roundabouts and motorways are one-way unless a key says otherwise.
    private static int OneWayOf(IReadOnlyDictionary<string, string> tags, string highway, ImportReport report)
    {
        foreach (string key in (string[])["oneway:motorcar", "oneway:motor_vehicle", "oneway:vehicle", "oneway"])
        {
            switch (tags.GetValueOrDefault(key))
            {
                case "yes" or "1" or "true":
                    return 1;
                case "-1" or "reverse":
                    return -1;
                case "no" or "0" or "false":
                    return 0;
                case "alternating":
                    report.Change("roads where the two directions take turns, made two-way");
                    return 0;
                default:
                    continue; // Missing, or not understood.
            }
        }

        return tags.GetValueOrDefault("junction") is "roundabout" or "circular" || highway == "motorway" ? 1 : 0;
    }

    private static (int Forward, int Backward) LanesOf(IReadOnlyDictionary<string, string> tags, string highway, ImportReport report)
    {
        int oneWay = OneWayOf(tags, highway, report);
        if (new[] { "lanes", "lanes:forward", "lanes:backward" }.Any(key =>
                int.TryParse(tags.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out int stated)
                && stated > (key == "lanes" && oneWay == 0 ? 8 : 4)))
        {
            report.Change("roads with more than 4 lanes one way, given 4");
        }

        if (tags.GetValueOrDefault("junction") is "roundabout" or "circular")
        {
            report.Note("roundabout ways, imported with no priority of their own (not supported yet)");
        }

        if (oneWay != 0)
        {
            report.Note("one-way roads");
            if (tags.GetValueOrDefault("oneway:bus") == "no" || tags.GetValueOrDefault("oneway:psv") == "no"
                || tags.GetValueOrDefault("busway") is "opposite" or "opposite_lane"
                || tags.GetValueOrDefault("busway:left") == "opposite_lane" || tags.GetValueOrDefault("busway:right") == "opposite_lane")
            {
                report.Change("one-way roads that buses may also take against the traffic (not supported: buses go with it)");
            }

            // "lanes" counts a lane kept for going the other way, which is left out.
            (string with, string against) = oneWay > 0 ? ("lanes:forward", "lanes:backward") : ("lanes:backward", "lanes:forward");
            int count = Lanes(with) ?? (Lanes("lanes") is { } all
                ? Math.Max(1, all - (Lanes(against) ?? 0))
                : highway == "motorway" ? 2 : 1);
            return oneWay > 0 ? (count, 0) : (0, count);
        }

        // A direction with no count of its own has what the other's leaves of the total, or else half.
        int? total = Lanes("lanes"), ahead = Lanes("lanes:forward"), back = Lanes("lanes:backward");
        int Share(int? other) => Math.Max(1, total is { } all && other is { } taken ? all - taken : (total ?? 2) / 2);
        return (ahead ?? Share(back), back ?? Share(ahead));

        int? Lanes(string key) =>
            int.TryParse(tags.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                ? Math.Clamp(count, 1, 4) : null;
    }

    // "layer" alone is only the order things are drawn in: it lifts or sinks a way tagged as a bridge or a tunnel.
    private static int LevelOf(IReadOnlyDictionary<string, string> tags, ImportReport report)
    {
        int? layer = int.TryParse(tags.GetValueOrDefault("layer"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? Math.Clamp(value, -5, 5) : null;
        if (tags.TryGetValue("bridge", out string? bridge) && bridge != "no")
        {
            return Math.Max(1, layer ?? 1);
        }

        if (tags.TryGetValue("tunnel", out string? tunnel) && tunnel is not ("no" or "building_passage"))
        {
            return Math.Min(-1, layer ?? -1);
        }

        if (layer is not (null or 0))
        {
            report.Note("ways with a layer but no bridge or tunnel tag, left on the ground");
        }

        return 0;
    }
}
